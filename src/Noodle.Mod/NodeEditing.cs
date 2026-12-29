using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal enum NodeAction { Move, Add, Remove, Slide }

    internal sealed partial class NetworkDesign
    {
        internal NodeAction NodeEdit { get; private set; }
        private float3 nodeTarget;

        internal void EditNode(HighwayPick pick, NodeAction action, float3 target)
        {
            Select(pick);
            NodeEdit = action;
            nodeTarget = target;
            Placed = true;
        }

        private string PrepareNode(EntityManager em, out RoadPlan plan)
        {
            plan = null;
            if (NodeEdit == NodeAction.Slide && Pick.BoundaryDegree >= 3)
                return SlideJunction(em, out plan);
            Chain = RoadRun.Around(em, Pick, 0, true, false);
            if (Chain == null || (NodeEdit != NodeAction.Add && Chain.Count != 2))
                return "Pick a node between two sections.";
            var source = new MoveFrame(em, Chain, Corners);
            var a = source.Axes[0];
            MoveFrame result;
            if (NodeEdit == NodeAction.Add)
            {
                float t = source.Reverse[0] ? 1 - Pick.T : Pick.T;
                result = source.Copy(0);
                CutAt(result, a, t);
            }
            else
            {
                var b = source.Axes[1];
                bool exact = TryRejoin(a, b, out var original);
                double middle = MathUtils.Length(a.xz), end = middle + MathUtils.Length(b.xz);
                var stations = new[] { 0d, middle, end };
                if (NodeEdit == NodeAction.Remove)
                {
                    if (!exact && !StationCurve.TryFit(Chain, stations, 0, end, out original, bestFit: true))
                        return "The two outside ends coincide.";
                    result = source.Joined(original);
                }
                else
                {
                    result = source.Copy();
                    if (exact)
                    {
                        MathUtils.Distance(original.xz, nodeTarget.xz, out float t);
                        if (t <= 0 || t >= 1) return "Slide between the neighbouring nodes.";
                        CutAt(result, original, t);
                    }
                    else
                    {
                        float da = MathUtils.Distance(a.xz, nodeTarget.xz, out float u);
                        float db = MathUtils.Distance(b.xz, nodeTarget.xz, out float v);
                        double at = da < db ? MathUtils.Length(MathUtils.Cut(a, new float2(0, u)).xz) :
                            middle + MathUtils.Length(MathUtils.Cut(b, new float2(0, v)).xz);
                        if (!(at > 0 && at < end) ||
                            !StationCurve.TryFit(Chain, stations, 0, at, out result.Axes[0], bestFit: true) ||
                            !StationCurve.TryFit(Chain, stations, at, end, out result.Axes[1], bestFit: true))
                            return "Slide between the neighbouring nodes.";
                        result.Positions[1] = result.Axes[0].d;
                    }
                    nodeTarget = result.Positions[1];
                    if (math.distancesq(nodeTarget, Pick.Position) < .000001f)
                        return "Drag along either section to slide this node.";
                }
            }
            var edit = new MoveEdit(source, result, Chain, new MoveGesture(source, Pick.Position));
            return MoveEdit.Prepare(em, this, new[] { edit }, out plan);
        }

        private string SlideJunction(EntityManager em, out RoadPlan plan)
        {
            plan = null;
            var arms = em.GetBuffer<ConnectedEdge>(Pick.Node, true);
            var edits = new MoveEdit[arms.Length];
            int guide = -1;
            float t = 0, nearest = math.length(nodeTarget.xz - Pick.Position.xz);
            // Orient each approach toward the junction. Project the drag
            // relative to its own mouth, even at an off-centre lane split.
            for (int i = 0; i < arms.Length; ++i)
            {
                var road = HighwaySection.ReadHeight(em, arms[i].m_Edge);
                if (road == null) return "A connection at this junction can't move.";
                var pick = new HighwayPick { First = road, Node = Pick.Node, Position = Pick.Position,
                    FromEnd = road.Ends.m_End == Pick.Node };
                var run = RoadRun.Around(em, pick, 0, true, false);
                if (run == null) return "Select the junction again.";
                var frame = new MoveFrame(em, run, Corners);
                edits[i] = new MoveEdit(frame, frame.Copy(), run, new MoveGesture(frame, Pick.Position));
                var axis = frame.Axes[0];
                float distance = MathUtils.Distance(axis.xz, axis.d.xz + (nodeTarget.xz - Pick.Position.xz), out float u);
                if (distance >= nearest || u >= 1) continue;
                nearest = distance;
                guide = i;
                t = u;
            }
            if (guide < 0 || t <= 0) return "Drag along a section up to the next node.";

            // The chart and primary highlight use the first edit.
            (edits[0], edits[guide]) = (edits[guide], edits[0]);
            Chain = edits[0].Run;
            var original = edits[0].Source.Axes[0];
            var cut = MathUtils.Cut(original, new float2(0, t));
            // Turn the other mouths with the guide so their separation and
            // crossing angles survive the slide. Leave the far handles fixed.
            float2 before = math.normalizesafe(original.d.xz - original.c.xz);
            float2 after = math.normalizesafe(cut.d.xz - cut.c.xz);
            float angle = math.atan2(before.x * after.y - before.y * after.x, math.dot(before, after));
            var rotation = float2x2.Rotate(angle);
            float3 Follow(float3 p)
            {
                var delta = p - original.d;
                delta.xz = math.mul(rotation, delta.xz);
                return cut.d + delta;
            }
            // The guide's exact cut also determines the shared centre.
            nodeTarget = Follow(Pick.Position);
            for (int i = 0; i < edits.Length; ++i)
            {
                var result = edits[i].Target;
                result.Positions[1] = nodeTarget;
                var old = edits[i].Source.Axes[0];
                result.Axes[0] = i == 0 ? cut : new Bezier4x3(old.a, old.b, Follow(old.c), Follow(old.d));
            }
            return MoveEdit.Prepare(em, this, edits, out plan);
        }

        private static void CutAt(MoveFrame result, Bezier4x3 axis, float t)
        {
            result.Axes[0] = MathUtils.Cut(axis, new float2(0, t));
            result.Axes[1] = MathUtils.Cut(axis, new float2(t, 1));
            result.Positions[1] = result.Axes[0].d;
        }

        // Invert a de Casteljau split using the two handles at the join.
        // An inserted node can then move or disappear without fitting a
        // new curve, even after a reload or on a steep S-bend.
        private static bool TryRejoin(Bezier4x3 a, Bezier4x3 b, out Bezier4x3 original)
        {
            original = default;
            float left = math.distance(a.d, a.c), right = math.distance(b.a, b.b);
            if (left == 0 || right == 0) return false;
            float t = left / (left + right);
            original = new Bezier4x3(a.a, a.a + (a.b - a.a) / t, b.d + (b.c - b.d) / (1 - t), b.d);
            return JoinPoint.Same(a, MathUtils.Cut(original, new float2(0, t))) &&
                   JoinPoint.Same(b, MathUtils.Cut(original, new float2(t, 1)));
        }
    }
}
