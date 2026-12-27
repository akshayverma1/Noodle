using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    public static partial class ThroughSolver
    {
        // Measure distance along the road, including hairpins.
        // A very long pull progressively
        // recruits neighbours, even with a high stiffness setting.
        internal static double PullWeight(double distance, double extent, double drag, double stiffness, bool fixedEnd)
        {
            if (distance <= 0) return 1;
            if (extent <= 0 || fixedEnd && distance >= extent) return 0;
            double rate = 1.55 * Exp(.023 * stiffness), s = extent / rate;
            double width = Sqrt(s * s + .62 * .62 * drag * drag);
            double Kernel(double u) => (1 + u + u * u / 3) * Exp(-u);
            double w = Kernel(distance / width);
            if (!fixedEnd) return w;
            double end = Kernel(extent / width);
            return end > .999999999 ? 1 - Pow(distance / extent, 2) : (w - end) / (1 - end);
        }

        // Cubic arc length in plan, including a provisional grip between
        // two original nodes. Use the same origin on both sides of a cut.
        public static double MeasureRun(LanePose[] curve, double until = 1)
        {
            if (curve?.Length != 4 || !(until >= 0 && until <= 1)) return double.NaN;
            var s = new NativeSegment(curve);
            double sum = 0;
            for (int part = 0; part < 4; ++part)
            for (int i = 0; i < Nodes.Length; ++i)
            {
                s.At((part * 2 + 1 + Nodes[i]) * until / 8, out double right);
                s.At((part * 2 + 1 - Nodes[i]) * until / 8, out double left);
                sum += (left + right) * Weights[i];
            }
            return sum * until / 8;
        }

        private static bool TryPull(IReadOnlyList<LanePose> original, IReadOnlyList<double> stations,
            int pivot, LanePose delta, double stiffness, bool single, bool[] corners,
            bool fixedStart, bool fixedEnd, IReadOnlyList<bool> selected, out LanePose[] moved,
            out double[] weights)
        {
            moved = null;
            weights = null;
            if (original == null || original.Count < 2 || original.Count > NativeFit.MaxSegments + 1 ||
                stations?.Count != original.Count || corners != null && corners.Length != original.Count ||
                selected != null && selected.Count != original.Count ||
                !delta.IsValid || !(stiffness >= 0 && stiffness <= 100)) return false;
            int n = original.Count - 1;
            if (pivot < 0 || pivot > n || selected != null && !selected[pivot] ||
                (pivot == 0 || selected?[0] == true) && fixedStart ||
                (pivot == n || selected?[n] == true) && fixedEnd) return false;
            double dx = delta.X, dy = delta.Y, dz = delta.Z;
            double travel = Sqrt(dx * dx + dy * dy);
            moved = new LanePose[n + 1];
            weights = new double[n + 1];
            // Combine influences by their maximum, never by addition.
            // Every grip gets exactly one full displacement. Dragging the
            // same group by a different member yields the same geometry.
            double Influence(int i, int grip)
            {
                if (i == grip) return 1;
                if (single) return 0;
                double at = stations[grip];
                return PullWeight(Abs(stations[i] - at),
                    i < grip ? at - stations[0] : stations[n] - at, travel, stiffness,
                    i < grip ? fixedStart : fixedEnd);
            }
            for (int i = 0; i <= n; i++)
            {
                if (!original[i].IsValid || !LanePose.Finite(stations[i]) ||
                    i > 0 && stations[i] - stations[i - 1] < .001) return false;
                var p = original[i];
                double weight = Influence(i, pivot);
                if (selected != null)
                    for (int j = 0; j <= n && weight < 1; ++j)
                        if (j != pivot && selected[j]) weight = Max(weight, Influence(i, j));
                weights[i] = weight;
                moved[i] = new LanePose(p.X + weight * dx, p.Y + weight * dy, p.Z + weight * dz, p.Tx, p.Ty);
                if (i > 0 && moved[i].DistanceTo(moved[i - 1]) < .001) return false;
            }
            return true;
        }

        // Apply a smooth displacement field to the existing cubics. Rebuilding
        // from the node centres alone can straighten a bend, collapse the two
        // offset mouths of an asymmetric join, or rotate a junction on a click.
        public static bool TryDrag(IReadOnlyList<LanePose> nodes, IReadOnlyList<double> stations,
            int pivot, LanePose delta, double stiffness, bool single, bool[] corners,
            bool fixedStart, bool fixedEnd, IReadOnlyList<bool> selected, IReadOnlyList<LanePose[]> survey,
            bool holdStartTangent, bool holdEndTangent, out LanePose[] moved, out NativeSegment[] segments)
        {
            segments = null;
            if (!TryPull(nodes, stations, pivot, delta, stiffness, single, corners, fixedStart, fixedEnd,
                selected, out moved, out var weights) || survey?.Count != nodes.Count - 1) return false;
            int n = survey.Count;
            double Rate(int i) => (weights[i + 1] - weights[i]) / (stations[i + 1] - stations[i]);
            double Derivative(int node, int span)
            {
                if (node == 0) return holdStartTangent || fixedStart ? 0 : Rate(0);
                if (node == n) return holdEndTangent || fixedEnd ? 0 : Rate(n - 1);
                if (corners?[node] == true) return Rate(span);
                // A monotone cubic prevents overshoot at each grip and at
                // the start of an unchanged stretch. Both handles receive
                // the same change of tangent per metre of original curve.
                double left = Rate(node - 1), right = Rate(node);
                if (left * right <= 0) return 0;
                return 2 * left * right / (left + right);
            }
            LanePose Shift(LanePose p, double w) =>
                new LanePose(p.X + delta.X * w, p.Y + delta.Y * w, p.Z + delta.Z * w, 1, 0);
            segments = new NativeSegment[n];
            for (int i = 0; i < n; ++i)
            {
                var c = survey[i];
                if (c?.Length != 4) return false;
                double a = weights[i], d = weights[i + 1];
                double b = a + Derivative(i, i) * c[0].DistanceTo(c[1]);
                double e = d - Derivative(i + 1, i) * c[2].DistanceTo(c[3]);
                segments[i] = new NativeSegment(new[] { Shift(c[0], a), Shift(c[1], b),
                    Shift(c[2], e), Shift(c[3], d) });
            }
            return true;
        }

        // Compare the two physical cubics on the same interval, using the
        // local section width. A tight existing entrance elsewhere on the
        // run must not veto a drag which leaves that entrance untouched.
        public static bool IntroducesFold(LanePose[] before, LanePose[] after, double width)
        {
            if (before?.Length != 4 || after?.Length != 4 || !(width > 0)) return true;
            var source = new NativeSegment(before);
            var target = new NativeSegment(after);
            double steps = Max(16, Ceiling(2 * (after[0].DistanceTo(after[1]) +
                after[1].DistanceTo(after[2]) + after[2].DistanceTo(after[3]))));
            if (!(steps < ConnectSolver.MaxSamples)) return true;
            for (int j = 0; j <= steps; ++j)
            {
                var p = target.At(j / steps);
                if (!p.IsValid) return true;
                if (!p.FoldsInsideEdge(width)) continue;
                var old = source.At(j / steps);
                // A translated cubic can round each of its float handles
                // differently in world coordinates. Allow a small relative
                // tolerance only where the old curve was already as tight.
                if (!old.IsValid || old.Curvature * p.Curvature <= 0 ||
                    Abs(p.Curvature) > Abs(old.Curvature) * 1.005) return true;
            }
            return false;
        }

        public static bool TryElastic(IReadOnlyList<LanePose> original, IReadOnlyList<double> stations,
            int pivot, LanePose target, double stiffness, bool single, bool[] corners,
            double? startGrade, double? endGrade, out NativeSegment[] segments,
            IReadOnlyList<bool> selected = null)
        {
            segments = null;
            if (original == null || pivot < 0 || pivot >= original.Count || !target.IsValid ||
                !LanePose.Finite(startGrade ?? 0) || !LanePose.Finite(endGrade ?? 0)) return false;
            int n = original.Count - 1;
            var p0 = original[pivot];
            var delta = new LanePose(target.X - p0.X, target.Y - p0.Y, target.Z - p0.Z, 1, 0);
            if (!TryPull(original, stations, pivot, delta, stiffness, single, corners, startGrade.HasValue,
                endGrade.HasValue, selected, out var moved, out _)) return false;

            // One solve per smooth section. A square corner participates in
            // displacement once, but owns an incoming and outgoing tangent.
            var from = new LanePose[n];
            var to = new LanePose[n];
            var length = new double[n];
            int start = 0;
            for (int last = 1; last <= n; ++last)
            {
                if (last < n && (corners == null || !corners[last])) continue;
                var points = new ArraySegment<LanePose>(moved, start, last - start + 1);
                if (!TryAngles(points, false, start == 0 && startGrade.HasValue, last == n && endGrade.HasValue,
                    out var theta, out var spans)) return false;
                for (int j = 0; j < spans.Length; ++j)
                {
                    LanePose Pose(int k, double curvature)
                    {
                        var p = moved[start + k];
                        return new LanePose(p.X, p.Y, p.Z, Cos(theta[k]), Sin(theta[k]), curvature);
                    }
                    from[start + j] = Pose(j, spans[j].First);
                    to[start + j] = Pose(j + 1, spans[j].Last);
                    length[start + j] = spans[j].Length;
                }
                start = last;
            }

            // Keep the surveyed heights even on a constant grade. Changing
            // the horizontal length of a section changes its grade.
            segments = Cubics(from, to, length, startGrade, endGrade);
            return true;
        }
    }
}
