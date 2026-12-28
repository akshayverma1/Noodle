using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Join consecutive cubics using the original, unmodified curve as the reference.
    /// Indices map old nodes to the result, with -1 for a removed node.</summary>
    public static class SpanReduction
    {
        public static LanePose[][] Reduce(IReadOnlyList<LanePose[]> curves, Func<int, bool> keep,
            out int[] indices, double halfWidth = 0, double position = NativeFit.PositionTolerance,
            Func<int, double, LanePose> reference = null, bool exactCurvature = false)
        {
            int n = curves.Count;
            var original = new NativeSegment[n];
            var distance = new double[n + 1];
            for (int i = 0; i < n; ++i)
            {
                original[i] = new NativeSegment(curves[i]);
                double length = 0;
                var previous = original[i].At(0);
                for (int j = 1; j <= 16; ++j)
                {
                    var p = original[i].At(j / 16d);
                    length += previous.DistanceTo(p);
                    previous = p;
                }
                distance[i + 1] = distance[i] + length;
            }

            var chosen = new LanePose[n][];
            bool Fits(int i, int end)
            {
                if (!Join(original, distance, i, end, distance[end] - distance[i], halfWidth, position,
                    reference, exactCurvature, out var fit)) return false;
                chosen[i] = fit;
                return true;
            }
            bool Required(int i) => keep?.Invoke(i) == true || !Continuous(original[i - 1], original[i]);
            var next = Choose(distance, Required, Fits);
            indices = new int[n + 1];
            var result = new List<LanePose[]>(n);
            for (int i = 0; i < n; i = next[i])
            {
                result.Add(chosen[i] ?? curves[i]);
                for (int j = i + 1; j < next[i]; ++j) indices[j] = -1;
                indices[next[i]] = result.Count;
            }
            return result.ToArray();
        }

        // Score continuations before fitting them. The first successful fit
        // at each start index is optimal and the caller can retain it.
        internal static int[] Choose(double[] distance, Func<int, bool> keep, Func<int, int, bool> fits,
            bool existing = true)
        {
            // Prefer the smallest number of spans, then the most even spacing.
            // Comparing against original samples avoids accumulating error as
            // successive pairs of nodes disappear.
            int n = distance.Length - 1;
            var count = new int[n + 1];
            var cost = new double[n + 1];
            var next = new int[n];
            var rejected = new int[n + 1];
            int limit = n;
            for (int i = n - 1; i >= 0; --i)
            {
                if (i + 1 < n && keep?.Invoke(i + 1) == true) limit = i + 1;
                while (limit > i + 1 && distance[limit] - distance[i] > NativeFit.MaxLength + 1e-6) --limit;
                while (true)
                {
                    count[i] = n + 1;
                    int best = 0;
                    for (int end = i + 1; end <= limit; ++end)
                    {
                        if (rejected[end] == i + 1 || count[end] + 1 > count[i]) continue;
                        double length = distance[end] - distance[i];
                        double score = cost[end] + length * length;
                        if (count[end] + 1 == count[i] && score >= cost[i]) continue;
                        best = end;
                        count[i] = count[end] + 1;
                        cost[i] = score;
                    }
                    // Original sections already fit. With trial stations,
                    // neighbours must pass the fit and spacing checks too.
                    if (best == 0 || existing && best == i + 1 || fits(i, best))
                    {
                        next[i] = best;
                        break;
                    }
                    rejected[best] = i + 1;
                }
            }

            return count[0] <= n ? next : null;
        }

        private static bool Continuous(NativeSegment a, NativeSegment b)
        {
            var p = a.At(1);
            var q = b.At(0);
            return p.IsValid && q.IsValid && p.DistanceTo(q) <= .01 && Abs(p.Z - q.Z) <= .01 &&
                p.Tx * q.Tx + p.Ty * q.Ty >= Cos(NativeFit.JoinTolerance) &&
                Abs(a.GradeAt(1) - b.GradeAt(0)) < .1;
        }

        private static bool Join(NativeSegment[] original, double[] distance, int start, int end,
            double length, double halfWidth, double position, Func<int, double, LanePose> reference, bool exactCurvature,
            out LanePose[] controls)
        {
            controls = null;
            var first = original[start];
            var last = original[end - 1];
            var a = first.At(0);
            var b = last.At(1);
            if (!(length > 0 && a.IsValid && b.IsValid && a.DistanceTo(b) > .001)) return false;
            var candidate = new NativeSegment(a, b, length, first.GradeAt(0), last.GradeAt(1));
            double endError = Max(Abs(candidate.At(0).Curvature - a.Curvature),
                Abs(candidate.At(1).Curvature - b.Curvature));
            if (exactCurvature && endError > 1e-8) return false;
            double previous = -1, peak = 0, integrated = 0;
            for (int i = start; i < end; ++i)
            {
                double size = distance[i + 1] - distance[i];
                int steps = Max(reference == null ? 8 : 32, (int)Ceiling(size / 3));
                double priorError = 0;
                LanePose prior = default;
                for (int j = 0; j <= steps; ++j)
                {
                    double u = j / (double)steps;
                    var p = reference == null ? original[i].At(u) : reference(i, u);
                    double t = (distance[i] - distance[start] + size * u) / length;
                    if (j == steps && i == end - 1) t = 1;
                    else if (j != 0 || i != start)
                        for (int k = 0; k < 5; ++k)
                        {
                            var x = candidate.At(t, out double speed);
                            if (!(speed > 0)) return false;
                            double advance = ((p.X - x.X) * x.Tx + (p.Y - x.Y) * x.Ty) / speed;
                            t = Max(0, Min(1, t + advance));
                            if (Abs(advance) < 1e-9) break;
                        }
                    var q = candidate.At(t);
                    if (!(p.IsValid && q.IsValid && (j == 0 || t > previous) &&
                        p.DistanceTo(q) <= position && Abs(p.Z - q.Z) <= NativeFit.HeightTolerance &&
                        Abs(original[i].GradeAt(u) - candidate.GradeAt(t)) <= NativeFit.GradeTolerance &&
                        p.Tx * q.Tx + p.Ty * q.Ty >= Cos(NativeFit.HeadingTolerance) &&
                        Abs(q.Curvature) * halfWidth < 1)) return false;
                    double error = Abs(q.Curvature - p.Curvature);
                    peak = Max(peak, error);
                    if (j > 0) integrated += .5 * (error + priorError) * p.DistanceTo(prior);
                    priorError = error;
                    prior = p;
                    previous = t;
                }
            }
            if (!NativeFit.AcceptCurvature(peak, integrated, endError)) return false;
            LanePose Point(NativePoint p) => new LanePose(p.X, p.Y, p.Z, 1, 0);
            controls = new[] { Point(candidate.A), Point(candidate.B), Point(candidate.C), Point(candidate.D) };
            return true;
        }
    }
}
