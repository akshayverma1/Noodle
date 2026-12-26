using System;
using Noodle.Core;
using static Noodle.Core.LoopSolver;
using static System.Math;

namespace Noodle.Tests
{
    internal enum LoopKind { Direct, Return }

    internal readonly struct LoopLimits
    {
        public readonly LoopKind Kind;
        public readonly double Minimum, Maximum, FixedMinimum, ShiftA, ShiftB;

        internal LoopLimits(LoopKind kind, double minimum, double maximum, double fixedMinimum,
            double shiftA, double shiftB)
        {
            Kind = kind;
            Minimum = minimum;
            Maximum = maximum;
            FixedMinimum = fixedMinimum;
            ShiftA = shiftA;
            ShiftB = shiftB;
        }
    }

    // Only for replaying the frozen 2D fixtures and historical in-game
    // captures. The shipping tool always fits a grade-separated crossing.
    internal static class PrototypeLoops
    {
        private struct Layout
        {
            public LoopKind Kind;
            public double LeadA, LeadB, Sweep, Factor, RunA, RunB, Ratio, Maximum;
            public double InTurn, OutTurn, InRadius, OutRadius;
        }

        private static bool TryLayout(LanePose a, LanePose b, bool right, bool eased,
            double ratio, double radius, out Layout layout, double halfWidth = 0)
        {
            layout = new Layout { Ratio = ratio, Maximum = double.PositiveInfinity };
            double distance = a.DistanceTo(b);
            if (!a.IsValid || !b.IsValid || !(distance >= .1 && distance <= ConnectSolver.MaxSamples)
                || !(ratio >= .1 && ratio <= 1.25)) return false;
            double start = Atan2(a.Ty, a.Tx), end = Atan2(b.Ty, b.Tx);
            double ra = eased ? a.CurvatureRate : 0, rb = eased ? b.CurvatureRate : 0;
            layout.LeadA = Lead(a.Curvature, ra, distance);
            layout.LeadB = Lead(b.Curvature, rb, distance);
            double u = start + ConnectSolver.TurnAt(1, a.Curvature, 0, layout.LeadA, eased, ra, 0);
            double v = end - ConnectSolver.TurnAt(1, 0, b.Curvature, layout.LeadB, eased, 0, rb);
            double sign = right ? 1 : -1;
            double turn = sign * Wrap(v - u);
            if (turn < 0) turn += 2 * PI;
            layout.Sweep = sign * turn;

            double x = b.X - a.X;
            double y = b.Y - a.Y;
            ConnectSolver.Integrate(start + PI, a.Curvature, 0, layout.LeadA, 0, 1, ref x, ref y, eased, ra, 0);
            ConnectSolver.Integrate(v + PI, 0, b.Curvature, layout.LeadB, 0, 1, ref x, ref y, eased, 0, rb);

            if (turn > 185 * PI / 180 && turn < 352 * PI / 180)
            {
                layout.Kind = LoopKind.Direct;
                layout.Ratio = Min(ratio, .82 * (2 * PI - turn));
                layout.Factor = -Span(turn, layout.Ratio, eased) / (2 * Cos(turn / 2));
                if (!(layout.Factor > .001)) return false;
                layout.RunA = (x * Sin(v) - y * Cos(v)) / Sin(layout.Sweep);
                layout.RunB = (y * Cos(u) - x * Sin(u)) / Sin(layout.Sweep);
                return LanePose.Finite(layout.RunA) && LanePose.Finite(layout.RunB);
            }

            // Same-direction straights need two counterturns to avoid crossing
            // one of the approaches. Solve their radii on the two bisectors.
            // This also covers shallow oblique exits on parallel highways.
            double bearing = Atan2(y, x), chord = Sqrt(x * x + y * y);
            if (Cos(bearing - u) < .15 || Cos(bearing - v) < .15) return false;
            layout.Kind = LoopKind.Return;
            const double wide = 225 * PI / 180;
            layout.Sweep = sign * wide;
            double alpha = Wrap(bearing - layout.Sweep * .5 - u);
            double beta = Wrap(v - bearing - layout.Sweep * .5);
            if (alpha * sign >= 0 || beta * sign >= 0 || Max(Abs(alpha), Abs(beta)) > PI * .91) return false;
            double phi = u + alpha * .5 - bearing, psi = v - beta * .5 - bearing;
            double determinant = Sin(psi - phi);
            if (Abs(determinant) < .01) return false;
            double f = Sin(psi) / (determinant * Span(alpha, .86, eased));
            double g = -Sin(phi) / (determinant * Span(beta, .86, eased));
            double minor = Min(f, g);
            if (!(minor > 0)) return false;
            double core = Span(wide, ratio, eased);
            layout.InTurn = alpha;
            layout.OutTurn = beta;
            layout.InRadius = (chord - core * radius) * f;
            layout.OutRadius = (chord - core * radius) * g;
            // The two counterturns must have positive radius. Width and
            // native node fit are evaluated separately on the real road.
            layout.Maximum = (chord - (halfWidth + .001) / minor) / core;
            return true;
        }

