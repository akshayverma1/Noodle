using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Copy the actual centreline at a constant horizontal distance.</summary>
    public static class ParallelFit
    {
        public enum Problem { None, Corner, Fold, Fit }
        // More than one native cubic can be needed for an original section.
        // Retain the index and parameter interval for direction and validation.
        public readonly struct Span
        {
            public readonly NativeSegment Curve;
            public readonly int Source;
            public readonly double From, To;
            internal Span(NativeSegment curve, int source, double from, double to)
            { Curve = curve; Source = source; From = from; To = to; }
        }

        // Offsetting by d along the unit normal changes ds to (1-d k) ds.
        // A linear curvature law on the source does not stay linear in the
        // copy. Height follows the source station, including on a grade.
        private readonly struct Sample
        {
            internal readonly LanePose Pose;
            internal readonly double Speed, Grade;
            internal Sample(NativeSegment curve, double t, double d)
            {
                var p = curve.At(t, out var ds);
                double scale = 1 - d * p.Curvature, u = 1 - t;
                Pose = new LanePose(p.X - p.Ty * d, p.Y + p.Tx * d, p.Z, p.Tx, p.Ty,
                    p.Curvature / scale);
                Speed = ds * scale;
                Grade = 300 * (u * u * (curve.B.Z - curve.A.Z) + 2 * u * t * (curve.C.Z - curve.B.Z)
                    + t * t * (curve.D.Z - curve.C.Z)) / Speed;
            }
            internal bool Valid(double halfWidth) => Speed > 1e-6 && Pose.IsValid && LanePose.Finite(Grade)
                && Abs(Pose.Curvature) * halfWidth < 1;
        }

        public static Problem TryFit(IReadOnlyList<LanePose[]> survey, double distance, double halfWidth,
            out Span[] spans)
        {
            spans = null;
            if (survey == null || survey.Count == 0 || survey.Count > NativeFit.MaxSegments ||
                !LanePose.Finite(distance) || !(halfWidth >= 0)) return Problem.Fit;
            var result = new List<Span>(survey.Count);
            Sample end = default;
            for (int i = 0; i < survey.Count; ++i)
            {
                if (survey[i]?.Length != 4) return Problem.Fit;
                var curve = new NativeSegment(survey[i]);
                var start = new Sample(curve, 0, distance);
                if (!start.Valid(halfWidth)) return Problem.Fold;
                if (i > 0 && (end.Pose.DistanceTo(start.Pose) > .035 || Abs(end.Pose.Z - start.Pose.Z) > .025))
                    return Problem.Corner;
                end = new Sample(curve, 1, distance);
                if (!end.Valid(halfWidth)) return Problem.Fold;
                var error = Fit(curve, i, 0, 1, start, end, distance, halfWidth, result);
                if (error != Problem.None) return error;
            }
            spans = result.ToArray();
            return Problem.None;
        }

        private static Problem Fit(NativeSegment curve, int index, double from, double to, Sample a, Sample b,
            double d, double halfWidth, List<Span> output)
        {
            if (output.Count >= NativeFit.MaxSegments) return Problem.Fit;
            double interval = to - from;
            double mid = (from + to) * .5;
            var centre = new Sample(curve, mid, d);
            if (!centre.Valid(halfWidth)) return Problem.Fold;
            const int n = 16;
            double length = a.Speed + b.Speed;
            for (int j = 1; j < n; ++j)
            {
                var p = new Sample(curve, from + j * interval / n, d);
                if (!p.Valid(halfWidth)) return Problem.Fold;
                length += p.Speed * (j % 2 == 0 ? 2 : 4);
            }
            length *= interval / (3 * n);
            if (!(length > .001)) return Problem.Fit;
            if (length <= NativeFit.MaxLength)
            {
                // Preserve native parametrisation first (exact for a
                // straight road). A curvature-matched pair of handles is
                // usually much closer on a circular or spiral transition.
                LanePose Handle(Sample p, double scale)
                {
                    var v = p.Pose;
                    double h = scale * p.Speed * interval / 3;
                    return new LanePose(v.X + v.Tx * h, v.Y + v.Ty * h, v.Z + h * p.Grade * .01, v.Tx, v.Ty);
                }
                var candidate = new NativeSegment(new[] { a.Pose, Handle(a, 1), Handle(b, -1), b.Pose });
                if (Accurate(curve, from, interval, d, candidate, halfWidth) ||
                    Accurate(curve, from, interval, d, candidate = new NativeSegment(a.Pose, b.Pose, length, a.Grade, b.Grade), halfWidth))
                {
                    output.Add(new Span(candidate, index, from, to));
                    return Problem.None;
                }
            }
            if (interval <= 1.0 / 1024 || length < 1) return Problem.Fit;
            var first = Fit(curve, index, from, mid, a, centre, d, halfWidth, output);
            return first == Problem.None ? Fit(curve, index, mid, to, centre, b, d, halfWidth, output) : first;
        }

        // Match along the normal of the *source*, rather than comparing
        // equal Bezier parameters or just endpoints. Each normal must reach
        // the copy once, in increasing order, with the same station height.
        private static bool Accurate(NativeSegment source, double from, double interval, double d,
            NativeSegment copy, double halfWidth)
        {
            double last = -1;
            for (int j = 0; j <= 32; ++j)
            {
                double t = j / 32.0;
                var target = new Sample(source, from + t * interval, d);
                if (!target.Valid(halfWidth)) return false;
                var p = target.Pose;
                for (int k = 0; k < 5 && j != 0 && j != 32; ++k)
                {
                    var b = copy.At(t, out double speed);
                    double v = speed * (p.Tx * b.Tx + p.Ty * b.Ty);
                    if (!(v > .0001)) return false;
                    double error = ((p.X - b.X) * p.Tx + (p.Y - b.Y) * p.Ty) / v;
                    t = Min(1, Max(0, t + error));
                    if (Abs(error) < 1e-9) break;
                }
                var q = copy.At(t);
                if (!(t > last && q.IsValid && p.DistanceTo(q) < .012 && Abs(p.Z - q.Z) < .015 &&
                    p.Tx * q.Tx + p.Ty * q.Ty > .999998 && Abs(q.Curvature) * halfWidth < 1 &&
                    Abs(q.Curvature - p.Curvature) < .0004)) return false;
                last = t;
            }
            return true;
        }
    }
}
