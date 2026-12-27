using System;
using System.Linq;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class ConnectTurnTests
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Connect corner: " + message);
        }

        public static void Run()
        {
            OutwardTurns();
            int cases = 0;
            double worst = 0;
            foreach (int degrees in new[] { 55, 70, 85, 89, 90, 91, 95, 105, 110 })
            foreach (int side in new[] { 1, -1 })
            foreach (bool longerAtA in new[] { true, false })
            foreach (bool eased in new[] { false, true })
            foreach (double transition in new[] { .1, .26, .45 })
            {
                // Turn through the angle wrap and vary tangent magnitudes.
                double u = side * 2.85, v = u + side * degrees * PI / 180;
                double ux = Cos(u), uy = Sin(u), vx = Cos(v), vy = Sin(v);
                var a = new LanePose(2811, -1274, 2, 2 * ux, 2 * uy);
                int first = longerAtA ? 220 : 80, last = longerAtA ? 80 : 220;
                var b = new LanePose(a.X + first * ux + last * vx, a.Y + first * uy + last * vy,
                    5, vx * .7, vy * .7);
                string label = $"{degrees * side}° {first}/{last} eased={eased}, transition={transition}";
                Check(ConnectSolver.TrySolve(a, b, out var path, entryGrade: 1, eased: eased, transition: transition)
                    && !path.IsLoop && path.Crossing == null && path.Pieces.Count == 4, label);
                var straight = path.Pieces[longerAtA ? 0 : 3];
                Check(straight.Start == 0 && straight.End == 0 && Abs(straight.Length - 140) < 1e-7, label + " run");
                var turn = path.Pieces.Skip(longerAtA ? 1 : 0).Take(3).ToArray();
                Check(Abs(turn[0].Length / turn.Sum(s => s.Length) - transition) < 1e-10 &&
                    turn[1].Start == turn[1].End && turn[0].Length == turn[2].Length, label + " transition share");
                for (int i = 1; i < path.Pieces.Count; ++i)
                {
                    var left = path.Pieces[i - 1];
                    var right = path.Pieces[i];
                    Check(left.End == right.Start && (!eased || left.RateAt(1) == right.RateAt(0)), label + " continuity");
                }
                Check(path.At(0).DistanceTo(a) < 1e-9 && path.At(path.Length).DistanceTo(b) < 1e-9 &&
                    path.At(0).Z == 2 && Abs(path.At(path.Length).Z - 5) < 1e-9 &&
                    path.GradeAt(0) == 1, label + " endpoint or grade");
                foreach (var p in path.Points)
                    Check(p.Curvature * side >= -1e-10 && side * (ux * p.Ty - uy * p.Tx) >= -1e-10 &&
                        side * (p.Tx * vy - p.Ty * vx) >= -1e-10, label + " reverse turn");

                Check(NativeFit.TryFit(path, out var fit, 3), label + " native fit");
                foreach (var segment in fit.Segments)
                foreach (var p in new[] { segment.A, segment.B, segment.C, segment.D })
                {
                    double fromA = side * (ux * (p.Y - a.Y) - uy * (p.X - a.X));
                    double fromB = side * ((b.X - p.X) * vy - (b.Y - p.Y) * vx);
                    worst = Max(worst, -Min(fromA, fromB));
                    Check(Min(fromA, fromB) >= -.002, label + " control beyond tangent " + worst);
                }
                cases++;
            }

            var start = new LanePose(0, 0, 0, 1, 0);
            int hairpins = 0;
            foreach (int side in new[] { -1, 1 })
            foreach (double run in new[] { -142d, -1.5, 0, 1.5, 142 })
            foreach (double skew in new[] { -.10, 0, .10 })
            foreach (bool eased in new[] { true, false })
            {
                var b = new LanePose(run, 98 * side, 2, -Cos(skew), Sin(skew));
                string id = $"U-turn {side}, run {run}, skew {skew}, eased {eased}";
                Check(ConnectSolver.TrySolve(start, b, out var path, eased: eased) &&
                    !path.IsLoop && path.Crossing == null && path.Pieces.Count >= 3 &&
                    path.Points.All(p => side * p.Curvature >= -1e-8) &&
                    path.At(0).Tx > .999999 && path.At(path.Length).DistanceTo(b) < 1e-6 &&
                    Abs(path.At(path.Length).Ty - b.Ty) < 1e-8, id);
                Check(NativeFit.TryFit(path, out _, 3), id + " native fit");
                Check(ConnectSolver.TrySolve(start, b, out var edit, bend: side * 3, eased: eased) &&
                    NativeFit.TryFit(edit, out _, 3), id + " bend");
                Check(ConnectSolver.TrySolve(start, b, out var direct, true) &&
                    Abs(direct.Length - start.DistanceTo(b)) < 1e-6 && NativeFit.TryFit(direct, out _, 3), id + " straight");
                hairpins++;
            }
            Check(!ConnectSolver.Opposing(start, new LanePose(90, 0, 0, -1, 0)), "Head-on ends are not a hairpin");
            Console.WriteLine($"{hairpins} opposing connections, both sides, straight, curve and bend passed.");
            var end = new LanePose(220, 60, 0, 0, 1);
            Check(ConnectSolver.TrySolve(start, end, out var original) &&
                Abs(original.EndStation(0) - 160) < 1e-8 && original.At(160).Y < .001, "90 degree regression");
            int edits = 0;
            foreach (int length in new[] { 60, 80, 120, 160, 220, 300, 400 })
            foreach (bool eased in new[] { false, true })
            foreach (double offset in new[] { -.01, .1, 1, 2, 4, -4 })
            {
                var exit = new LanePose(length, 60, 0, 0, 1);
                Check(ConnectSolver.TrySolve(start, exit, out var plan, eased: eased), "original corner");
                Check(ConnectSolver.TrySolve(start, exit, out var bent, bend: offset, eased: eased), "edited corner");
                var m = plan.BendPoint;
                var grip = bent.BendPoint;
                Check(Abs(grip.X - m.X + m.Ty * offset) < 1e-7 &&
                    Abs(grip.Y - m.Y - m.Tx * offset) < 1e-7 && bent.Eased == eased, "bend grip ignored");
                Check(bent.At(0).DistanceTo(start) < 1e-8 && bent.At(bent.Length).DistanceTo(exit) < 1e-8 &&
                    Abs(bent.At(0).Ty) < 1e-8 && Abs(bent.At(bent.Length).Tx) < 1e-8 &&
                    Abs(bent.At(0).Curvature) < 1e-8 && Abs(bent.At(bent.Length).Curvature) < 1e-8, "contact moved");
                for (int i = 0; i <= 200; i++)
                    Check(plan.At(i * plan.Length / 200).DistanceTo(bent.At(i * bent.Length / 200)) < 1.5 * Abs(offset),
                        "small grip movement caused a large change");
                var raised = bent.WithVertical(VerticalCurve.Between(0, 1, bent.Length));
                Check(raised.BendPoint.DistanceTo(grip) < 1e-8 && NativeFit.TryFit(raised, out _, 3),
                    $"native grip fit, L={length} eased={eased} offset={offset}");
                ++edits;
            }
            Check(ConnectSolver.TrySolve(start, new LanePose(210, 50, 0, 1, 0), out var shift) &&
                shift.Points.Any(p => p.Curvature < 0) && shift.Points.Any(p => p.Curvature > 0),
                "parallel picks still need an S curve");
            Check(ConnectSolver.TrySolve(start, new LanePose(210, -25, 0, .1, 1), out var outside) &&
                outside.Points.Any(p => p.Curvature < 0) && outside.Points.Any(p => p.Curvature > 0),
                "a corner behind the destination needs a free curve");
            Check(ConnectSolver.TrySolve(new LanePose(0, 0, 0, 1, 0, .001, .00001),
                new LanePose(220, 90, 0, 0, 1, .002, -.00001), out var curved, eased: true) &&
                curved.Pieces[0].Start == .001 && curved.Pieces[0].StartRate == .00001 &&
                curved.Pieces[^1].End == .002 && curved.Pieces[^1].EndRate == -.00001,
                "curved contacts preserve end curvature and rates");
            ShortRuns();
            Console.WriteLine($"{cases} forward corners including mirrored and reversed approaches, {edits} grip edits. " +
                $"Worst native excursion outside tangent lines {worst:F6} m.");
        }

        private static void OutwardTurns()
        {
            // Summing signed heading changes distinguishes a continuous 270°
            // turn from a 90° turn the other way with the same final tangent.
            double Sweep(ConnectPath path)
            {
                double angle = 0;
                for (int i = 1; i < path.Points.Count; ++i)
                {
                    var a = path.Points[i - 1];
                    var b = path.Points[i];
                    angle += Atan2(a.Tx * b.Ty - a.Ty * b.Tx, a.Tx * b.Tx + a.Ty * b.Ty);
                }
                return angle;
            }
            LanePose Reverse(LanePose p) => new LanePose(p.X, p.Y, p.Z, -p.Tx, -p.Ty);
            bool Matches(LanePose p, LanePose q) => p.DistanceTo(q) < 1e-6 && Abs(p.Z - q.Z) < 1e-6 &&
                Abs(p.Tx - q.Tx) < 1e-7 && Abs(p.Ty - q.Ty) < 1e-7;

            foreach (var (width, height, degrees) in new[] { (50, 40, 0), (50, 50, 6), (50, 40, 12) })
            foreach (double transition in new[] { .1, .26, .45 })
            foreach (bool eased in new[] { false, true })
            foreach (int side in new[] { 1, -1 })
            foreach (bool reverse in new[] { false, true })
            {
                double join = degrees * PI / 180;
                var a = new LanePose(0, 0, 10, side * Sin(join), -Cos(join));
                var b = new LanePose(width * side, height, 0, -side * Cos(join), Sin(join));
                if (reverse) (a, b) = (Reverse(b), Reverse(a));
                int sign = reverse ? -side : side;
                string id = $"outward {width}/{height}, join {degrees}°, side {side}, reversed {reverse}, " +
                    $"eased {eased}, transition {transition}";
                Check(ConnectSolver.TrySolve(a, b, out var path, eased: eased, transition: transition) &&
                    !path.IsLoop && path.Crossing == null && path.Eased == eased, id);
                Check(Matches(path.At(0), a) && Matches(path.At(path.Length), b), id + " contacts");
                double sweep = sign * (1.5 * PI - 2 * join);
                Check(Abs(Sweep(path) - sweep) < 1e-7 &&
                    path.Points.All(p => sign * p.Curvature >= -1e-9), id + " sweep");

                // An unequal pair of legs may also have a straight approach.
                var turn = path.Pieces.Where(p => Abs(p.Start) + Abs(p.End) > 1e-10).ToArray();
                Check(turn.Length == 3 && turn[0].Start == 0 && turn[2].End == 0 &&
                    turn[0].End == turn[1].Start && turn[1].Start == turn[1].End &&
                    turn[1].End == turn[2].Start && sign * turn[1].Start > 0, id + " spiral, arc, spiral");
                if (eased) Check(turn.All(p => p.RateAt(0) == 0 && p.RateAt(1) == 0), id + " G3 joins");
                if (transition == .26)
                    Check(ConnectSolver.TrySolve(a, b, out var bent, eased: eased, bend: sign * 3) &&
                        Matches(bent.At(0), a) && Matches(bent.At(bent.Length), b) &&
                        Abs(bent.BendPoint.DistanceTo(path.BendPoint) - 3) < 1e-7 &&
                        Abs(Sweep(bent) - sweep) < 1e-7 && NativeFit.TryFit(bent, out _, 3), id + " bend");
                Check(NativeFit.TryFit(path, out var fit, 3), id + " native fit");
                Check(Matches(fit.Segments[0].At(0), a) && Matches(fit.Segments[^1].At(1), b), id + " native contacts");
                var cubics = fit.Segments.Select(s => new CrossingCurve(s.A, s.B, s.C, s.D)).ToArray();
                for (int i = 0; i < cubics.Length; ++i)
                {
                    if (i > 0) Check(Matches(fit.Segments[i - 1].At(1), fit.Segments[i].At(0)), id + " seam");
                    for (int j = i + 1; j < cubics.Length; ++j)
                        Check(double.IsPositiveInfinity(cubics[i].Separation(cubics[j], sharedEnd: j == i + 1)),
                            id + $" self-crossing between native sections {i} and {j}");
                }
            }

            var start = new LanePose(0, 0, 0, 1, 0);
            foreach (int x in new[] { -90, 90 })
                Check(!ConnectSolver.TrySolve(start, new LanePose(x, 0, 0, -1, 0), out _),
                    $"collinear opposing tangents at {x} m");
            Check(ConnectSolver.TrySolve(start, new LanePose(90, 0, 0, 1, 0), out var straight) &&
                Abs(straight.Length - 90) < 1e-7, "collinear forward curve");
            Check(ConnectSolver.TrySolve(start, new LanePose(50, 40, 0, 0, 1), out var corner) &&
                Abs(Sweep(corner) - PI / 2) < 1e-7, "forward quarter turn");
            Check(ConnectSolver.TrySolve(start, new LanePose(0, 80, 0, -1, 0), out var hairpin) &&
                Abs(Sweep(hairpin) - PI) < 1e-7, "parallel half turn");
        }

        private static void ShortRuns()
        {
            // Almost equal legs, a tangent sharing a cubic with a spiral,
            // and grade knots close to the end of a tight transition.
            int count = 0;
            foreach (var (degrees, before, after, eased, transition, rise) in new[]
            {
                (106.2420, 51.627, 53.639, false, .2810, 2.28),
                (88.8340, 161.428, 152.374, false, .2937, 1.38),
                (76.1456, 201.324, 203.139, true, .2073, -.81),
                (104.4463, 43.282, 161.566, false, .4058, .89),
                (103.1350, 42.256, 116.630, true, .1370, .49),
                (105.5775, 69.409, 52.283, false, .3911, .10),
                (106.7005, 41.677, 43.486, true, .1562, .20)
            })
            foreach (int side in new[] { -1, 1 })
            foreach (bool swap in new[] { false, true })
            {
                double angle = degrees * PI / 180 * side, x = Cos(angle), y = Sin(angle);
                double first = swap ? after : before, last = swap ? before : after;
                var a = new LanePose(0, 0, 0, 1, 0);
                var b = new LanePose(first + x * last, y * last, rise, x, y);
                string label = $"short tangent {degrees:F4}° {first}/{last}";
                Check(ConnectSolver.TrySolve(a, b, out var plan, eased: eased, transition: transition), label);
                Check(NativeFit.TryFit(plan, out _, 3), label + " basic crest");
                double grade = 100 * rise / (.875 * plan.Length);
                var path = plan.WithVertical(VerticalCurve.Crest(0, rise, plan.Length, grade, null, out _));
                Check(NativeFit.TryFit(path, out var fit, 10) || NativeFit.TryFit(path, out fit, 3), label + " native");
                foreach (var c in fit.Segments)
                foreach (var p in new[] { c.A, c.B, c.C, c.D })
                {
                    Check(p.Y * side >= -1e-6, label + " crossed the starting tangent");
                    Check(side * ((b.X - p.X) * y - (b.Y - p.Y) * x) >= -1e-6, label + " crossed the ending tangent");
                }
                ++count;
            }
            Console.WriteLine($"{count} short tangent and tight transition fits passed.");
        }
    }
}
