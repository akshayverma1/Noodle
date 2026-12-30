using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // The road tool normally evens out (or combines) collinear sections.
    // With a matching prefab that can erase a picked end or shift a loop by
    // tens of metres. Preserve the selected ends and all nodes in an
    // edited run, including close collinear ones. A bridge can
    // also bring a nearby, otherwise untouched road into the preview.
    public sealed partial class PreviewAnchorSystem : GameSystemBase
    {
        private ConnectTool tool;
        private EntityQuery candidates;
        private EntityQuery edits;
        private readonly List<Entity> anchors = new List<Entity>();
        private readonly Dictionary<Entity, float3> picks = new Dictionary<Entity, float3>();

        // GenerateEdges replaces the height of every road end with the
        // shared node height, including a mouth 80 m down the approach.
        // Restore only the displaced ends of our own new preview curves.
        private void RestoreMouths(RoadPlan plan)
        {
            // A layout may also fan out from the end of a retained bridge.
            // Restore its new approach mouths without touching the live road.
            bool Offset(float3 p, CoursePos n) => (plan.Layout || n.m_Entity == Entity.Null) &&
                math.distancesq(p.xz, n.m_Position.xz) > .01f && math.abs(p.y - n.m_Position.y) > .001f;
            for (int i = 0; i < plan.Courses.Length; ++i)
            {
                var c = plan.Courses[i];
                bool a = Offset(c.m_Curve.a, c.m_StartPosition);
                bool b = Offset(c.m_Curve.d, c.m_EndPosition);
                if (!a && !b) continue;
                using var ids = edits.ToEntityArray(Allocator.Temp);
                foreach (var id in ids)
                {
                    if (!EntityManager.HasComponent<Curve>(id) ||
                        EntityManager.GetComponentData<Temp>(id).m_Original != Entity.Null ||
                        EntityManager.GetComponentData<PrefabRef>(id).m_Prefab != plan.TypeAt(i)) continue;
                    var curve = EntityManager.GetComponentData<Curve>(id);
                    if (!CourseSlice.Match(c.m_Curve, curve.m_Bezier, out var interval, out var part)) continue;
                    if (a && interval.x == 0) curve.m_Bezier.a.y = part.a.y;
                    if (b && interval.y == 1) curve.m_Bezier.d.y = part.d.y;
                    // Course splitting may have refitted both handles to
                    // the flattened endpoint. Preserve the full derivative.
                    curve.m_Bezier.b.y = part.b.y;
                    curve.m_Bezier.c.y = part.c.y;
                    curve.m_Length = MathUtils.Length(curve.m_Bezier);
                    EntityManager.SetComponentData(id, curve);
                }
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            tool = World.GetOrCreateSystemManaged<ConnectTool>();
            candidates = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Node>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Fixed>());
            edits = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Fixed>(),
                ComponentType.Exclude<Owner>());
        }

        protected override void OnUpdate()
        {
            Release();
            var plan = tool.Submitted;
            if (plan == null) return;
            plan.Heights?.PreviewEdges(EntityManager, edits);
            if (plan.Junction || plan.Layout) RestoreMouths(plan);
            bool Eligible(bool first, out Entity node, out float3 position)
            {
                if (plan.Design?.Mode == WorkMode.Merge)
                {
                    var endPick = first ? plan.Design.Pick : plan.Design.EndPick;
                    node = endPick.Node;
                    position = endPick.Position;
                    return !EntityManager.HasComponent<Fixed>(node);
                }
                var p = first ? plan.Start : plan.End;
                if (plan.Drawing != null)
                {
                    var point = first ? plan.Drawing.Start : plan.Drawing.End;
                    node = point.Node;
                    position = point.At;
                    return point.Attached && point.Road.Type == plan.Prefab && !EntityManager.HasComponent<Fixed>(node);
                }
                node = p?.Node ?? Entity.Null;
                position = p?.Position ?? default;
                return p != null && !p.Interior && !p.Existing && (p.Moved || p.Prefab == plan.Prefab) &&
                    !EntityManager.HasComponent<Fixed>(p.Node);
            }
            picks.Clear();
            // A multi-route layout can attach to more than two existing
            // ends. Keep all those contacts during the node reduction pass.
            if (plan.Originals != null || plan.Layout)
            {
                foreach (var course in plan.Courses)
                {
                    var start = course.m_StartPosition;
                    var end = course.m_EndPosition;
                    if (start.m_Entity != Entity.Null) picks[start.m_Entity] = start.m_Position;
                    if (end.m_Entity != Entity.Null) picks[end.m_Entity] = end.m_Position;
                }
            }
            else
            {
                if (Eligible(true, out var from, out var posA)) picks[from] = posA;
                if (Eligible(false, out var to, out var posB)) picks[to] = posB;
                void KeepFarEnd(JoinPoint p)
                {
                    if (p?.Moved != true || p.Interior) return;
                    var edge = EntityManager.GetComponentData<Edge>(p.Source.Edge);
                    var other = p.Node == edge.m_Start ? edge.m_End : edge.m_Start;
                    if (!EntityManager.HasComponent<Fixed>(other) && HighwaySection.Degree(EntityManager, other) == 1)
                        picks[other] = EntityManager.GetComponentData<Node>(other).m_Position;
                }
                KeepFarEnd(plan.Start);
                KeepFarEnd(plan.End);
            }
            if (picks.Count == 0 && plan.Start == null && plan.Drawing == null && plan.Design == null) return;
            using (var nodes = candidates.ToEntityArray(Allocator.Temp))
            foreach (var entity in nodes)
            {
                var temp = EntityManager.GetComponentData<Temp>(entity);
                if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Replace | TempFlags.Upgrade | TempFlags.Cancel)) != 0)
                    continue;
                // Relocated copies can still be at their old position in
                // this phase. Identity is definitive for a selected chain.
                if (picks.TryGetValue(temp.m_Original, out var at))
                {
                    bool sliding = plan.Start?.Moved == true && plan.Start.Node == temp.m_Original ||
                        plan.End?.Moved == true && plan.End.Node == temp.m_Original;
                    if (plan.Originals == null && !sliding && math.distance(EntityManager.GetComponentData<Node>(entity).m_Position, at) > .025f)
                        continue;
                }
                // A mid-section width change recreates both halves. The two
                // original ends can now be Essential, even on the unchanged
                // half. Pin their preview copies by identity so reduction
                // cannot absorb the next section or move the end of a shift.
                else if (plan.Start?.IsCutBoundary(temp.m_Original) != true &&
                         plan.End?.IsCutBoundary(temp.m_Original) != true && !UnchangedRoadNode(temp)) continue;
                EntityManager.AddComponentData(entity, new Fixed { m_Index = -1 });
                anchors.Add(entity);
                picks.Remove(temp.m_Original);
            }
