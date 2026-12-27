using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Copy the actual centreline at a constant horizontal distance.</summary>
    public static class ParallelFit
    {
        public enum Problem { None, Fold, Fit }
        // More than one native cubic can be needed for an original section.
        // Retain the index and parameter interval for direction and validation.
        // A circular join belongs to the preceding road's end station [1,1].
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
            out Span[] spans) => FitSurvey(survey, distance, _ => halfWidth, out spans);

        public static Problem TryFit(IReadOnlyList<LanePose[]> survey, double distance, IReadOnlyList<double> halfWidths,
            out Span[] spans)
        {
            spans = null;
            if (halfWidths == null || halfWidths.Count != survey?.Count) return Problem.Fit;
            return FitSurvey(survey, distance, i => halfWidths[i], out spans);
        }

        private static Problem FitSurvey(IReadOnlyList<LanePose[]> survey, double distance, System.Func<int, double> width,
            out Span[] spans)
        {
            spans = null;
            if (survey == null || survey.Count == 0 || survey.Count > NativeFit.MaxSegments ||
                !LanePose.Finite(distance)) return Problem.Fit;
            var curves = new NativeSegment[survey.Count];
            var from = new double[survey.Count];
            var to = new double[survey.Count];
            var turns = new double[survey.Count];
            for (int i = 0; i < survey.Count; ++i)
            {
                if (survey[i]?.Length != 4 || !LanePose.Finite(width(i)) || width(i) < 0) return Problem.Fit;
                curves[i] = new NativeSegment(survey[i]);
                to[i] = 1;
                if (i == 0) continue;
                var a = curves[i - 1].At(1);
                var b = curves[i].At(0);
                if (!a.IsValid || !b.IsValid || a.DistanceTo(b) > .035 || Abs(a.Z - b.Z) > .025)
                    return Problem.Fit;
                double turn = Atan2(a.Tx * b.Ty - a.Ty * b.Tx, a.Tx * b.Tx + a.Ty * b.Ty);
                if (Abs(turn * distance) <= .035) continue;
                if (turn * distance > 0)
                {
                    // The offsets overlap on the inside. Trim to the actual
                    // intersection, which can lie on two curved approaches.
                    if (!Trim(curves[i - 1], curves[i], distance, from[i - 1], out to[i - 1], out from[i]))
                        return Problem.Fold;
                }
                else turns[i] = turn;
            }

            var result = new List<Span>(survey.Count);
            for (int i = 0; i < curves.Length; ++i)
            {
                double halfWidth = width(i);
                double previous = i > 0 ? width(i - 1) : halfWidth;
                var start = new Sample(curves[i], from[i], distance);
                var end = new Sample(curves[i], to[i], distance);
                if (!start.Valid(halfWidth) || !end.Valid(halfWidth) || to[i] <= from[i]) return Problem.Fold;
                int first = result.Count;
                // Space the two cuts using the widths at this junction.
                // The arc itself continues the preceding section.
                bool rounded = turns[i] != 0 && Abs(turns[i] * distance) >= Max(NativeFit.MinimumSpan, previous + halfWidth);
                if (rounded)
                {
                    // A circular outside join stays exactly one offset from
                    // the corner, even on a switchback. It needs no extension
                    // of the original roads or new nodes on the original.
                    var prior = new Sample(curves[i - 1], 1, distance);
                    if (!Round(result, i - 1, prior, start, turns[i], distance, previous)) return Problem.Fold;
                }
                var error = Fit(curves[i], i, from[i], to[i], start, end, distance, halfWidth, result);
                if (error != Problem.None) return error;
                if (i > 0 && !rounded)
                {
                    // An arc shorter than one road width would leave two
                    // junctions almost on top of one another. Use the meeting
                    // point of the tangents for this small outside corner.
                    double extend = turns[i] == 0 ? 0 : Abs(distance) * Tan(Abs(turns[i]) / 2);
                    if (!Join(result, first, extend)) return Problem.Fold;
                }
            }
            spans = result.ToArray();
            return Problem.None;
        }

        private static bool Trim(NativeSegment a, NativeSegment b, double d, double first, out double t, out double u)
        {
            t = 1;
            u = 0;
            for (int step = 0; step < 20; ++step)
            {
                var left = new Sample(a, t, d);
                var right = new Sample(b, u, d);
                var p = left.Pose;
                var q = right.Pose;
                double x = q.X - p.X, y = q.Y - p.Y;
                if (x * x + y * y < 1e-12) return t > first && u < 1;
                double det = p.Tx * q.Ty - p.Ty * q.Tx;
                if (Abs(det) < 1e-10 || !(left.Speed > 0 && right.Speed > 0)) return false;
                double dt = (x * q.Ty - y * q.Tx) / (left.Speed * det);
                double du = (x * p.Ty - y * p.Tx) / (right.Speed * det);
                double nextT = Max(first, Min(1, t + dt));
                double nextU = Max(0, Min(1, u + du));
                if (nextT == t && nextU == u) return false;
                t = nextT;
                u = nextU;
            }
            return false;
        }

        private static bool Join(List<Span> spans, int index, double extend)
        {
            var left = spans[index - 1];
            var right = spans[index];
            var p = left.Curve.At(1);
            var q = right.Curve.At(0);
            double x = (p.X + q.X + (p.Tx - q.Tx) * extend) * .5;
            double y = (p.Y + q.Y + (p.Ty - q.Ty) * extend) * .5;
            double z = (p.Z + q.Z) * .5;
            if (!(extend <= NativeFit.MaxLength)) return false;

            // Move the adjacent control with its endpoint to preserve both
            // heading and grade. The two trims can be at different heights.
            LanePose Point(NativePoint v) => new LanePose(v.X, v.Y, v.Z, 1, 0);
            LanePose Shift(NativePoint v, LanePose end) =>
                new LanePose(v.X + (x - end.X), v.Y + (y - end.Y), v.Z + (z - end.Z), 1, 0);
            var join = new LanePose(x, y, z, 1, 0);
            var a = left.Curve;
            var b = right.Curve;
            spans[index - 1] = new Span(new NativeSegment(new[] { Point(a.A), Point(a.B), Shift(a.C, p), join }),
                left.Source, left.From, left.To);
            spans[index] = new Span(new NativeSegment(new[] { join, Shift(b.B, q), Point(b.C), Point(b.D) }),
                right.Source, right.From, right.To);
            return true;
        }

        private static bool Round(List<Span> output, int source, Sample a, Sample b, double turn,
            double d, double halfWidth)
        {
            double radius = Abs(d);
            if (!(radius > halfWidth)) return false;
            double length = radius * Abs(turn);
            int n = (int)Ceiling(Max(Abs(turn) / (PI / 2), length / NativeFit.MaxLength));
            if (n < 1 || n > NativeFit.MaxSegments - output.Count) return false;
            double handle = 4.0 / 3 * radius * Tan(Abs(turn) / (4 * n));
            var start = a.Pose;
            var finish = b.Pose;
            double cx = start.X + d * start.Ty, cy = start.Y - d * start.Tx;
            // Interpolate the deck between the two endpoint grades.
            double rise = finish.Z - start.Z;
            double ga = a.Grade * .01, gb = b.Grade * .01;
            double k = 3 * rise - length * (2 * ga + gb), m = length * (ga + gb) - 2 * rise;
            LanePose Handle(LanePose v, double h, double grade) =>
                new LanePose(v.X + h * v.Tx, v.Y + h * v.Ty, v.Z + h * grade, v.Tx, v.Ty);
            var p = start;
            double g = ga;
            for (int i = 1; i <= n; ++i)
            {
                double t = (double)i / n, c = Cos(turn * t), s = Sin(turn * t);
                double tx = start.Tx * c - start.Ty * s, ty = start.Tx * s + start.Ty * c;
                double z = start.Z + t * (ga * length + t * (k + m * t));
                double next = ga + t * (2 * k + 3 * m * t) / length;
                var q = i == n ? finish : new LanePose(cx - d * ty, cy + d * tx, z, tx, ty);
                var arc = new NativeSegment(new[] { p, Handle(p, handle, g), Handle(q, -handle, next), q });
                output.Add(new Span(arc, source, 1, 1));
                p = q;
                g = next;
            }
            return true;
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
