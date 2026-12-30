using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A simple path of existing edges. Storage order is independent of the
    // click order and the driving direction. This is the source route,
    // before a slope or a move inserts any additional nodes.
    internal sealed partial class RoadRun
    {
        internal readonly List<HighwaySection> Sections = new List<HighwaySection>();
        internal readonly List<bool> Reverse = new List<bool>();
        internal int Pivot, Forward, Backward;
        internal int[] Degrees;
        internal List<HighwaySection> Branches;
        private HashSet<Entity> routeNodes;
        private Fork[] forks;
        internal int Insert = -1;
        internal Entity NodeAt(int i) => i == Count ? End : From(i);
        internal int Count => Sections.Count;
        internal Entity Start => From(0);
        internal Entity End => To(Count - 1);
        private Entity From(int i) => Reverse[i] ? Sections[i].Ends.m_End : Sections[i].Ends.m_Start;
        internal Entity To(int i) => Reverse[i] ? Sections[i].Ends.m_Start : Sections[i].Ends.m_End;
        internal Bezier4x3 Axis(int i) => Reverse[i] ? MathUtils.Invert(Sections[i].Axis) : Sections[i].Axis;

        // The preview and history include the section beyond a raised branch
        // node for continuity. Only the arms touching the selected run get a trace.
        internal bool IsDirectBranch(HighwaySection arm)
        {
            if (routeNodes == null)
            {
                routeNodes = new HashSet<Entity>();
                for (int i = 0; i <= Count; ++i) routeNodes.Add(NodeAt(i));
            }
            return routeNodes.Contains(arm.Ends.m_Start) || routeNodes.Contains(arm.Ends.m_End);
        }

        internal bool MixedWidths { get; private set; }
        internal bool HasDedicatedFork { get; private set; }
        private bool alignForks;
        internal bool KeepAlignedFork()
        {
            if (!alignForks || !HasDedicatedFork || MixedWidths) return false;
            for (int i = 1; i < Count; ++i)
            {
                if (forks[i].Aligned) continue;
                var a = Axis(i - 1);
                var b = Axis(i);
                if (Degrees[i] != 2 || math.distance(a.d.xz, b.a.xz) > .05f ||
                    math.dot(math.normalizesafe(a.d.xz - a.c.xz), math.normalizesafe(b.b.xz - b.a.xz))
                        < math.cos(math.radians(.1f))) return false;
            }
            // The trunk and the sibling both stay in place.
            forks = null;
            alignForks = false;
            return true;
        }
        internal bool AdjustsBranch(Entity edge)
        {
            if (!alignForks || !HasDedicatedFork) return false;
            foreach (var fork in forks)
                if (fork.Dedicated && fork.Side == edge) return true;
            return false;
        }

        internal Bezier4x3[] SurveyMedians(EntityManager em, HighwayCatalog catalog, out float[] offsets,
            LaneAlignment alignment = LaneAlignment.Keep, bool alignBoth = true)
        {
            alignForks = alignBoth;
            HasDedicatedFork = MixedWidths = false;
            forks = null;
            offsets = new float[Count];
            var axes = new Bezier4x3[Count];
            for (int i = 0; i < Count; ++i) axes[i] = Axis(i);
            int anchor = 0, narrowest = int.MaxValue;
            if (Degrees != null && !Sections[0].Path)
            {
                for (int i = 1; i < Count; ++i)
                {
                    if (Degrees[i] < 3 || !MatchFork(em, catalog, axes, i, out var fork, out int lanes)) continue;
                    (forks ??= new Fork[Count])[i] = fork;
                    HasDedicatedFork |= fork.Dedicated;
                    if (!Sections[i].Rail && !fork.Dedicated) continue;
                    int branch = fork.TrunkFirst ? i : i - 1;
                    if (lanes < narrowest || lanes == narrowest && Sections[branch].Id.Index < Sections[anchor].Id.Index)
                    {
                        anchor = branch;
                        narrowest = lanes;
                    }
                }
            }
            // Align lanes still controls ordinary width changes elsewhere in
            // the selection. The fork owns only the step at its shared node.
            for (int i = 1; i < Count; ++i)
            {
                if (Sections[i].Rail || Sections[i].Path || alignBoth && forks?[i].Dedicated == true) continue;
                if (math.abs(Sections[i].Width - Sections[i-1].Width) > .01f ||
                    catalog.Find(Sections[i].Type)?.Offsets.Length != catalog.Find(Sections[i-1].Type)?.Offsets.Length)
                    MixedWidths = true;
            }
            bool explicitAlignment = MixedWidths && alignment != LaneAlignment.Keep;
            for (int i = 0; i < Count; i++)
                offsets[i] = explicitAlignment ? GuideOffset(LaneOffsets(em, Sections[i], Reverse[i], catalog), alignment) :
                    MixedWidths && i > 0 ? offsets[i-1] + Stagger(axes[i-1], axes[i]) :
                    MedianOffset(em, Sections[i], Reverse[i], catalog);
            if (forks != null && Sections[0].Rail) FollowForks(offsets, forks, anchor);
            else if (HasDedicatedFork && alignBoth) FollowForks(offsets, forks, anchor, dedicatedOnly: true);
            CenterMedians(axes, offsets);
            return axes;
        }

        private bool MatchFork(EntityManager em, HighwayCatalog catalog, Bezier4x3[] axes, int i,
            out Fork fork, out int lanes)
        {
            fork = default;
            lanes = 0;
            var node = NodeAt(i);
            var before = Sections[i - 1];
            var after = Sections[i];
            HighwaySection side = null;
            foreach (var edge in em.GetBuffer<ConnectedEdge>(node, true))
            {
                if (edge.m_Edge == before.Id || edge.m_Edge == after.Id) continue;
                var candidate = HighwaySection.ReadHeight(em, edge.m_Edge);
                if (!before.SameNetwork(candidate)) continue;
                // A crossing has no single complementary branch.
                if (side != null) return false;
                side = candidate;
            }
            if (side == null) return false;
            var left = LaneOffsets(em, before, Reverse[i - 1], catalog, out int leftFlow);
            var right = LaneOffsets(em, after, Reverse[i], catalog, out int rightFlow);
            lanes = math.min(left.Length, right.Length);
            bool Try(bool trunkFirst, out Fork match)
            {
                bool reverse = (side.Ends.m_End == node) == trunkFirst;
                var other = LaneOffsets(em, side, reverse, catalog, out int sideFlow);
                bool oneWay = !before.Rail && leftFlow != 0 && leftFlow == rightFlow && leftFlow == sideFlow;
                return Fork.TryMatch(side.Id, trunkFirst, axes[trunkFirst ? i - 1 : i],
                    axes[trunkFirst ? i : i - 1], reverse ? MathUtils.Invert(side.Axis) : side.Axis,
                    trunkFirst ? left : right, trunkFirst ? right : left, other, out match, oneWay);
            }
            return left.Length >= right.Length && Try(true, out fork) ||
                right.Length >= left.Length && Try(false, out fork);
        }

        internal float3 SmoothDisplacement(int i, Bezier4x3[] fitted, float3 guideDelta)
        {
            if (forks == null || forks[i].Side == Entity.Null) return guideDelta;
            var fork = forks[i];
            int trunk = fork.TrunkFirst ? i - 1 : i;
            return fork.Mouth(fitted[trunk]) - fork.Mouth(Axis(trunk));
        }
        internal Bezier4x3 CopyAxis(EntityManager em, int i, bool[] staggered)
        {
            var c = Axis(i);
            float3 End(int node, float3 mouth)
            {
                var p = em.GetComponentData<Node>(NodeAt(node)).m_Position;
                // Preserve a lateral step between the mouths of a lane change.
                // Only the shared logical node needs a single position.
                if (node == 0 || node == Count || staggered[node]) p.xz = mouth.xz;
                return p;
            }
            return Recenter(c, End(i, c.a), End(i + 1, c.d));
        }

        // The selected edge can already have a kink at its boundary. Match
        // the piece that will stay in the city, signed in A-to-B order.
        // At a junction there is no single continuation to follow.
        internal double? BoundaryGrade(EntityManager em, bool first)
        {
            var node = first ? Start : End;
            int degree = HighwaySection.Degree(em, node);
            if (degree == 1) return null;
            int i = first ? 0 : Count - 1;
            var current = Axis(i);
            var v = first ? current.b - current.a : current.d - current.c;
            if (degree == 2)
            {
                var pair = em.GetBuffer<ConnectedEdge>(node, true);
                var other = pair[pair[0].m_Edge == Sections[i].Id ? 1 : 0].m_Edge;
                if (em.HasComponent<Curve>(other) && em.HasComponent<Edge>(other))
                {
                    var c = em.GetComponentData<Curve>(other).m_Bezier;
                    bool ends = em.GetComponentData<Edge>(other).m_End == node;
                    var tangent = ends ? c.d - c.c : c.a - c.b;
                    if (math.lengthsq(tangent.xz) > .000001f &&
                        math.abs((ends ? c.d : c.a).y - (first ? current.a : current.d).y) < .025f)
                        v = first ? tangent : -tangent;
                }
            }
            return 100.0 * v.y / Math.Max(.001, math.length(v.xz));
        }

        private static HighwaySection Next(EntityManager em, Entity node, HighwaySection prior)
        {
            if (HighwaySection.Degree(em, node) != 2) return null;
            var edges = em.GetBuffer<ConnectedEdge>(node, true);
            var next = edges[edges[0].m_Edge == prior.Id ? 1 : 0].m_Edge;
            var road = HighwaySection.ReadHeight(em, next);
            return prior.SameNetwork(road) ? road : null;
        }

        private bool Extend(HighwaySection road, bool reverse, bool before)
        {
            if (road == null || Count >= NativeFit.MaxSegments || Sections.Exists(s => s.Id == road.Id)) return false;
            int f = reverse ? road.Backward : road.Forward, b = reverse ? road.Forward : road.Backward;
            if (Count == 0) { Forward = f; Backward = b; }
            else
            {
                // Offset mouths can share a node at a lane change. The
                // gesture preserves each mouth relative to its own node.
                if (!Sections[0].SameNetwork(road)) return false;
                var node = before == reverse ? road.Ends.m_End : road.Ends.m_Start;
                if (node == (before ? End : Start)) return false;
            }
            int index = before ? 0 : Count;
            Sections.Insert(index, road);
            Reverse.Insert(index, reverse);
            return true;
        }

        internal static RoadRun Around(EntityManager em, HighwayPick pick, double reach, bool single, bool whole,
            HashSet<Entity> selection = null)
        {
            var run = new RoadRun();
            if (!run.Extend(pick.First, !pick.FromEnd, false)) return null;
            if (pick.Second != null && !run.Extend(pick.Second, pick.Second.Ends.m_End == pick.Node, false)) return null;
            run.Pivot = 1;
            if (pick.Interior) run.Insert = 0;
            bool group = selection?.Count > 1;
            if (single && !group) return run;

            // Walk by network connectivity, never by proximity. A deck
            // crossing itself or a tunnel below a road is still one path.
            double range = group || whole || reach == 0 ? double.PositiveInfinity : reach;
            double left = MathUtils.Length(pick.First.Axis.xz), right = pick.Second == null ? 0 : MathUtils.Length(pick.Second.Axis.xz);
            if (pick.Interior)
            {
                left = MathUtils.Length(MathUtils.Cut(run.Axis(0), new float2(0, pick.FromEnd ? pick.T : 1 - pick.T)).xz);
                right = MathUtils.Length(pick.First.Axis.xz) - left;
            }
            bool Visit(bool before, ref double distance)
            {
                if (distance >= range || run.Count + (pick.Interior && !whole ? 1 : 0) >= NativeFit.MaxSegments) return false;
                var at = before ? run.Start : run.End;
                var next = Next(em, at, run.Sections[before ? 0 : run.Count - 1]);
                if (next == null || !run.Extend(next, before ? next.Ends.m_Start == at : next.Ends.m_End == at, before))
                    return false;
                if (before)
                {
                    ++run.Pivot;
                    if (pick.Interior) ++run.Insert;
                }
                distance += MathUtils.Length(next.Axis.xz);
                return true;
            }
            bool walkA = true, walkB = pick.Interior || pick.Second != null;
            while (walkA || walkB)
            {
                if (walkA) walkA = Visit(true, ref left);
                if (walkB) walkB = Visit(false, ref right);
            }
            if (group && !whole && (single || reach > 0))
            {
                // The requested reach starts outside the outermost grips.
                // Keep at least one incident edge on either side, even for
                // Selection mode, to preserve connections to fixed nodes.
                int a = run.Pivot, b = a;
                for (int i = 0; i <= run.Count; ++i)
                    if (selection.Contains(run.NodeAt(i))) { a = Math.Min(a, i); b = Math.Max(b, i); }
                double limit = single ? 0 : reach;
                for (double d = 0; a > 0 && (d == 0 || d < limit);) d += MathUtils.Length(run.Axis(--a).xz);
                for (double d = 0; b < run.Count && (d == 0 || d < limit);) d += MathUtils.Length(run.Axis(b++).xz);
                run.Reverse.RemoveRange(b, run.Count - b);
                run.Sections.RemoveRange(b, run.Count - b);
                run.Reverse.RemoveRange(0, a);
                run.Sections.RemoveRange(0, a);
                run.Pivot -= a;
            }
            return run;
        }

        // Network Tools' connected-edge adjustment (RoadShapeToolSystem.Jobs.cs,
        // Luca Rager, MIT). Translate each branch endpoint and handle together
        // in three dimensions. Both endpoints can be on the same selected run.
        internal bool IncludeBranches(EntityManager em, Dictionary<Entity, float3> positions, Bezier4x3[] fitted,
            Action<HighwaySection, Bezier4x3> add, int[] nodeIndices, bool slope)
        {
            var seen = new HashSet<Entity>();
            foreach (var road in Sections) seen.Add(road.Id);
            Dictionary<(Entity edge, Entity node), float> handles = null;
            void Include(HighwaySection road)
            {
                if (seen.Add(road.Id)) (Branches ??= new List<HighwaySection>()).Add(road);
            }
            float3 Change(Entity node) => positions.TryGetValue(node, out var pos)
                ? pos - em.GetComponentData<Node>(node).m_Position : default;
            bool FollowGrade(int i, HighwaySection arm)
            {
                var node = NodeAt(i);
                bool start = arm.Ends.m_Start == node;
                var far = start ? arm.Ends.m_End : arm.Ends.m_Start;
                var side = TranslateEnds(start ? arm.Axis : MathUtils.Invert(arm.Axis), Change(node), Change(far));
                int at = nodeIndices?[i] ?? i;
                var left = MathUtils.Invert(fitted[at - 1]);
                var right = fitted[at];
                var heading = JunctionGrade.Heading(side);
                bool forward = math.dot(heading, JunctionGrade.Heading(right)) >
                               math.dot(heading, JunctionGrade.Heading(left));
                var main = forward ? right : left;
                int section = forward ? i : i - 1;
                var old = forward ? Axis(section) : MathUtils.Invert(Axis(section));
                if (main.Equals(old) || !JunctionGrade.TryMatch(main, Sections[section].Width,
                    side, arm.Width, out var matched, out bool follow)) return false;

                // Grade the mouth even if the junction itself stayed at the
                // same height. Never move another selection or junction.
                handles ??= new Dictionary<(Entity, Entity), float>();
                handles[(arm.Id, node)] = matched.b.y;
                if (!follow || positions.ContainsKey(far)) return true;
                var next = Next(em, far, arm);
                if (next == null) return true;
                bool nextStart = next.Ends.m_Start == far;
                var outside = nextStart ? next.Ends.m_End : next.Ends.m_Start;
                if (positions.ContainsKey(outside) || !em.HasComponent<Node>(outside)) return true;

                // Carry the incline across the shared pavement, then ease
                // back to the unchanged far end of the following section.
                var position = em.GetComponentData<Node>(far).m_Position;
                float lift = matched.d.y - side.d.y;
                position.y += lift;
                positions.Add(far, position);
                handles[(arm.Id, far)] = matched.c.y;
                var tail = nextStart ? next.Axis : MathUtils.Invert(next.Axis);
                handles[(next.Id, far)] = tail.a.y + lift +
                    JunctionGrade.Rise(matched.d - matched.c, tail.b.xz - tail.a.xz);
                Include(next);
                return true;
            }
            Bezier4x3 Align(HighwaySection arm, Bezier4x3 c)
            {
                if (handles != null)
                {
                    if (handles.TryGetValue((arm.Id, arm.Ends.m_Start), out float a)) c.b.y = a;
                    if (handles.TryGetValue((arm.Id, arm.Ends.m_End), out float b)) c.c.y = b;
                }
                if (forks == null) return c;
                for (int i = 1; i < Count; ++i)
                {
                    var fork = forks[i];
                    if (fork.Side != arm.Id) continue;
                    bool start = arm.Ends.m_Start == NodeAt(i);
                    int selected = fork.TrunkFirst ? i : i - 1;
                    int at = nodeIndices?[i] ?? i;
                    if (arm.Rail || alignForks && fork.Dedicated)
                        c = fork.AlignSide(fitted[fork.TrunkFirst ? at - 1 : at], c, start);
                    else
                    {
                        // TranslateEnds already moved this end with the node.
                        // Apply the same translation to its reference frame.
                        var delta = Change(NodeAt(i));
                        c = fork.FollowRoad(TranslateEnds(Axis(selected), delta, delta),
                            fitted[fork.TrunkFirst ? at : at - 1], c, start);
                    }
                }
                return c;
            }
            for (int i = 0; i <= Count; ++i)
            {
                // At a moved endpoint even a two-edge node has an outside
                // section that must follow the change in height.
                bool endpoint = i == 0 || i == Count;
                if (Degrees[i] <= (endpoint ? 1 : 2)) continue;
                var node = NodeAt(i);
                bool moved = math.lengthsq(Change(node)) >= 1e-8f ||
                    !endpoint && forks != null && forks[i].Side != Entity.Null;
                bool grade = slope && !endpoint && !Sections[i].Rail && !Sections[i].Path;
                if (!moved && !grade) continue;
                var connected = em.GetBuffer<ConnectedEdge>(node, true);
                for (int j = 0; j < connected.Length; ++j)
                {
                    var id = connected[j].m_Edge;
                    if (i > 0 && id == Sections[i - 1].Id || i < Count && id == Sections[i].Id) continue;
                    var arm = HighwaySection.ReadHeight(em, id);
                    if (arm == null || !em.HasComponent<Node>(arm.Ends.m_Start) || !em.HasComponent<Node>(arm.Ends.m_End))
                    {
                        if (moved) return false;
                        continue;
                    }
                    bool matched = grade && Sections[i].SameNetwork(arm) && FollowGrade(i, arm);
                    if (moved || matched) Include(arm);
                }
            }
            // An arm can return to another selected junction. Resolve both
            // ends before emitting it once for preview and history.
            if (Branches != null)
                foreach (var arm in Branches)
                    add(arm, Align(arm, TranslateEnds(arm.Axis, Change(arm.Ends.m_Start), Change(arm.Ends.m_End))));
            return true;
        }

        internal bool Current(EntityManager em)
        {
            for (int i = 0; i < Count; ++i)
                if (!Sections[i].Current(em) || (i > 0 && HighwaySection.Degree(em, From(i)) != (Degrees?[i] ?? 2)))
                    return false;
            if (Branches != null)
                foreach (var branch in Branches)
                    if (!branch.Current(em)) return false;
            return true;
        }
    }

    // A pair of surviving nodes can enclose several old or new sections.
    // Keep the correspondence even if the total count hasn't changed.
    internal sealed class RunCuts
    {
        internal readonly List<(int From, int To, int Start, int End)> Changes =
            new List<(int, int, int, int)>();
        private readonly int[] source, last;
        internal int Count => source.Length;
        internal int Source(int i) => source[i];
        internal int LastSource(int i) => last[i];

        internal RunCuts(int[] nodes)
        {
            source = new int[nodes[nodes.Length - 1]];
            last = new int[source.Length];
            int from = 0;
            for (int to = 1; to < nodes.Length; ++to)
            {
                if (nodes[to] < 0) continue;
                for (int j = nodes[from]; j < nodes[to]; ++j)
                {
                    source[j] = from;
                    last[j] = to - 1;
                }
                if (to > from + 1 || nodes[to] > nodes[from] + 1)
                    Changes.Add((from, to, nodes[from], nodes[to]));
                from = to;
            }
        }

        internal RunCuts Inverse()
        {
            var nodes = new int[Count + 1];
            for (int i = 0; i < Count; ++i)
                nodes[i] = i > 0 && source[i - 1] == source[i] ? -1 : source[i];
            nodes[Count] = last[Count - 1] + 1;
            return new RunCuts(nodes);
        }
    }

    internal sealed partial class NetworkDesign
    {
        // The first fitted.Length entries are the selected route in A-to-B
        // order. Each individual curve keeps its original storage direction.
        // Add any moving side arms once, after the route, for exact replay.
        private RoadPlan Relocate(EntityManager em, Dictionary<Entity, float3> positions, Bezier4x3[] fitted,
            int[] nodeIndices = null)
        {
            var courses = new List<NetCourse>(fitted.Length);
            var originals = new List<Entity>(fitted.Length);
            var types = new List<Entity>(fitted.Length);
            var cuts = nodeIndices == null ? null : new RunCuts(nodeIndices);
            if (cuts?.Changes.Count == 0) cuts = null;
            List<TopologyRecord.Section> removed = null;
            float3 Position(Entity node) => positions.TryGetValue(node, out var pos)
                ? pos : em.GetComponentData<Node>(node).m_Position;
            void Append(HighwaySection road, Bezier4x3 curve, Entity a, Entity b, bool replace)
            {
                var course = RoadPlan.Course(curve, a, b, 0, 1);
                if (a != Entity.Null) course.m_StartPosition.m_Position = Position(a);
                if (b != Entity.Null) course.m_EndPosition.m_Position = Position(b);
                ElevationProfile.KeepOffsets(em, ref course, road.Id);
                courses.Add(course);
                types.Add(road.Type);
                originals.Add(replace ? Entity.Null : road.Id);
            }
            void Add(HighwaySection road, Bezier4x3 curve) =>
                Append(road, curve, road.Ends.m_Start, road.Ends.m_End, false);
            for (int j = 0; j < fitted.Length; ++j)
            {
                int i = cuts?.Source(j) ?? j;
                int last = cuts?.LastSource(j) ?? j;
                int from = nodeIndices?[i] ?? j, to = nodeIndices?[last + 1] ?? j + 1;
                var road = Chain.Sections[i];
                var curve = fitted[j];
                var a = j == from ? Chain.NodeAt(i) : Entity.Null;
                var b = j + 1 == to ? Chain.NodeAt(last + 1) : Entity.Null;
                // Adjacent fresh endpoints must have bit-identical XYZ.
                if (a == Entity.Null) curve.a = fitted[j - 1].d;
                if (Chain.Reverse[i]) { curve = MathUtils.Invert(curve); (a, b) = (b, a); }
                Append(road, curve, a, b, last != i || to > from + 1);
            }
            if (cuts != null)
            {
                removed = new List<TopologyRecord.Section>();
                foreach (var group in cuts.Changes)
                    for (int i = group.From; i < group.To; ++i)
                        removed.Add(new TopologyRecord.Section(em, Chain.Sections[i].Id));
            }
            if (!Chain.IncludeBranches(em, positions, fitted, Add, nodeIndices, Mode == WorkMode.Slope)) return null;
            var plan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray(), originals: originals.ToArray())
                { Design = this, RunCuts = cuts, Remove = removed };
            plan.Heights = HeightEdits.For(em, plan);
            return plan;
        }

        internal Bezier4x3[] SmoothGuide;

        private string PrepareRun(EntityManager em, HighwayCatalog catalog, out RoadPlan plan)
        {
            plan = null;
            Chain = SelectedRun(em);
            if (Chain == null) return "Select connected nodes with at least one node between them.";
            int count = Chain.Count;
            var axes = Chain.SurveyMedians(em, catalog, out var medians, Alignment, AlignForks);
            var knots = new LanePose[count + 1];
            for (int i = 0; i <= count; ++i)
            {
                var curve = axes[i == count ? count - 1 : i];
                float3 p = i == count ? curve.d : curve.a;
                float2 t = math.normalizesafe(i == count ? curve.d.xz - curve.c.xz : curve.b.xz - curve.a.xz);
                knots[i] = new LanePose(p.x, -p.z, p.y, t.x, -t.y);
            }
            double? initial = Chain.BoundaryGrade(em, true);
            double? final = Chain.BoundaryGrade(em, false);
            bool keepShape = Bend == 0 && Smoothing == DefaultSmoothing && Refit == 0 && !EvenGrade &&
                Alignment == LaneAlignment.Keep && Chain.KeepAlignedFork();
            NativeSegment[] fitted = null;
            var survey = new LanePose[count][];
            for (int i = 0; i < count; i++) survey[i] = Points(axes[i]);
            if (!keepShape && !ThroughSolver.TryRefit(knots, Bend, Eased, EvenGrade, initial, final, out fitted,
                out _, survey, Smoothing, Refit * .01, AlignmentSolver.Preference(Pick.First.Rail, Pick.First.Path)))
                return Refit > 0 ? "Try a shorter stretch or reduce Refit to keep this turn." :
                    "This section doubles back too sharply. Pick a shorter stretch or reduce the bend.";
            var positions = new Dictionary<Entity, float3>();
            positions.Add(Chain.End, em.GetComponentData<Node>(Chain.End).m_Position);
            var curves = new LanePose[count][];
            SmoothGuide = new Bezier4x3[count];
            for (int i = 0; i < count; ++i)
            {
                var curve = SmoothGuide[i] = keepShape ? axes[i] : RoadPlan.Cubic(fitted[i], false);
                if (!EvenGrade && Refit == 0)
                {
                    // A new horizontal fit normally recomputes both grade handles.
                    // Retain all four original elevations, including at a fork.
                    var old = Chain.Axis(i);
                    curve.a.y = old.a.y;
                    curve.b.y = old.b.y;
                    curve.c.y = old.c.y;
                    curve.d.y = old.d.y;
                    SmoothGuide[i] = curve;
                }
                curves[i] = Points(curve);
            }
            var physical = new Bezier4x3[count];
            for (int i = 0; i < count; ++i)
                physical[i] = keepShape ? Chain.Axis(i) : RoadPlan.OffsetAxis(SmoothGuide[i], -medians[i]);
            for (int i = 0; i < count; ++i)
            {
                // At a fork the logical node follows the trunk, even when
                // its fitted guide is several tracks away from the middle.
                var node = Chain.NodeAt(i);
                var position = em.GetComponentData<Node>(node).m_Position;
                if (i > 0)
                {
                    var delta = Chain.SmoothDisplacement(i, physical, SmoothGuide[i].a - axes[i].a);
                    if (!EvenGrade) delta.y = 0;
                    position += delta;
                }
                positions.Add(node, position);
            }
            // The guide is for the chart. At a shared junction each physical
            // approach can retain a different elevation. Validate the actual
            // fitted sections below, independently of the chart.
            Path = ConnectPath.ExistingProfile(curves);
            int[] indices = null;
            physical = ReduceRun(em, physical, ref indices, i => medians[i - 1] != medians[i]);
            var result = Relocate(em, positions, physical, indices);
            if (result == null) return "A side connection here is fixed. Choose an end at this junction.";
            for (int i = 0; i < result.Courses.Length; ++i)
            {
                var road = i < physical.Length ? Chain.Sections[result.RunCuts?.Source(i) ?? i] : Chain.Branches[i - physical.Length];
                if (!ConnectPath.TryFromBeziers(new[] { Points(result.Courses[i].m_Curve) }, out var section) ||
                    section.FoldsInsideEdge(road.Width))
                    return "This turn folds back on itself. Reduce the bend or choose a longer stretch.";
            }
            plan = result;
            return "Checking the curve…";
        }
    }
}
