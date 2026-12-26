using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Directed spiral and arc loops. Passing a radius never grants permission to move an end.</summary>
    public static partial class LoopSolver
    {
        public const double SpiralRatio = .39;

        internal struct Layout
        {
            public double LeadA, LeadB, Sweep, Factor, RunA, RunB, Ratio;
            public double InTurn, OutTurn, InRadius, OutRadius;
            public double Clearance, CrossingAngle, ApproachRatio, DeckLimit, ExtensionA, ExtensionB;
            public (double radius, double extension)? AutoA, AutoB;
            public double FlatStart, FlatEnd, ContactGradeA, ContactGradeB;
            public double? Rise;
            public bool Over, Moved, ReturnBend;
        }

        internal static double Lead(double k, double rate, double distance) =>
            Abs(k) <= 1e-9 && Abs(rate) < 1e-10 ? 0 :
                Min(18, Min(Max(4, .09 * distance), .26 / Max(1e-9, Abs(k))));
        internal static double Wrap(double a) => Atan2(Sin(a), Cos(a));

        // Unwind curved contacts before intersecting their tangent rays. At a
        // branch, reserve any straight needed to clear the through road first.
        private static (double leadA, double leadB, double u, double v, double x, double y)
            Tangents(LanePose a, LanePose b, double distance, bool eased, double tangentStart = 0, double tangentEnd = 0)
        {
            double start = Atan2(a.Ty, a.Tx), end = Atan2(b.Ty, b.Tx);
            double ra = eased ? a.CurvatureRate : 0, rb = eased ? b.CurvatureRate : 0;
            double leadA = Lead(a.Curvature, ra, distance), leadB = Lead(b.Curvature, rb, distance);
            if (leadA == 0) leadA = tangentStart;
            if (leadB == 0) leadB = tangentEnd;
            double u = start + ConnectSolver.TurnAt(1, a.Curvature, 0, leadA, eased, ra, 0);
            double v = end - ConnectSolver.TurnAt(1, 0, b.Curvature, leadB, eased, 0, rb);
            double x = b.X - a.X, y = b.Y - a.Y;
            ConnectSolver.Integrate(start + PI, a.Curvature, 0, leadA, 0, 1, ref x, ref y, eased, ra, 0);
            ConnectSolver.Integrate(v + PI, 0, b.Curvature, leadB, 0, 1, ref x, ref y, eased, 0, rb);
            return (leadA, leadB, u, v, x, y);
        }

        // Unit-radius displacement along the bisector. Each transition is
        // scaled by radius so the tangent projection remains linear in R.
        internal static double Span(double angle, double ratio, bool eased)
        {
            double turn = Abs(angle), spiral = Min(turn, ratio);
            double x = 0, y = 0;
            ConnectSolver.Integrate(-turn / 2, 0, 1, spiral, 0, 1, ref x, ref y, eased);
            return 2 * (x + Sin((turn - spiral) / 2));
        }

        // Curve takes the short turn at the intersection, Loop the long one.
        // A symmetric spiral-arc-spiral uses the same tangent length at both
        // ends. Leave the surplus straight instead of bending away to fill it.
        internal static bool TryCorner(LanePose a, LanePose b, double distance, double grade, bool eased,
            double transition, out ConnectPath path)
        {
            path = null;
            var (leadA, leadB, u, v, x, y) = Tangents(a, b, distance, eased);
            double turn = Wrap(v - u), det = Sin(turn);
            if (ConnectSolver.Opposing(a, b))
            {
                // The tangent intersection is undefined for a half-turn.
                // The symmetric bend displaces along the bisector. Project
                // onto the difference of the tangents to isolate the surplus
                // straight on the longer arm, also for slightly skew roads.
                double ux = Cos(u), uy = Sin(u), vx = Cos(v), vy = Sin(v);
                if (Abs(turn) < .5 * PI) return false;
                if ((ux * y - uy * x) * turn < 0) turn -= Sign(turn) * 2 * PI;
                double surplus = (x * (ux - vx) + y * (uy - vy)) / (1 - Cos(turn));
                double runA = Max(0, surplus), runB = Max(0, -surplus);
                double mx = x - runA * ux - runB * vx, my = y - runA * uy - runB * vy;
                double blendRatio = Abs(turn) * transition / (1 - transition);
                double r = (mx * Cos(u + turn / 2) + my * Sin(u + turn / 2)) / Span(turn, blendRatio, eased);
                if (!(r * (Abs(turn) + blendRatio) >= NativeFit.MinimumSpan)) return false;
                var hairpin = new Layout
                {
                    LeadA = leadA, LeadB = leadB, RunA = runA, RunB = runB,
                    Sweep = turn, Ratio = blendRatio, ReturnBend = true
                };
                return Build(a, b, r, grade, hairpin, eased, out path, isLoop: false);
            }
            if (!(Abs(det) > 1e-7 && x * Cos(u) + y * Sin(u) > 0 && x * Cos(v) + y * Sin(v) > 0))
                return false;
            double approach = (x * Sin(v) - y * Cos(v)) / det;
            double departure = (y * Cos(u) - x * Sin(u)) / det;
            double room = Min(approach, departure);
            if (!(room > 0)) return false;

            // If the surplus is shorter than one native segment, absorb it
            // in the turn, but only if both interior curvatures turn the
            // right way. This avoids a tiny straight at a nearly equal pair.
            if (leadA == 0 && leadB == 0 && Abs(approach - departure) < NativeFit.MinimumSpan &&
                ConnectSolver.TryBlend(a, b, out var blend, eased, transition, grade, corner: true) &&
                blend.Pieces[1].Start * turn >= 0 && blend.Pieces[1].End * turn >= 0)
            {
                path = blend;
                return true;
            }

            // Each transition occupies the requested fraction of the bend,
            // excluding the straight runs. Total bend length is R (|turn| + ratio).
            double ratio = Abs(turn) * transition / (1 - transition);
            double radius = 2 * room * Cos(turn / 2) / Span(turn, ratio, eased);
            if (!(radius * (Abs(turn) + ratio) >= NativeFit.MinimumSpan)) return false;
            var corner = new Layout
            {
                LeadA = leadA, LeadB = leadB, RunA = approach - room, RunB = departure - room,
                Sweep = turn, Ratio = ratio
            };
            return Build(a, b, radius, grade, corner, eased, out path, isLoop: false);
        }

        internal static bool Build(LanePose a, LanePose b, double radius, double entryGrade,
            Layout layout, bool eased, out ConnectPath path, Alignment alignment = null, bool screenFirst = false,
            double fitGradeLimit = double.PositiveInfinity, bool isLoop = true)
        {
            path = null;
            double runA = layout.RunA + radius * layout.Factor;
            double runB = layout.RunB + radius * layout.Factor;
            if (Min(runA, runB) < -1e-6) return false;

            double x = a.X, y = a.Y, theta = Atan2(a.Ty, a.Tx);
            var plan = new List<LanePose> { new LanePose(x, y, 0, Cos(theta), Sin(theta)) };
            var pieces = new List<Clothoid>();
            bool Section(double length, double k0, double k1, double m = 0, double n = 0)
            {
                if (length < 1e-9) return true;
                double steps = Max(k0 == k1 ? 1 : 5,
                    Max(Ceiling(length / .85), Ceiling(length * Max(Abs(k0), Abs(k1)) / .023)));
                // Very short spirals need enough samples for cuts on either
                // side of their midpoint. Align them with dyadic subdivisions.
                if (screenFirst)
                    steps = Max(1, Ceiling(length * Max(Abs(k0), Abs(k1)) / .16));
                else if (layout.CrossingAngle > 0 && k0 != k1 && length < 12)
                    steps = Max(32, Ceiling(steps / 8) * 8);
                if (!(steps <= ConnectSolver.MaxSamples - plan.Count)) return false;
                int count = (int)steps;
                int first = plan.Count - 1;
                double origin = theta;
                for (int j = 1; j <= count; j++)
                {
                    double t = (double)j / count;
                    ConnectSolver.Integrate(origin, k0, k1, length, (double)(j - 1) / count, t, ref x, ref y, eased, m, n);
                    theta = origin + ConnectSolver.TurnAt(t, k0, k1, length, eased, m, n);
                    plan.Add(new LanePose(x, y, 0, Cos(theta), Sin(theta)));
                }
                if (!screenFirst) pieces.Add(new Clothoid(k0, k1, length, first, first + count, eased, m, n));
                return true;
            }

            bool Turn(double angle, double r, double factor)
            {
                if (Abs(angle) < 1e-10) return true;
                double k = Sign(angle) / r, w = Min(Abs(angle), factor);
                return Section(w * r, 0, k) && Section((Abs(angle) - w) * r, k, k) && Section(w * r, k, 0);
            }

            double blend = layout.ApproachRatio;
            if (!Section(layout.LeadA, a.Curvature, 0, a.CurvatureRate) ||
                !Section(layout.ExtensionA, 0, 0) || !Turn(layout.InTurn, layout.InRadius, blend)) return false;
            int entering = plan.Count - 1;
            if (!Section(runA, 0, 0)) return false;
            int circle = plan.Count - 1;
            if (!Turn(layout.Sweep, radius, layout.Ratio)) return false;
            int leaving = plan.Count - 1;
            if (!Section(runB, 0, 0)) return false;
            int finish = plan.Count - 1;
            if (!Turn(layout.OutTurn, layout.OutRadius, blend) || !Section(layout.ExtensionB, 0, 0) ||
                !Section(layout.LeadB, 0, b.Curvature, 0, b.CurvatureRate)) return false;

            // Only the additional close-end candidates get a coarse
            // intersection check. Reject obvious extra crossings cheaply.
            // Every survivor still runs through the full sampler, contact
            // checks, deck calculation and native fitting.
            if (screenFirst)
            {
                for (int i = 1; i < plan.Count; ++i)
                for (int j = 1; j < i - 1; ++j)
                {
                    if (j > entering && j <= circle && i > leaving && i <= finish) continue;
                    var u = plan[i - 1];
                    var v = plan[i];
                    var c = plan[j - 1];
                    var d = plan[j];
                    if (Max(u.X, v.X) < Min(c.X, d.X) || Min(u.X, v.X) > Max(c.X, d.X) ||
                        Max(u.Y, v.Y) < Min(c.Y, d.Y) || Min(u.Y, v.Y) > Max(c.Y, d.Y)) continue;
                    if (Side(u, v, c) * Side(u, v, d) < 0 && Side(c, d, u) * Side(c, d, v) < 0) return false;
                }
                return Build(a, b, radius, entryGrade, layout, eased, out path, alignment, fitGradeLimit: fitGradeLimit);
            }

            int last = plan.Count - 1;
            if (!(plan[last].DistanceTo(b) < 2e-6)) return false;
            plan[last] = new LanePose(b.X, b.Y, 0, Cos(theta), Sin(theta));
            LoopCrossing crossing = null;
            if (layout.CrossingAngle > 0)
            {
                if (Crosses(plan, entering, circle, leaving, finish)) return false;
                double d = 0, first = 0, second = 0;
                for (int i = 0; i < last; ++i)
                {
                    if (i == entering) first = d + layout.RunA;
                    if (i == leaving) second = d + radius * layout.Factor;
                    d += plan[i].DistanceTo(plan[i + 1]);
                }
                double deck = Min(radius * layout.Factor, layout.DeckLimit);
                if (!(first > deck + 1e-6 && second > first + 2 * deck + 1e-6 &&
                    d > second + deck + 1e-6)) return false;
                crossing = new LoopCrossing(a.Z, b.Z, d, first, second, layout.Over,
                    layout.Sweep > 0, layout.CrossingAngle, layout.Clearance, entryGrade, layout.Rise,
                    deck, radius, alignment, layout.FlatStart, layout.FlatEnd, layout.ContactGradeA, layout.ContactGradeB);
            }
            else if (!isLoop && !layout.ReturnBend)
            {
                // A forward heading throughout the corner also excludes a self-crossing.
                foreach (var p in plan)
                    if (p.Tx * (b.X - a.X) + p.Ty * (b.Y - a.Y) <= 0) return false;
            }
            else if (Crosses(plan)) return false;
            var curve = new ConnectPath(plan, pieces, a.Z, b.Z, entryGrade, isLoop: isLoop,
                crossing: crossing, fitGradeLimit: fitGradeLimit, corner: !isLoop);
            if (!LanePose.Finite(curve.ExitGrade) || !LanePose.Finite(curve.At(curve.Length / 2).Z)) return false;
            path = curve;
            return true;
        }

        private static double Side(LanePose a, LanePose b, LanePose c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        // Clip candidate pairs to small grid cells, then reject non-adjacent
        // segment intersections, endpoint contacts and collinear overlaps.
        internal static bool Crosses(List<LanePose> plan, int entering = 0, int circle = 0,
            int leaving = 0, int finish = 0)
        {
            bool found = false;
            var cells = new Dictionary<(int, int), List<int>>();
            for (int i = 1; i < plan.Count; i++)
            {
                var a = plan[i - 1];
                var b = plan[i];
                double x0 = Min(a.X, b.X), x1 = Max(a.X, b.X), y0 = Min(a.Y, b.Y), y1 = Max(a.Y, b.Y);
                int left = (int)Floor((x0 - plan[0].X) / 4), right = (int)Floor((x1 - plan[0].X) / 4);
                int top = (int)Floor((y0 - plan[0].Y) / 4), bottom = (int)Floor((y1 - plan[0].Y) / 4);
                for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                {
                    if (!cells.TryGetValue((x, y), out var previous))
                        cells.Add((x, y), previous = new List<int>());
                    foreach (int j in previous)
                    {
                        if (i - j < 2) continue;
                        var c = plan[j - 1];
                        var d = plan[j];
                        if (x0 > Max(c.X, d.X) || x1 < Min(c.X, d.X)
                            || y0 > Max(c.Y, d.Y) || y1 < Min(c.Y, d.Y)) continue;
                        if (Side(a, b, c) * Side(a, b, d) > 0 || Side(c, d, a) * Side(c, d, b) > 0) continue;
                        // Only the two straight runs may cross, exactly once
                        // geometrically even when it falls on a sample.
                        if (j <= entering || j > circle || i <= leaving || i > finish) return true;
                        found = true;
                    }
                    previous.Add(i);
                }
            }
            return finish > 0 && !found;
        }
    }
}
