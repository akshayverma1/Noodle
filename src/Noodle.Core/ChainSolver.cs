using System;
using System.Collections.Generic;

namespace Noodle.Core
{
    public static partial class ThroughSolver
    {
        // Retain the whole route, including the interior observations.
        // A zero smoothing length interpolates each old node exactly.
        public static bool TrySmooth(IReadOnlyList<LanePose> original, double bend, bool eased, bool evenGrade,
            double? startGrade, double? endGrade, out NativeSegment[] segments, out ConnectPath design,
            IReadOnlyList<LanePose[]> survey = null, double smoothing = 160)
            => TryRefit(original, bend, eased, evenGrade, startGrade, endGrade, out segments, out design,
                survey, smoothing, 0, 0);

        // Smoothing length filters local imperfections. Freedom separately
        // releases the old route towards a fresh fit between fixed contacts.
        public static bool TryRefit(IReadOnlyList<LanePose> original, double bend, bool eased, bool evenGrade,
            double? startGrade, double? endGrade, out NativeSegment[] segments, out ConnectPath design,
            IReadOnlyList<LanePose[]> survey, double smoothing, double freedom, double preferredRadius)
        {
            segments = null;
            design = null;
            if (!Valid(original) || !LanePose.Finite(startGrade ?? 0) || !LanePose.Finite(endGrade ?? 0) ||
                !(freedom >= 0 && freedom <= 1)) return false;
            int last = original.Count - 1;
            if (survey != null)
            {
                if (survey.Count != last) return false;
                for (int i = 0; i < survey.Count; i++)
                    if (survey[i]?.Length != 4 || survey[i][0].DistanceTo(original[i]) > .03 ||
                        survey[i][3].DistanceTo(original[i + 1]) > .03) return false;
            }
            var fit = new SpiralFit(original, eased, bend, smoothing, survey);
            if (!fit.Solve()) return false;
            if (freedom > 0)
            {
                var a = original[0];
                var b = original[last];
                ConnectPath direct;
                if (!(Math.Abs(bend) >= .01
                    ? ConnectSolver.TrySolve(a, b, out direct, bend: bend, eased: eased)
                    : AlignmentSolver.TryConnect(a, b, out direct, preferredRadius, eased: eased))) return false;
                // Retain the winding of a loop. A short cut straight across
                // a full turn is never an intermediate smoothing position.
                if (survey != null && (!AlignmentQuality.TryMeasure(survey, out var measured) ||
                    Math.Abs(measured.Sweep - AlignmentQuality.Measure(direct).Sweep) > Math.PI)) return false;
                var at = new double[last + 1];
                for (int i = 0; i < last; ++i)
                    at[i + 1] = at[i] + (survey == null ? original[i].DistanceTo(original[i + 1]) : MeasureRun(survey[i]));
                for (int i = 1; i < last; ++i)
                {
                    var p = fit.Knots[i];
                    var q = direct.At(at[i] / at[last] * direct.Length);
                    fit.Knots[i] = new LanePose(p.X + freedom * (q.X - p.X), p.Y + freedom * (q.Y - p.Y),
                        p.Z, p.Tx, p.Ty);
                }
            }
            if (!TrySolve(fit.Knots, out design, eased, lockStart: true, lockEnd: true)) return false;
            if (evenGrade)
                design = design.WithVertical(VerticalCurve.Between(original[0].Z, original[last].Z,
                    design.Length, startGrade ?? 0, endGrade ?? 0));
            var knots = new LanePose[last + 1];
            var lengths = new double[last];
            for (int i = 0; i <= last; ++i)
            {
                double station = i == 0 ? 0 : design.EndStation(i - 1);
                var q = design.At(station);
                double height = evenGrade ? q.Z : original[i].Z;
                knots[i] = new LanePose(q.X, q.Y, height, q.Tx, q.Ty, q.Curvature);
                if (i < last) lengths[i] = design.Pieces[i].Length;
            }
            if (!evenGrade) segments = Cubics(knots, lengths, startGrade, endGrade);
            else
            {
                segments = new NativeSegment[last];
                for (int i = 0; i < last; ++i)
                    segments[i] = new NativeSegment(knots[i], knots[i + 1], lengths[i],
                        design.GradeAt(i == 0 ? 0 : design.EndStation(i - 1)), design.GradeAt(design.EndStation(i)));
            }
            return true;
        }

        private static bool Valid(IReadOnlyList<LanePose> chain)
        {
            if (chain == null || chain.Count < 3 || chain.Count > NativeFit.MaxSegments + 1) return false;
            for (int i = 0; i < chain.Count; ++i)
                if (!chain[i].IsValid || i > 0 && chain[i].DistanceTo(chain[i - 1]) < .001) return false;
            return true;
        }

        private static NativeSegment[] Cubics(LanePose[] knots, double[] lengths, double? start, double? end)
        {
            var ends = new LanePose[lengths.Length];
            Array.Copy(knots, 1, ends, 0, ends.Length);
            return Cubics(knots, ends, lengths, start, end);
        }

        private static NativeSegment[] Cubics(LanePose[] knots, LanePose[] ends, double[] lengths, double? start, double? end)
        {
            int count = lengths.Length;
            var slopes = new double[count];
            for (int i = 0; i < count; ++i)
                slopes[i] = 100 * (ends[i].Z - knots[i].Z) / lengths[i];
            var result = new NativeSegment[count];
            double grade = start ?? slopes[0];
            for (int i = 0; i < count; ++i)
            {
                // The harmonic mean gives a common grade and avoids creating
                // an unintended crest between two existing height samples.
                double next = end ?? slopes[i];
                if (i < count - 1)
                {
                    double l = lengths[i], r = lengths[i + 1];
                    next = slopes[i] * slopes[i + 1] <= 0 ? 0 :
                        3 * (l + r) / ((2 * r + l) / slopes[i] + (2 * l + r) / slopes[i + 1]);
                }
                result[i] = new NativeSegment(knots[i], ends[i], lengths[i], grade, next);
                grade = next;
            }
            return result;
        }
    }
}
