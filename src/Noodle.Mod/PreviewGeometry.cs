using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Native bridge abutments and tunnel portals can subdivide a cubic.
    // Accept a partition only if it covers the entire original exactly once,
    // preserves all control points and shares every intervening node.
    internal sealed class PreviewGeometry
    {
        private const int Capacity = 192;
        private struct Section
        {
            internal int Part;
            internal float From, To;
            internal Edge Ends;
        }
        private Section[] parts = new Section[Capacity];
        private readonly Entity[] nodes = new Entity[Capacity * 2];
        internal Entity[] Roads = new Entity[Capacity];
        internal int Count { get; private set; }
        internal string Problem { get; private set; }
        internal int First(int part)
        {
            for (int i = 0; i < Count; ++i) if (parts[i].Part == part) return i;
            return -1;
        }
        private int nodeCount;

        internal void Reset()
        {
            Count = nodeCount = 0;
            Problem = "Another road would change. Move the connection away from it.";
        }
        internal bool NoteNode(Entity e)
        {
            if (nodeCount == nodes.Length) return false;
            nodes[nodeCount++] = e;
            return true;
        }

        internal bool Add(EntityManager em, RoadPlan plan, Entity road, Entity original)
        {
            if (Count == parts.Length)
            {
                if (plan.Design?.Mode != WorkMode.Slope || Count >= plan.Courses.Length) return false;
                System.Array.Resize(ref parts, plan.Courses.Length);
                System.Array.Resize(ref Roads, plan.Courses.Length);
            }
            var type = em.GetComponentData<PrefabRef>(road).m_Prefab;
            var curve = em.GetComponentData<Curve>(road).m_Bezier;
            var ends = em.GetComponentData<Edge>(road);
            for (int i = 0; i < plan.Courses.Length; ++i)
            {
                if (plan.TypeAt(i) != type || plan.OriginalAt(i) != original) continue;
                var course = plan.Courses[i];
                var reference = course.m_Curve;
                float first = 0, last = 1;
                if (!JoinPoint.Same(curve, reference))
                {
                    if (original != Entity.Null && plan.Heights != null)
                        Problem = "The slope would move off the selected road or track. Choose a different end.";
                    if (original != Entity.Null || !CourseSlice.Match(reference, curve, out var span, out var exact))
                        continue;
                    if (!JoinPoint.Same(curve, exact))
                    {
                        Problem = "The road would change height here. Adjust the slope or crossing height.";
                        continue;
                    }
                    first = span.x;
                    last = span.y;
                }
                if (!JoinPoint.EndsAt(em, ends.m_Start, first <= .0001f ? course.m_StartPosition.m_Entity : Entity.Null) ||
                    !JoinPoint.EndsAt(em, ends.m_End, last >= .9999f ? course.m_EndPosition.m_Entity : Entity.Null))
                {
                    Problem = "This section would join a different road. Move the end away from the junction.";
                    return false;
                }
                if (plan.Heights?.Matches(em, road, ends, original, course) == false)
                {
                    Problem = "The game changed the height here. Try spreading the slope over more sections.";
                    return false;
                }
                int pos = Count++;
                while (pos > 0 && (parts[pos - 1].Part > i ||
                    parts[pos - 1].Part == i && parts[pos - 1].From > first))
                {
                    parts[pos] = parts[pos - 1];
                    Roads[pos] = Roads[pos - 1];
                    --pos;
                }
                parts[pos] = new Section { Part = i, From = first, To = last, Ends = ends };
                Roads[pos] = road;
                return true;
            }
#if NOODLE_SMOKE
            if (reported != plan)
            {
                reported = plan;
                Mod.Log.Info($"Unmatched road {road.Index}, type {type.Index}, original {original.Index}, " +
                    $"{curve.a} {curve.b} {curve.c} {curve.d}");
                for (int i = 0; i < plan.Courses.Length; ++i)
                {
                    var c = plan.Courses[i].m_Curve;
                    if (math.min(math.distance(curve.a, c.a), math.distance(curve.d, c.d)) < 50)
                        Mod.Log.Info($"Near section {i}, {c.a} {c.b} {c.c} {c.d}");
                }
            }
#endif
            return false;
        }
#if NOODLE_SMOKE
        private RoadPlan reported;
#endif

        // A stray elevated span on an approach does not prove that the
        // lower road is open. Check the two crossing sections themselves.
        internal static bool OpenBridge(EntityManager em, Entity road)
        {
            if (!em.HasComponent<Composition>(road)) return false;
            var data = em.GetComponentData<Composition>(road).m_Edge;
            if (!em.HasComponent<NetCompositionData>(data)) return false;
            var flags = em.GetComponentData<NetCompositionData>(data).m_Flags;
            return (flags.m_General & CompositionFlags.General.Elevated) != 0 &&
                ((flags.m_Left | flags.m_Right) & CompositionFlags.Side.Raised) == 0;
        }

        internal bool HasOpenCrossing(EntityManager em, RoadPlan plan)
        {
            int upper = plan.Upper, lower = plan.Lower;
            if (Count != plan.Courses.Length)
            {
                // A portal or bridge boundary can subdivide a submitted
                // cubic. Only the pieces at the crossing need be open.
                var segments = new Core.CrossingCurve[Count];
                for (int i = 0; i < Count; ++i)
                    segments[i] = ElevationProfile.Centreline(em.GetComponentData<Curve>(Roads[i]).m_Bezier);
                if (!Core.LoopCrossing.Measure(segments, plan.Reference.Crossing.Over != plan.BuildType.Reverse,
                    out double height, out upper, out lower) ||
                    height + ElevationProfile.MeasurementTolerance < plan.Reference.Crossing.Clearance) return false;
            }
            if (upper >= 0 && upper < Count && OpenBridge(em, Roads[upper])) return true;
            return lower >= 0 && lower < Count && Tunnel(em, Roads[lower]);
        }

        internal static bool Tunnel(EntityManager em, Entity edge)
        {
            if (!em.HasComponent<Composition>(edge)) return false;
            var data = em.GetComponentData<Composition>(edge).m_Edge;
            return em.HasComponent<NetCompositionData>(data) &&
                (em.GetComponentData<NetCompositionData>(data).m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
        }

        internal bool Complete(RoadPlan plan)
        {
            int k = 0;
            for (int i = 0; i < plan.Courses.Length; ++i)
            {
                float t = 0;
                if (k == Count || parts[k].Part != i) return false;
                while (k < Count && parts[k].Part == i)
                {
                    if (plan.Reference?.Crossing != null || plan.Drawing != null)
                    {
                        for (int j = 0; j <= k; ++j)
                            if (parts[k].Ends.m_End == parts[j].Ends.m_Start &&
                                !(plan.Drawing?.Closed == true && j == 0 && k == Count - 1)) return false;
                    }
                    if (math.abs(parts[k].From - t) > .0002f) return false;
                    if (k > 0 && (plan.Start != null || plan.Drawing != null || t > 0) && parts[k - 1].Ends.m_End != parts[k].Ends.m_Start)
                        return false;
                    t = parts[k++].To;
                }
                if (t < .9999f) return false;
            }
            if (k != Count) return false;
            if (plan.Drawing?.Closed == true && (k < 3 || parts[k - 1].Ends.m_End != parts[0].Ends.m_Start)) return false;
            for (int i = 0; i < nodeCount; ++i)
            {
                bool found = false;
                for (int j = 0; j < Count; ++j)
                    if (parts[j].Ends.m_Start == nodes[i] || parts[j].Ends.m_End == nodes[i]) { found = true; break; }
                if (!found) return false;
            }
            plan.NativeCount = Count;
            return true;
        }
    }
}
