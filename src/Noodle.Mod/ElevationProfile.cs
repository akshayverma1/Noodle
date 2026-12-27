using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal static class ElevationProfile
    {
        internal struct Nearby : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            internal Bounds2 Box;
            internal NativeList<Entity> Roads;
            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, Box);
            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds)) Roads.Add(entity);
            }
        }

        internal static bool BelowGround(EntityManager em, Entity id) =>
            em.HasComponent<Elevation>(id) && math.any(em.GetComponentData<Elevation>(id).m_Elevation < 0);

        internal static void SetOffsets(ref TerrainHeightData terrain, ref NetCourse course, float threshold)
        {
            float a = course.m_Curve.a.y - TerrainUtils.SampleHeight(ref terrain, course.m_Curve.a);
            float b = course.m_Curve.d.y - TerrainUtils.SampleHeight(ref terrain, course.m_Curve.d);
            course.m_StartPosition.m_Elevation = math.abs(a) >= threshold ? a : 0;
            course.m_EndPosition.m_Elevation = math.abs(b) >= threshold ? b : 0;
        }

        // A low deck can otherwise become solid raised ground, even
        // where the game allows two roads to overlap. Request a bridge
        // composition at the internal deck nodes only. The requested
        // curve, world elevations and both existing road ends stay fixed.
        private static void OpenDeck(ref TerrainHeightData terrain, RoadPlan plan, int upper, float limit)
        {
            var loop = plan.Reference.Crossing;
            var point = plan.Reference.At(loop.Over ? loop.Second : loop.First);
            float ground = TerrainUtils.SampleHeight(ref terrain, new float3((float)point.X, (float)point.Z, -(float)point.Y));
            // An actual tunnel can pass below a surface road.
            if (point.Z < ground + limit || limit <= 0) return;
            for (int i = upper; i <= upper + 1; ++i)
            {
                if (i <= 0 || i >= plan.Courses.Length) continue;
                ref var a = ref plan.Courses[i - 1].m_EndPosition;
                ref var b = ref plan.Courses[i].m_StartPosition;
                if (a.m_Entity != Entity.Null || b.m_Entity != Entity.Null ||
                    a.m_Position.y < TerrainUtils.SampleHeight(ref terrain, a.m_Position) + limit) continue;
                float2 request = math.max(2 * limit, math.max(a.m_Elevation, b.m_Elevation));
                a.m_Elevation = b.m_Elevation = request;
            }
        }

        internal static CrossingCurve Centreline(Bezier4x3 curve)
        {
            NativePoint Point(float3 p) => new NativePoint(p.x, -p.z, p.y);
            return new CrossingCurve(Point(curve.a), Point(curve.b), Point(curve.c), Point(curve.d));
        }

        internal const float MeasurementTolerance = .002f;
        internal const float RailClearance = 8.75f;
        internal static bool Low(float separation, double minimum = ConnectSession.StockDeckHeight) =>
            separation + MeasurementTolerance < minimum;

        // The player requested a specific loop crossing. Check that the fitted
        // curves deliver that geometry. Cities II handles construction limits.
        internal static string PrepareLoop(EntityManager em, TerrainSystem terrain, RoadPlan plan)
        {
            var crossing = plan.Reference?.Crossing;
            if (crossing == null) return null;
            var route = new CrossingCurve[plan.Courses.Length];
            for (int i = 0; i < route.Length; i++) route[i] = Centreline(plan.Courses[i].m_Curve);
            if (!LoopCrossing.Measure(route, crossing.Over != plan.BuildType.Reverse, out double separation,
                out int upper, out _))
                return "The loop needs one clear crossing. Change the turn direction or slide the joins.";
            if (separation + MeasurementTolerance < crossing.Clearance)
                return $"The loop leaves {separation:F1} m at the crossing. Try sliding the joins.";
            var heights = terrain.GetHeightData(true);
            OpenDeck(ref heights, plan, upper, em.GetComponentData<NetGeometryData>(plan.Prefab).m_ElevationLimit);
            return null;
        }

        // Only Slope needs to locate crossing roads for pillar placement.
        internal static void SpaceSupports(EntityManager em, TerrainSystem terrain, RoadPlan plan)
        {
            if (plan.Heights.Nodes.Count == 0) return;
            var tree = terrain.World.GetExistingSystemManaged<Game.Net.SearchSystem>().GetNetSearchTree(true, out var writer);
            writer.Complete();
            using (var list = new NativeList<Entity>(Allocator.Temp))
            {
                for (int index = 0; index < plan.Courses.Length; ++index)
                {
                    var course = plan.Courses[index];
                    if (!plan.Heights.Edges.ContainsKey(plan.OriginalAt(index))) continue;
                    list.Clear();
                    var search = new Nearby { Box = MathUtils.Expand(MathUtils.Bounds(course.m_Curve.xz), 1), Roads = list };
                    tree.Iterate(ref search);
                    foreach (var e in list)
                    {
                        if (plan.Heights.Edges.ContainsKey(e) || !em.HasComponent<Edge>(e) || !em.HasComponent<Curve>(e) ||
                            em.HasComponent<Temp>(e) || em.HasComponent<Deleted>(e) ||
                            (!em.HasComponent<Road>(e) && (!em.HasComponent<PrefabRef>(e) ||
                                !em.HasComponent<TrackData>(em.GetComponentData<PrefabRef>(e).m_Prefab)))) continue;
                        plan.Heights.ClearSpan(em, plan.TypeAt(index), course, e, em.GetComponentData<Curve>(e).m_Bezier);
                    }
                }
            }
        }
    }
}