        // A ramp departs its parent at an angle. A metre along the parent
        // therefore changes both tangent runs. Intersect the two run bounds
        // with the available rectangle and minimize total movement at a vertex.
        private static bool SlideDirect(Layout layout, double radius, double roomA, double roomB,
            double turnA, double turnB, out double moveA, out double moveB)
        {
            double sin = Sin(layout.Sweep);
            double aa = Sin(layout.Sweep + turnA) / sin, ab = Sin(turnB) / sin;
            double ba = -Sin(turnA) / sin, bb = Sin(layout.Sweep - turnB) / sin;
            double a = -layout.RunA - radius * layout.Factor;
            double b = -layout.RunB - radius * layout.Factor;
            double best = double.PositiveInfinity, x = 0, y = 0;
            void Consider(double p, double q)
            {
                const double eps = 1e-7;
                if (!(p >= -eps && p <= roomA + eps && q >= -eps && q <= roomB + eps)) return;
                p = Max(0, Min(p, roomA));
                q = Max(0, Min(q, roomB));
                if (aa * p + ab * q < a - eps || ba * p + bb * q < b - eps || p + q >= best) return;
                x = p;
                y = q;
                best = p + q;
            }
            for (int i = 0; i < 2; ++i)
            {
                double p = i * roomA, q = i * roomB;
                Consider(p, 0);
                Consider(p, roomB);
                if (Abs(ab) > 1e-12) Consider(p, (a - aa * p) / ab);
                if (Abs(bb) > 1e-12) Consider(p, (b - ba * p) / bb);
                if (Abs(aa) > 1e-12) Consider((a - ab * q) / aa, q);
                if (Abs(ba) > 1e-12) Consider((b - bb * q) / ba, q);
            }
            double det = aa * bb - ab * ba;
            if (Abs(det) > 1e-12) Consider((bb * a - ab * b) / det, (aa * b - ba * a) / det);
            moveA = x;
            moveB = y;
            return LanePose.Finite(best);
        }