#if NOODLE_SMOKE
            if (plan.Originals != null && anchors.Count > 0)
                Mod.Log.Info($"Kept {anchors.Count} preview nodes for {plan.Courses.Length} edited sections, {picks.Count} unmatched");
#endif
        }

        // Node reduction considers any two connected temporary edges. A
        // neighbouring road regenerated below a bridge can consequently
        // lose a node even though the player's plan never touches it.
        // Only pin preview copies of unedited two-edge road nodes. Leave
        // every deletion, split and replacement to the normal checks.
        private bool UnchangedRoadNode(Temp temp)
        {
            Entity original = temp.m_Original;
            if (original == Entity.Null || (temp.m_Flags & ~TempFlags.Regenerate) != 0 ||
                !EntityManager.HasBuffer<ConnectedEdge>(original) || EntityManager.HasComponent<Fixed>(original))
                return false;
            var edges = EntityManager.GetBuffer<ConnectedEdge>(original, true);
            bool Supported(Entity edge) => EntityManager.HasComponent<Road>(edge) || Pathway.IsEdge(EntityManager, edge) ||
                EntityManager.HasComponent<Game.Prefabs.PrefabRef>(edge) &&
                EntityManager.HasComponent<Game.Prefabs.TrackData>(EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(edge).m_Prefab);
            return edges.Length == 2 && Supported(edges[0].m_Edge) && Supported(edges[1].m_Edge);
        }

        internal void Release()
        {
            void Clear(Entity entity)
            {
                if (entity != Entity.Null && EntityManager.HasComponent<Temp>(entity) &&
                    EntityManager.HasComponent<Fixed>(entity) && EntityManager.GetComponentData<Fixed>(entity).m_Index == -1)
                    EntityManager.RemoveComponent<Fixed>(entity);
            }
            foreach (var entity in anchors) Clear(entity);
            anchors.Clear();
        }
    }

    // No anchor goes into lane generation, validation, Apply or a save.
    public sealed partial class ReleasePreviewAnchorsSystem : GameSystemBase
    {
        private PreviewAnchorSystem anchors;

        protected override void OnCreate()
        {
            base.OnCreate();
            anchors = World.GetOrCreateSystemManaged<PreviewAnchorSystem>();
        }

        protected override void OnUpdate() => anchors.Release();
    }
}
