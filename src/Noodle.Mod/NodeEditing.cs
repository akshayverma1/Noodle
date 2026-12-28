using Colossal.Mathematics;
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
