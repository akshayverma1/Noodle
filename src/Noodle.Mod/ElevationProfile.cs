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
        private static void OpenDeck(ref TerrainHeightData terrain, RoadPlan plan, float limit)
        {
            var loop = plan.Reference.Crossing;
            var point = plan.Reference.At(loop.Over ? loop.Second : loop.First);
            float ground = TerrainUtils.SampleHeight(ref terrain, new float3((float)point.X, (float)point.Z, -(float)point.Y));
            // An actual tunnel can pass below a surface road.
            if (point.Z < ground + limit || limit <= 0) return;
            for (int i = plan.Upper; i <= plan.Upper + 1; ++i)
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

        private static bool SharedEnd(CoursePos contact, Edge edge, Entity id) =>
            contact.m_Entity != Entity.Null && (contact.m_Entity == id ||
                contact.m_Entity == edge.m_Start || contact.m_Entity == edge.m_End);

        internal static CrossingCurve Centreline(Bezier4x3 curve)
        {
            NativePoint Point(float3 p) => new NativePoint(p.x, -p.z, p.y);
            return new CrossingCurve(Point(curve.a), Point(curve.b), Point(curve.c), Point(curve.d));
        }

        // Check proposed centrelines against the game's spatial index. Native
        // envelope, terrain, collision and pillar validation still apply.
        // The crossing solver and the game store coordinates at different
        // precision. Treat the same millimetre-scale discrepancy consistently
        // at the stock highway crossing height and at the requested deck separation.
        internal const float MeasurementTolerance = .002f;
        internal const float RailClearance = 8.75f;
        internal static bool Low(float separation, double minimum = ConnectSession.StockDeckHeight) =>
            separation + MeasurementTolerance < minimum;

        internal static string Check(EntityManager em, TerrainSystem terrain, RoadPlan plan, out float closest, bool anarchy = false)
        {
            closest = plan.RailSeparation = float.PositiveInfinity;
            plan.Heights = HeightEdits.For(em, terrain, plan);
            var crossing = plan.Reference?.Crossing;
            if (crossing != null)
            {
                var route = new CrossingCurve[plan.Courses.Length];
                for (int i = 0; i < route.Length; i++) route[i] = Centreline(plan.Courses[i].m_Curve);
                if (!LoopCrossing.Measure(route, crossing.Over != plan.BuildType.Reverse, out double separation,
                    out plan.Upper, out plan.Lower))
                    return "The loop needs one clear crossing. Change the turn direction or slide the joins.";
                var heights = terrain.GetHeightData(true);
                OpenDeck(ref heights, plan, em.GetComponentData<NetGeometryData>(plan.Prefab).m_ElevationLimit);
                closest = (float)separation;
                if (plan.BuildType.Rail) plan.RailSeparation = closest;
                if (closest + MeasurementTolerance < crossing.Clearance)
                    return $"The loop leaves {closest:F1} m at the crossing. Try sliding the joins.";
            }
            // The tree still contains the old geometry. Include crossings
            // within an edited loop as well as between separate moved runs.
            if (plan.Moves != null)
                for (int i = 0; i < plan.Moves.Length; ++i)
                for (int j = 0; j <= i; ++j)
                {
                    var a = plan.Moves[i].Target;
                    var b = plan.Moves[j].Target;
                    for (int x = 0; x < a.Count; ++x)
                    for (int y = 0; y < (i == j ? x - 1 : b.Count); ++y)
                    {
                        bool closed = i == j && y == 0 && x == a.Count - 1 && a.Nodes[0] == a.Nodes[a.Count];
                        var gap = (float)Centreline(a.Axes[x]).Separation(Centreline(b.Axes[y]), false, closed);
                        closest = math.min(closest, gap);
                        if (a.Rail || b.Rail) plan.RailSeparation = math.min(plan.RailSeparation, gap);
                    }
                }
            var tree = terrain.World.GetExistingSystemManaged<Game.Net.SearchSystem>().GetNetSearchTree(true, out var writer);
            writer.Complete();
            using (var list = new NativeList<Entity>(Allocator.Temp))
            {
                for (int index = 0; index < plan.Courses.Length; ++index)
                {
                    var course = plan.Courses[index];
                    var c = course.m_Curve;
                    var proposed = Centreline(c);
                    list.Clear();
                    var search = new Nearby { Box = MathUtils.Expand(MathUtils.Bounds(c.xz), 1), Roads = list };
                    tree.Iterate(ref search);
                    foreach (var e in list)
                    {
                        // Skip only roads being replaced in their entirety.
                        if (e == plan.Replaced?.Id || plan.Move?.Removes(e) == true || plan.Originals != null && System.Array.IndexOf(plan.Originals, e) >= 0 ||
                            !em.HasComponent<Edge>(e) || !em.HasComponent<Curve>(e) ||
                            em.HasComponent<Temp>(e) || em.HasComponent<Deleted>(e) ||
                            (!em.HasComponent<Road>(e) && (!em.HasComponent<PrefabRef>(e) ||
                                !em.HasComponent<TrackData>(em.GetComponentData<PrefabRef>(e).m_Prefab)))) continue;
                        var other = e == plan.Start?.Source.Edge ? plan.Start.Retained :
                            e == plan.End?.Source.Edge ? plan.End.Retained :
                            e == plan.Start?.Source.Transition?.Narrow.Id ? plan.Start.NarrowCurve :
                            e == plan.End?.Source.Transition?.Narrow.Id ? plan.End.NarrowCurve :
                            em.GetComponentData<Curve>(e).m_Bezier;
                        var edge = em.GetComponentData<Edge>(e);
                        bool Joined(CoursePos contact, JoinPoint join) => join?.After != null &&
                            e == join.Source.Edge && math.distance(contact.m_Position, join.Position) < .025f;
                        bool Contact(CoursePos contact) => SharedEnd(contact, edge, e) ||
                            Joined(contact, plan.Start) || Joined(contact, plan.End);
                        float gap = (float)proposed.Separation(Centreline(other),
                            Contact(course.m_StartPosition), Contact(course.m_EndPosition));
                        if (math.isfinite(gap) && plan.Design?.Mode == WorkMode.Slope)
                            plan.Heights?.ClearSpan(em, plan.TypeAt(index), course, e, other);
                        if (math.isfinite(gap) && (plan.Design?.Pick?.First.Rail == true || plan.BuildType?.Rail == true ||
                            em.HasComponent<PrefabRef>(e) && em.HasComponent<TrackData>(em.GetComponentData<PrefabRef>(e).m_Prefab)))
                            plan.RailSeparation = math.min(plan.RailSeparation, gap);
                        closest = math.min(closest, gap);
                    }
                }
            }
            if (Low(plan.RailSeparation, RailClearance) && !anarchy)
                return $"Only {plan.RailSeparation:0.##} m at the track. Leave at least {RailClearance} m or use Anarchy.";
            if (Low(closest) && !anarchy)
                return $"Another road is {closest:F1} m away vertically. Raise or lower the route, or use Anarchy.";
            return null;
        }
    }
}
