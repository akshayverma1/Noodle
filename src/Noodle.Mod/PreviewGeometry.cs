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
    // follows the horizontal course and shares every intervening node.
    internal sealed class PreviewGeometry
    {
        private const int InitialCapacity = 32;
        private struct Section
        {
            internal int Part;
            internal float From, To;
            internal Edge Ends;
        }
        private Section[] parts = new Section[InitialCapacity];
        private Entity[] nodes = new Entity[InitialCapacity * 2];
        internal Entity[] Roads = new Entity[InitialCapacity];
        internal int Count { get; private set; }
        internal int PartIndex(int road) => parts[road].Part;
        internal string Problem { get; private set; }
        internal int IncompletePart { get; private set; } = -1;
        internal float3? Requested, Actual;
        internal int First(int part)
        {
            for (int i = 0; i < Count; ++i) if (parts[i].Part == part) return i;
            return -1;
        }
        private int nodeCount;

        internal void Reset()
        {
            Count = nodeCount = 0;
            IncompletePart = -1;
            Requested = Actual = null;
            Problem = "The game reshaped part of the planned route. Try changing the bend.";
        }
        internal void NoteNode(Entity e)
        {
            if (nodeCount == nodes.Length) System.Array.Resize(ref nodes, nodeCount * 2);
            nodes[nodeCount++] = e;
        }

        internal bool Add(EntityManager em, RoadPlan plan, Entity road, Entity original)
        {
            if (plan.Start != null)
                Problem = "The game reshaped the connector between A and B. Try changing the bend or an approach angle.";
            if (Count == parts.Length)
            {
                System.Array.Resize(ref parts, Count * 2);
                System.Array.Resize(ref Roads, Count * 2);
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
                // The geometric match allows a few centimetres for native
                // rounding. A horizontal move must also keep the height
                // profile, including the two internal control points.
                if (plan.Move != null && math.any(math.abs(curve.y.abcd - reference.y.abcd) >= .001f) &&
                    CourseSlice.Match(reference, curve, out var interval, out _) && interval.x == 0 && interval.y == 1)
                {
                    float difference = math.cmax(math.abs(curve.y.abcd - reference.y.abcd));
                    Problem = $"The preview would change the height profile on section {i + 1} by up to {difference:F3} m.";
                    continue;
                }
                // Cities fits vertical handles to the adjoining network. A
                // drawing, normal connection and its history still describe
                // the same road after that fit. Keep loop crossings distinct.
                bool nativeHeight = plan.Layout || plan.Drawing != null || plan.Restore != null && plan.RunCuts == null ||
                    plan.Start != null && plan.Reference?.Crossing == null;
                bool same = nativeHeight ? JoinPoint.SameHorizontal(curve, reference) : JoinPoint.Same(curve, reference);
                if (!same && !MatchesFork(plan, i, curve))
                {
                    if (original != Entity.Null && plan.Heights != null)
                        Problem = plan.Design.Mode == WorkMode.Move ?
                            "The game shifted this section away from the drag. Try moving a shorter stretch." :
                            "The preview shifted off the selected route. Try a shorter stretch.";
                    if (original != Entity.Null || !CourseSlice.Match(reference, curve, out var span, out var exact))
                        continue;
                    if (!nativeHeight && !JoinPoint.Same(curve, exact))
                    {
                        Problem = plan.Reference?.Crossing != null ?
                            "The preview changed height. Check the elevation at the crossing." :
                            "The game snapped this section to a different height.";
                        continue;
                    }
                    first = span.x;
                    last = span.y;
                }
                var start = first <= .0001f ? course.m_StartPosition.m_Entity : Entity.Null;
                var end = last >= .9999f ? course.m_EndPosition.m_Entity : Entity.Null;
                bool wrongStart = !JoinPoint.EndsAt(em, ends.m_Start, start);
                if (wrongStart || !JoinPoint.EndsAt(em, ends.m_End, end))
                {
                    var wanted = wrongStart ? start : end;
                    var actual = wrongStart ? ends.m_Start : ends.m_End;
                    Requested = em.HasComponent<Node>(wanted) ? em.GetComponentData<Node>(wanted).m_Position :
                        wrongStart ? curve.a : curve.d;
                    Actual = em.HasComponent<Node>(actual) ? em.GetComponentData<Node>(actual).m_Position :
                        wrongStart ? curve.a : curve.d;
                    Problem = "The game would connect to red instead of blue. Move the end away from that junction.";
                    return false;
                }
                if (!plan.StructureMatches(em, i, road))
                {
                    Problem = "The game would change the bridge, tunnel or retaining wall here.";
                    return false;
                }
                if (plan.Heights?.Check(em, road, ends, i, first, last) is string problem)
                {
                    Problem = problem;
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

        // Hover plans don't run build validation. One matching temporary
        // section is enough to start fading the sketch, even at a split.
        internal static bool HasSurface(EntityManager em, EntityQuery surfaces, RoadPlan plan)
        {
            using (var edges = surfaces.ToEntityArray(Unity.Collections.Allocator.Temp))
            foreach (var edge in edges)
            {
                var temp = em.GetComponentData<Temp>(edge);
                if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Combine | TempFlags.Cancel)) != 0) continue;
                var prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab;
                var curve = em.GetComponentData<Curve>(edge).m_Bezier;
                for (int i = 0; i < plan.Courses.Length; ++i)
                {
                    if (plan.TypeAt(i) != prefab || plan.OriginalAt(i) != temp.m_Original) continue;
                    if (MatchesFork(plan, i, curve) || CourseSlice.Match(plan.Courses[i].m_Curve, curve, out _, out _))
                        return true;
                }
            }
            return false;
        }

        private static bool MatchesFork(RoadPlan plan, int i, Bezier4x3 curve)
        {
            // Rails use the same off-centre mouths as roads. Cities refits
            // the end of the connector when it centres a widened junction.
            // The actual shared node is checked separately in ConfirmCut.
            if (plan.Design?.Mode == WorkMode.Merge)
            {
                var course = plan.Courses[i];
                float width = plan.BuildType.Width;
                return CourseSlice.Fork(course.m_Curve, curve,
                    math.distance(course.m_StartPosition.m_Position.xz, course.m_Curve.a.xz) > .025f ? width : 0,
                    math.distance(course.m_EndPosition.m_Position.xz, course.m_Curve.d.xz) > .025f ? width : 0);
            }
            if (plan.Start == null || plan.BuildType.Path) return false;
            var start = plan.BuildType.Reverse ? plan.End : plan.Start;
            var end = plan.BuildType.Reverse ? plan.Start : plan.End;
            // Reattaching to a rounded end can recenter the shared node
            // just like widening a fork. The next node stays on the curve.
            float MouthWidth(JoinPoint join) =>
                join.After?.Width ?? (join.Source.RoundStub ? plan.BuildType.Width : 0);
            return CourseSlice.Fork(plan.Courses[i].m_Curve, curve,
                i == 0 ? MouthWidth(start) : 0,
                i == plan.Courses.Length - 1 ? MouthWidth(end) : 0);
        }

        internal static CompositionFlags EdgeFlags(EntityManager em, Entity road)
        {
            if (!em.HasComponent<Composition>(road)) return default;
            var data = em.GetComponentData<Composition>(road).m_Edge;
            return em.HasComponent<NetCompositionData>(data) ? em.GetComponentData<NetCompositionData>(data).m_Flags : default;
        }

        internal static bool? QuayLeft(CompositionFlags flags)
        {
            bool left = (flags.m_Left & CompositionFlags.Side.Raised) != 0;
            bool right = (flags.m_Right & CompositionFlags.Side.Raised) != 0;
            return left == right ? (bool?)null : left;
        }

        internal static bool OpenBridge(EntityManager em, Entity road)
        {
            var flags = EdgeFlags(em, road);
            return (flags.m_General & CompositionFlags.General.Elevated) != 0 &&
                ((flags.m_Left | flags.m_Right) & CompositionFlags.Side.Raised) == 0;
        }

        // At a portal the end of a section can be buried before the edge is.
        // Whole-edge inspections intentionally ignore both node compositions.
        internal static bool Tunnel(EntityManager em, Entity edge, bool? atEnd = null)
        {
            if (!em.HasComponent<Composition>(edge)) return false;
            var c = em.GetComponentData<Composition>(edge);
            bool Buried(Entity part) => em.HasComponent<NetCompositionData>(part) &&
                (em.GetComponentData<NetCompositionData>(part).m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
            return (atEnd.HasValue && Buried(atEnd.Value ? c.m_EndNode : c.m_StartNode)) || Buried(c.m_Edge);
        }

        internal bool Complete(RoadPlan plan)
        {
            if (plan.Junction && !MatchesJunctions(plan))
            {
                Problem = "The game did not join the selected approaches. Try Level or choose closer nodes.";
                return false;
            }
            int k = 0;
            for (int i = 0; i < plan.Courses.Length; ++i)
            {
                IncompletePart = i;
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
            IncompletePart = -1;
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

        private bool MatchesJunctions(RoadPlan plan)
        {
            var actual = new System.Collections.Generic.Dictionary<float3,Entity>();
            var positions = new System.Collections.Generic.Dictionary<Entity,float3>();
            bool Match(float3 p, Entity node)
            {
                if (actual.TryGetValue(p, out var seen)) return seen == node;
                if (positions.TryGetValue(node, out var at)) return at.Equals(p);
                actual.Add(p, node);
                positions.Add(node, p);
                return true;
            }
            for (int i = 0; i < Count; i++)
            {
                var part = parts[i];
                var course = plan.Courses[part.Part];
                if (part.From == 0 && !Match(course.m_StartPosition.m_Position, part.Ends.m_Start)) return false;
                if (part.To == 1 && !Match(course.m_EndPosition.m_Position, part.Ends.m_End)) return false;
            }
            return true;
        }
    }
}
