using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Relocate keeps the original entities and upgrades. It also inherits
    // their old heights, even when the supplied curve has a new vertical
    // profile. Track only the changed portions of the selected run.
    internal sealed class HeightEdits
    {
        internal readonly Dictionary<Entity, CoursePos> Nodes = new Dictionary<Entity, CoursePos>();
        internal readonly Dictionary<Entity, float2> Edges = new Dictionary<Entity, float2>();
        private readonly HashSet<Entity> openSpans = new HashSet<Entity>();

        internal static HeightEdits For(EntityManager em, TerrainSystem terrain, RoadPlan plan)
        {
            var mode = plan.Design?.Mode;
            if (plan.Originals == null || mode != WorkMode.Slope && mode != WorkMode.Smooth && mode != WorkMode.Move)
                return null;
            var result = new HeightEdits();
            var data = terrain.GetHeightData(true);
            var selected = new HashSet<Entity>(plan.Originals);
            void Collect(CoursePos contact, float previous)
            {
                Entity id = contact.m_Entity;
                if (math.abs(contact.m_Position.y - previous) < .0001f || result.Nodes.ContainsKey(id) ||
                    HighwaySection.Degree(em, id) < 1) return;
                var adjacent = em.GetBuffer<ConnectedEdge>(id, true);
                if (adjacent.Length > 2 && mode != WorkMode.Slope) return;
                for (int j = 0; j < adjacent.Length; ++j)
                    if (!selected.Contains(adjacent[j].m_Edge)) return;
                result.Nodes.Add(id, contact);
            }
            for (int i = 0; i < plan.Courses.Length; ++i)
            {
                var id = plan.OriginalAt(i);
                if (!em.HasComponent<Curve>(id)) continue;
                var old = em.GetComponentData<Curve>(id).m_Bezier;
                var course = plan.Courses[i];
                if (math.all(math.abs(old.y.abcd - course.m_Curve.y.abcd) < .0001f)) continue;
                Collect(course.m_StartPosition, old.a.y);
                Collect(course.m_EndPosition, old.d.y);
                // CompositionSelect uses all three samples, especially
                // the middle of a buried segment when choosing a tunnel.
                var mid = MathUtils.Position(course.m_Curve, .5f);
                float offset = mid.y - TerrainUtils.SampleHeight(ref data, mid);
                float limit = em.GetComponentData<NetGeometryData>(plan.TypeAt(i)).m_ElevationLimit;
                result.Edges.Add(id, math.abs(offset) >= limit ? offset : 0f);
            }
            return result.Edges.Count == 0 ? null : result;
        }

        // A long existing bridge may have a node directly above a road
        // or track. Request the elevated *edges* on both sides of it,
        // leaving out the intermediate support. This only affects the
        // native choice of subobjects. Never move a node in plan, remove
        // an object by hand or alter the geometry of the lower network.
        internal void ClearSpan(EntityManager em, Entity prefab, NetCourse course, Entity lower, Bezier4x3 under)
        {
            if (Nodes.Count == 0 || !em.HasComponent<PrefabRef>(lower)) return;
            var type = em.GetComponentData<PrefabRef>(lower).m_Prefab;
            if (!em.HasComponent<NetGeometryData>(type)) return;
            var geometry = em.GetComponentData<NetGeometryData>(prefab);
            float limit = 2 * geometry.m_ElevationLimit;
            if (limit <= 0 || (geometry.m_Flags & Game.Net.GeometryFlags.MiddlePillars) != 0) return;
            float room = .5f * (em.GetComponentData<NetGeometryData>(type).m_DefaultWidth + geometry.m_ElevatedWidth);
            void Check(Entity node)
            {
                if (!Nodes.TryGetValue(node, out var contact) || !math.all(contact.m_Elevation >= limit)) return;
                var p = contact.m_Position;
                if (MathUtils.Distance(under.xz, p.xz, out float t) >= room ||
                    p.y - MathUtils.Position(under, t).y < geometry.m_ElevationLimit) return;
                var links = em.GetBuffer<ConnectedEdge>(node, true);
                if (links.Length != 2) return;
                bool Elevated(Entity e) => Edges.TryGetValue(e, out var mid) && math.all(mid >= limit);
                if (!Elevated(links[0].m_Edge) || !Elevated(links[1].m_Edge)) return;
                openSpans.Add(links[0].m_Edge);
                openSpans.Add(links[1].m_Edge);
                contact.m_Elevation = default;
                Nodes[node] = contact;
            }
            Check(course.m_StartPosition.m_Entity);
            Check(course.m_EndPosition.m_Entity);
        }

        private static void Offset(EntityManager em, Entity entity, float2 height)
        {
            bool exists = em.HasComponent<Elevation>(entity);
            if (math.all(height == 0))
            {
                if (exists) em.RemoveComponent<Elevation>(entity);
            }
            else if (!exists) em.AddComponentData(entity, new Elevation(height));
            else if (math.any(em.GetComponentData<Elevation>(entity).m_Elevation != height))
                em.SetComponentData(entity, new Elevation(height));
        }

        private static bool Editing(Temp temp) => temp.m_Original != Entity.Null &&
            (temp.m_Flags & (TempFlags.Delete | TempFlags.Replace | TempFlags.Upgrade | TempFlags.Cancel)) == 0;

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
                node.m_Position.y = contact.m_Position.y;
                em.SetComponentData(entity, node);
                Offset(em, entity, contact.m_Elevation);
#if NOODLE_SMOKE
                ++changed;
#endif
            }