        public static bool TryLimits(LanePose a, LanePose b, bool right, double radius,
            double availableA, double availableB, out LoopLimits limits, bool eased = false,
            double ratio = SpiralRatio, double turnA = 0, double turnB = 0, double halfWidth = 0)
        {
            limits = default;
            if (!(radius > 0) || !LanePose.Finite(radius) || !LanePose.Finite(availableA) ||
                !LanePose.Finite(availableB) || availableA < 0 || availableB < 0 ||
                !LanePose.Finite(turnA) || !LanePose.Finite(turnB) ||
                !(halfWidth >= 0) || !LanePose.Finite(halfWidth) ||
                !TryLayout(a, b, right, eased, ratio, radius, out var layout, halfWidth)) return false;
            double fixedMin = 0, minimum = 0, shiftA = 0, shiftB = 0;
            if (layout.Kind == LoopKind.Direct)
            {
                // Shifting a curved pick changes its heading. Only a straight
                // runway can use the exact tangent-distance calculation.
                if (layout.LeadA > 0) availableA = 0;
                if (layout.LeadB > 0) availableB = 0;
                double Lower(double aa, double bb) => Max(0,
                    Max(-layout.RunA - aa, -layout.RunB - bb) / layout.Factor);
                fixedMin = Lower(0, 0);
                if (turnA == 0 && turnB == 0)
                {
                    minimum = Lower(availableA, availableB);
                    shiftA = Max(0, -layout.RunA - radius * layout.Factor);
                    shiftB = Max(0, -layout.RunB - radius * layout.Factor);
                }
                else
                {
                    // Both tangent runs grow with radius. The feasible set
                    // can only grow. Keep sub-metre precision for typed values.
                    double hi = fixedMin;
                    for (int n = 0; n < 50 && hi - minimum > 1e-8; ++n)
                    {
                        double mid = (minimum + hi) * .5;
                        if (SlideDirect(layout, mid, availableA, availableB, turnA, turnB, out _, out _)) hi = mid;
                        else minimum = mid;
                    }
                    minimum = hi;
                    if (radius >= minimum && !SlideDirect(layout, radius, availableA, availableB,
                        turnA, turnB, out shiftA, out shiftB)) return false;
                }
            }
            else if (layout.Kind == LoopKind.Return && layout.LeadA == 0 && layout.LeadB == 0 &&
                availableA + availableB > 0)
            {
                // Parallel, same-direction straights can make a wider return
                // by retreating along A and advancing along B. Keep the two
                // movements balanced until one side runs out of straight.
                double u = Atan2(a.Ty, a.Tx) - turnA, v = Atan2(b.Ty, b.Tx) - turnB;
                if (Abs(Wrap(u - v)) < 1e-5)
                {
                    double Capacity(double sum, double reserve, out double x, out double y)
                    {
                        x = Min(availableA, Max(sum / 2, sum - availableB));
                        y = Min(availableB, Max(0, sum - x));
                        var p = new LanePose(a.X - x * Cos(u), a.Y - x * Sin(u), a.Z, a.Tx, a.Ty);
                        var q = new LanePose(b.X + y * Cos(v), b.Y + y * Sin(v), b.Z, b.Tx, b.Ty);
                        return TryLayout(p, q, right, eased, ratio, radius, out var moved, reserve) &&
                            moved.Kind == LoopKind.Return ? moved.Maximum : 0;
                    }
                    double hi = Min(availableA + availableB, Max(0, ConnectSolver.MaxSamples - a.DistanceTo(b)));
                    double expanded = Capacity(hi, halfWidth, out _, out _);
                    // When sliding is enabled, prefer gentle counterturns if
                    // there is room. A fixed end or a shorter road never
                    // loses a valid radius just for missing that preference.
                    double reserve = Max(halfWidth, radius * .55 - .001);
                    if (Capacity(hi, reserve, out _, out _) < radius) reserve = halfWidth;
                    if (radius > Capacity(0, reserve, out _, out _) && radius <= expanded)
                    {
                        double lo = 0;
                        for (int i = 0; i < 36; ++i)
                        {
                            double mid = (lo + hi) / 2;
                            if (Capacity(mid, reserve, out _, out _) >= radius) hi = mid;
                            else lo = mid;
                        }
                        Capacity(hi, reserve, out shiftA, out shiftB);
                    }
                    layout.Maximum = Max(layout.Maximum, expanded);
                }
            }
            limits = new LoopLimits(layout.Kind, minimum, layout.Maximum, fixedMin, shiftA, shiftB);
            return true;
        }

        public static bool TryMinimumRadius(LanePose a, LanePose b, bool right, out double minimum)
        {
            minimum = 0;
            if (!TryLimits(a, b, right, 1, 0, 0, out var limits) || limits.Maximum <= 0) return false;
            minimum = Ceiling(limits.Minimum - 1e-8);
            return true;
        }

        /// <summary>Radius in metres, positive-clockwise right turns in plan, entry grade in percent.</summary>
        public static bool TrySolve(LanePose a, LanePose b, double radius, bool right, double entryGrade,
            out ConnectPath path, bool eased = false, double ratio = SpiralRatio)
        {
            path = null;
            if (!(radius > 0) || !LanePose.Finite(radius) || !LanePose.Finite(entryGrade)
                || !TryLayout(a, b, right, eased, ratio, radius, out var layout) || radius > layout.Maximum) return false;
            if (layout.Kind == LoopKind.Return && !(layout.InRadius > 0 && layout.OutRadius > 0)) return false;
            var reference = new LoopSolver.Layout
            {
                Ratio = layout.Ratio, Sweep = layout.Sweep, Factor = layout.Factor, RunA = layout.RunA, RunB = layout.RunB,
                LeadA = layout.LeadA, LeadB = layout.LeadB, InTurn = layout.InTurn, OutTurn = layout.OutTurn,
                InRadius = layout.InRadius, OutRadius = layout.OutRadius, ApproachRatio = .86
            };
            return Build(a, b, radius, entryGrade, reference, eased, out path);
        }

    }
}
