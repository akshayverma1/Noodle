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
    // World Y and the game's structural Elevation are independent. A road
    // at ground level keeps flattening the terrain at its new world height.
    internal sealed class HeightEdits
    {
        internal readonly Dictionary<Entity, CoursePos> Nodes = new Dictionary<Entity, CoursePos>();
        private readonly Dictionary<Entity, int> edges = new Dictionary<Entity, int>();
        private readonly RoadPlan plan;

        private HeightEdits(RoadPlan plan) => this.plan = plan;

        internal static HeightEdits For(EntityManager em, RoadPlan plan)
        {
            var result = new HeightEdits(plan);
            var selected = new HashSet<Entity>(plan.Originals);
            if (plan.Remove != null)
                foreach (var part in plan.Remove) selected.Add(part.Id);
            if (plan.Move?.Removed > 0)
                for (int i = 0; i < plan.Move.Removed; ++i)
                    selected.Add(plan.Move.Run.Sections[plan.Move.Cut + i].Id);

            void Collect(CoursePos contact)
            {
                var id = contact.m_Entity;
                if (id == Entity.Null || result.Nodes.ContainsKey(id) || HighwaySection.Degree(em, id) < 1) return;
                var adjacent = em.GetBuffer<ConnectedEdge>(id, true);
                for (int j = 0; j < adjacent.Length; ++j)
                    if (!selected.Contains(adjacent[j].m_Edge)) return;
                contact.m_Elevation = ElevationProfile.Stored(em, id);
                result.Nodes.Add(id, contact);
            }
            for (int i = 0; i < plan.Courses.Length; ++i)
            {
                var id = plan.OriginalAt(i);
                if (id != Entity.Null) result.edges.Add(id, i);
                Collect(plan.Courses[i].m_StartPosition);
                Collect(plan.Courses[i].m_EndPosition);
            }
            return result;
        }

        private static void Offset(EntityManager em, Entity entity, float2 height, Entity source)
        {
            bool exists = em.HasComponent<Elevation>(entity);
            // GenerateEdges also checks whether the component exists when
            // deciding to resample terrain. Preserve an explicit zero.
            if (math.all(height == 0) && (source == Entity.Null || !em.HasComponent<Elevation>(source)))
            {
                if (exists) em.RemoveComponent<Elevation>(entity);
            }
            else if (!exists) em.AddComponentData(entity, new Elevation(height));
            else if (math.any(em.GetComponentData<Elevation>(entity).m_Elevation != height))
                em.SetComponentData(entity, new Elevation(height));
        }

        private const TempFlags Removed = TempFlags.Delete | TempFlags.Replace | TempFlags.Combine | TempFlags.Cancel;
        private static bool Editing(Temp temp) => temp.m_Original != Entity.Null &&
            (temp.m_Flags & (Removed | TempFlags.Upgrade)) == 0;

        internal void PreviewNodes(EntityManager em, EntityQuery candidates)
        {
            if (Nodes.Count == 0) return;
#if NOODLE_SMOKE
            int changed = 0;
#endif
            using (var copies = candidates.ToEntityArray(Allocator.Temp))
            foreach (var entity in copies)
            {
                var temp = em.GetComponentData<Temp>(entity);
                if (!Editing(temp) || !Nodes.TryGetValue(temp.m_Original, out var contact)) continue;
                var node = em.GetComponentData<Node>(entity);
                // GenerateNodes initially copies the old position for an
                // existing node. Strict networks use its entire position
                // during GenerateEdges. Only edit the preview copy when
                // every approach is accounted for, never an outside arm.
                if (plan.Move != null || plan.Design?.Mode == WorkMode.Smooth || plan.RunCuts != null)
                    node.m_Position = contact.m_Position;
                else node.m_Position.y = contact.m_Position.y;
                em.SetComponentData(entity, node);
                Offset(em, entity, contact.m_Elevation, temp.m_Original);
#if NOODLE_SMOKE
                ++changed;
#endif
            }
#if NOODLE_SMOKE
            if (changed != 0) Mod.Log.Info($"Applied {changed}/{Nodes.Count} heights to preview nodes");
#endif
        }

        // Some prefabs sample terrain again during GenerateEdges. Restore Y
        // before lane generation only for a complete matching horizontal
        // curve on the intended nodes. Leave all other geometry to validation.
        internal void PreviewEdges(EntityManager em, EntityQuery candidates)
        {
            using (var copies = candidates.ToEntityArray(Allocator.Temp))
            foreach (var entity in copies)
            {
                var temp = em.GetComponentData<Temp>(entity);
                int index;
                if (temp.m_Original == Entity.Null && (temp.m_Flags & Removed) == 0 &&
                    (plan.Move?.Added > 0 || plan.RunCuts != null))
                {
                    index = plan.Move?.Cut ?? 0;
                    int end = plan.RunCuts?.Count ?? index + plan.Move.Added;
                    while (index < end && (plan.OriginalAt(index) != Entity.Null || !MatchesAxis(em, entity, index))) ++index;
                    if (index == end) continue;
                }
                else if (!Editing(temp) || !edges.TryGetValue(temp.m_Original, out index) ||
                    !MatchesAxis(em, entity, index)) continue;
                var source = temp.m_Original != Entity.Null ? temp.m_Original : plan.SplitSource(index);
                Offset(em, entity, plan.Courses[index].m_Elevation, source);
                var curve = em.GetComponentData<Curve>(entity);
                var wanted = plan.Courses[index].m_Curve;
                if (math.all(curve.m_Bezier.y.abcd == wanted.y.abcd)) continue;
                curve.m_Bezier.a.y = wanted.a.y;
                curve.m_Bezier.b.y = wanted.b.y;
                curve.m_Bezier.c.y = wanted.c.y;
                curve.m_Bezier.d.y = wanted.d.y;
                curve.m_Length = MathUtils.Length(curve.m_Bezier);
                em.SetComponentData(entity, curve);
            }
        }

        private bool MatchesAxis(EntityManager em, Entity entity, int i)
        {
            if (!em.HasComponent<Curve>(entity) || !em.HasComponent<PrefabRef>(entity) ||
                em.GetComponentData<PrefabRef>(entity).m_Prefab != plan.TypeAt(i)) return false;
            var course = plan.Courses[i];
            var ends = em.GetComponentData<Edge>(entity);
            bool End(Entity node, CoursePos wanted) => JoinPoint.EndsAt(em, node, wanted.m_Entity) &&
                em.HasComponent<Node>(node) && math.abs(em.GetComponentData<Node>(node).m_Position.y - wanted.m_Position.y) < .01f;
            return End(ends.m_Start, course.m_StartPosition) && End(ends.m_End, course.m_EndPosition) &&
                CourseSlice.Match(course.m_Curve, em.GetComponentData<Curve>(entity).m_Bezier, out var span, out _) &&
                span.x == 0 && span.y == 1;
        }

        // NodeAlignSystem derives the junction centre from the physical
        // mouths, which need not coincide at a lane change or switch. Only
        // allow that adjustment for a fully accounted-for junction. The
        // curves themselves still have to match, including every Move Y.
        private bool AlignedCentre(Entity id, float3 expected, float3 actual)
        {
            if (id == Entity.Null || !Nodes.ContainsKey(id)) return false;
            int count = 0;
            float sum = 0, radius = 0;
            void Include(float3 mouth)
            {
                ++count;
                sum += mouth.y - expected.y;
                radius = math.max(radius, math.distance(mouth.xz, expected.xz));
            }
            foreach (var c in plan.Courses)
            {
                if (c.m_StartPosition.m_Entity == id) Include(c.m_Curve.a);
                if (c.m_EndPosition.m_Entity == id) Include(c.m_Curve.d);
            }
            return count > 1 && math.abs(actual.y - (expected.y + sum / count)) < .001f &&
                (plan.Move == null || math.distance(actual.xz, expected.xz) < radius + .025f);
        }

        internal string Check(EntityManager em, Entity road, Edge ends, int index, float first, float last)
        {
            var course = plan.Courses[index];
            bool SameOffset(Entity entity, float2 expected) =>
                math.all(math.abs(ElevationProfile.Stored(em, entity) - expected) < .001f);

            string NodeProblem(Entity entity, CoursePos at)
            {
                var id = at.m_Entity;
                if (id != Entity.Null)
                {
                    if (!Nodes.TryGetValue(id, out at))
                    {
                        // This is an attachment to an untouched section.
                        if (plan.Move == null || !em.HasComponent<Node>(id)) return null;
                        at.m_Position = em.GetComponentData<Node>(id).m_Position;
                        at.m_Elevation = ElevationProfile.Stored(em, id);
                    }
                }
                else if (plan.Move?.Added != 2 && plan.RunCuts == null) return null;
                // The native graph can refer directly to the original node
                // at an unchanged boundary. Validate its values exactly as
                // for a regenerated copy, without requiring a Temp marker.
                if (!em.HasComponent<Node>(entity) || em.HasComponent<Deleted>(entity) ||
                    !JoinPoint.EndsAt(em, entity, id) ||
                    em.HasComponent<Temp>(entity) && (em.GetComponentData<Temp>(entity).m_Flags & Removed) != 0)
                    return $"A node on section {index + 1} would be replaced. Select the junction again.";
                var pos = em.GetComponentData<Node>(entity).m_Position;
                bool height = math.abs(pos.y - at.m_Position.y) < .001f;
                bool location = plan.Move == null || math.distance(pos.xz, at.m_Position.xz) < .025f;
                if ((!height || !location) && !AlignedCentre(id, at.m_Position, pos))
                    return !height ? $"A node on section {index + 1} would be at {pos.y:F3} m instead of {at.m_Position.y:F3} m." :
                        $"The junction on section {index + 1} would shift away from the drag.";
                return SameOffset(entity, at.m_Elevation) ? null :
                    $"The preview would change the elevation offsets at a node on section {index + 1}.";
            }
            if (!SameOffset(road, course.m_Elevation))
                return $"The preview would change the left or right elevation offset on section {index + 1}.";
            return (first <= .0001f ? NodeProblem(ends.m_Start, course.m_StartPosition) : null) ??
                (last >= .9999f ? NodeProblem(ends.m_End, course.m_EndPosition) : null);
        }

    }

    // Runs between the native node and edge generators. The latter uses
    // the node's world Y for both endpoints of each temporary curve.
    public sealed partial class PreviewHeightSystem : GameSystemBase
    {
        private ConnectTool tool;
        private EntityQuery candidates;

        protected override void OnCreate()
        {
            base.OnCreate();
            tool = World.GetOrCreateSystemManaged<ConnectTool>();
            candidates = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadWrite<Node>(),
                ComponentType.ReadOnly<Updated>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Fixed>(),
                ComponentType.Exclude<Owner>());
        }

        protected override void OnUpdate()
        {
            tool.Submitted?.Heights?.PreviewNodes(EntityManager, candidates);
        }
    }
}