#if NOODLE_SMOKE
            if (changed != 0) Mod.Log.Info($"Applied {changed}/{Nodes.Count} heights to preview nodes");
#endif
        }

        internal void PreviewEdges(EntityManager em, EntityQuery candidates)
        {
            using (var copies = candidates.ToEntityArray(Allocator.Temp))
            foreach (var entity in copies)
            {
                var temp = em.GetComponentData<Temp>(entity);
                if (Editing(temp) && Edges.TryGetValue(temp.m_Original, out var height))
                    Offset(em, entity, height);
            }
        }

        internal bool Matches(EntityManager em, Entity road, Edge ends, Entity original, NetCourse course)
        {
            if (openSpans.Contains(original) && !PreviewGeometry.OpenBridge(em, road)) return false;
            bool SameOffset(Entity entity, float2 expected)
            {
                float2 actual = em.HasComponent<Elevation>(entity) ?
                    em.GetComponentData<Elevation>(entity).m_Elevation : default;
                return math.all(math.abs(actual - expected) < .001f);
            }
            bool SameNode(Entity entity, Entity id) => !Nodes.TryGetValue(id, out var at) ||
                em.HasComponent<Temp>(entity) && Editing(em.GetComponentData<Temp>(entity)) &&
                math.abs(em.GetComponentData<Node>(entity).m_Position.y - at.m_Position.y) < .001f &&
                SameOffset(entity, at.m_Elevation);
            return (!Edges.TryGetValue(original, out var height) || SameOffset(road, height)) &&
                SameNode(ends.m_Start, course.m_StartPosition.m_Entity) &&
                SameNode(ends.m_End, course.m_EndPosition.m_Entity);
        }

        // ApplyNet copies the node's position and the edge's Elevation,
        // but omits node Elevation on an in-place edit. Sync that metadata
        // only on nodes that the game has actually moved in this Apply.
        internal void AfterApply(EntityManager em)
        {
            foreach (var pair in Nodes)
            {
                var id = pair.Key;
                if (!em.HasComponent<Updated>(id) || HighwaySection.Degree(em, id) < 1 ||
                    math.abs(em.GetComponentData<Node>(id).m_Position.y - pair.Value.m_Position.y) > .001f) continue;
                Offset(em, id, pair.Value.m_Elevation);
            }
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
            var applied = tool.AppliedHeights;
            tool.AppliedHeights = null;
            applied?.AfterApply(EntityManager);
            tool.Submitted?.Heights?.PreviewNodes(EntityManager, candidates);
        }
    }
}
