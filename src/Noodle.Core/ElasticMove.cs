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

        public static bool TryElastic(IReadOnlyList<LanePose> original, IReadOnlyList<double> stations,
            int pivot, LanePose target, double stiffness, bool single, bool[] corners,
            double? startGrade, double? endGrade, out NativeSegment[] segments,
            IReadOnlyList<bool> selected = null)
        {
            segments = null;
            if (original == null || original.Count < 2 || original.Count > NativeFit.MaxSegments + 1 ||
                stations?.Count != original.Count || corners != null && corners.Length != original.Count ||
                selected != null && selected.Count != original.Count ||
                !target.IsValid || !LanePose.Finite(startGrade ?? 0) || !LanePose.Finite(endGrade ?? 0) ||
                !(stiffness >= 0 && stiffness <= 100)) return false;
            int n = original.Count - 1;
            if (pivot < 0 || pivot > n || selected != null && !selected[pivot] ||
                (pivot == 0 || selected?[0] == true) && startGrade.HasValue ||
                (pivot == n || selected?[n] == true) && endGrade.HasValue) return false;
            var source = original[pivot];
            double dx = target.X - source.X, dy = target.Y - source.Y, dz = target.Z - source.Z;
            double travel = Sqrt(dx * dx + dy * dy);
            var moved = new LanePose[n + 1];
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
                    i < grip ? startGrade.HasValue : endGrade.HasValue);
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
                moved[i] = new LanePose(p.X + weight * dx, p.Y + weight * dy, p.Z + weight * dz, p.Tx, p.Ty);
                if (i > 0 && moved[i].DistanceTo(moved[i - 1]) < .001) return false;
            }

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

            // Preserve a uniform grade when moving an open road in plan.
            // At a junction or across a crest/dip preserve existing height
            // stations. Never raise an unrelated endpoint to fix a slope.
            bool uniform = selected == null && !startGrade.HasValue && !endGrade.HasValue && Abs(dz) < 1e-7 && !single;
            double slope = (original[n].Z - original[0].Z) / (stations[n] - stations[0]);
            for (int i = 1; uniform && i < n; ++i)
                uniform = Abs(original[i].Z - original[0].Z - slope * (stations[i] - stations[0])) < .001;
            if (uniform)
            {
                double z = original[0].Z;
                LanePose Height(LanePose p, double height) => new LanePose(p.X, p.Y, height, p.Tx, p.Ty, p.Curvature);
                for (int i = 0; i < n; i++)
                {
                    from[i] = Height(from[i], z);
                    z += length[i] * slope;
                    to[i] = Height(to[i], z);
                }
            }
            segments = Cubics(from, to, length, startGrade, endGrade);
            return true;
        }
    }
}
