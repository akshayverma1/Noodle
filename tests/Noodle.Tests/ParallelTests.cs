using System;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class ParallelTests
    {
        private static LanePose[] Points(NativeSegment c)
        {
            LanePose P(NativePoint p) => new LanePose(p.X, p.Y, p.Z, 1, 0);
            return new[] { P(c.A), P(c.B), P(c.C), P(c.D) };
        }

        private static NativeSegment Euler(double length, double k0, double k1)
        {
            double Heading(double s) => .37 + s * (k0 + .5 * s / length * (k1 - k0));
            double x = 2150, y = -937;
            var a = new LanePose(x, y, 293, Cos(Heading(0)), Sin(Heading(0)), k0);
            for (int i = 0; i < 1024; i++)
            {
                double t = Heading((i + .5) * length / 1024);
                x += length * Cos(t) / 1024;
                y += length * Sin(t) / 1024;
            }
            var b = new LanePose(x, y, 293 + .012 * length, Cos(Heading(length)), Sin(Heading(length)), k1);
            return new NativeSegment(a, b, length, .5, 2);
        }

        private static void CheckCorners(LanePose[] line, LanePose[] turn)
        {
            ParallelFit.Span[] Fit(LanePose[][] input, double distance)
            {
                if (ParallelFit.TryFit(input, distance, 4, out var spans) != ParallelFit.Problem.None ||
                    !ConnectPath.TrySurvey(Array.ConvertAll(spans, s => Points(s.Curve)), out _))
                    throw new Exception("Corner lost its shared node");
                for (int i = 1; i < spans.Length; ++i)
                {
                    var a = spans[i - 1].Curve.D;
                    var b = spans[i].Curve.A;
                    if (a.X != b.X || a.Y != b.Y || a.Z != b.Z) throw new Exception("Seam in parallel copy");
                }
                return spans;
            }

            var inside = Fit(new[] { line, turn }, 8);
            var node = inside[0].Curve.D;
            if (inside.Length != 2 || Abs(node.X - 72) > 1e-6 || Abs(node.Y - 8) > 1e-6 ||
                inside[0].To >= 1 || inside[1].From <= 0) throw new Exception("Did not trim to the inside corner");
            var outside = Fit(new[] { line, turn }, -8);
            if (outside.Length != 3 || outside[1].From != 1 || outside[1].Source != 0 ||
                outside[2].Source != 1) throw new Exception("Missing exterior arc or lost source direction");
            for (int i = 0; i <= 100; i++)
            {
                var p = outside[1].Curve.At(i / 100.0);
                if (Abs(Sqrt((p.X - 80) * (p.X - 80) + p.Y * p.Y) - 8) > .003 || p.X < 80 || p.Y > 0)
                    throw new Exception("Outside corner lost its offset");
            }

            foreach (int side in new[] { -1, 1 })
            foreach (int degrees in new[] { 5, 30, 60, 90, 115, 145 })
            {
                double angle = side * degrees * PI / 180;
                LanePose P(double x, double y, double z) => new LanePose(x + 1250, y - 950, 127 + z, 1, 0);
                LanePose Arm(double x) => P(Cos(angle) * x, Sin(angle) * x, -.025 * x);
                var a = new[] { P(-86,0,-3), P(-65,0,-2), P(-18,0,-.6), P(0,0,0) };
                var b = new[] { Arm(0), Arm(16), Arm(54), Arm(74) };
                foreach (int d in new[] { -12, 12 })
                {
                    var f = Fit(new[] { a, b }, d);
                    var r = Fit(new[] { new[] { b[3], b[2], b[1], b[0] }, new[] { a[3], a[2], a[1], a[0] } }, -d);
                    if (f.Length != r.Length) throw new Exception("Click order changed the copy");
                    for (int i = 0; i < f.Length; ++i)
                    for (int j = 0; j <= 16; ++j)
                    {
                        var p = f[i].Curve.At(j / 16.0);
                        var q = r[f.Length - i - 1].Curve.At(1 - j / 16.0);
                        if (!(Abs(p.X - q.X) + Abs(p.Y - q.Y) + Abs(p.Z - q.Z) < 1e-5))
                            throw new Exception("Reversed corner changed the profile");
                    }
                }
            }
            LanePose V(int x, int y) => new LanePose(x, y, 0, 1, 0);
            var curved = new[] { V(0,0), V(28,-6), V(55,0), V(80,0) };
            var bent = new[] { V(80,0), V(80,16), V(88,49), V(85,70) };
            Fit(new[] { curved, bent }, 12);
            Fit(new[] { curved, bent }, -12);
            var back = new[] { V(80,60), V(50,60), V(30,60), V(0,60) };
            Fit(new[] { line, turn, back }, 14);
            if (ParallelFit.TryFit(new[] { line, turn, back }, 34, 4, out _) != ParallelFit.Problem.Fold)
                throw new Exception("Two trims swallowed the middle span");
            if (ParallelFit.TryFit(new[] { line, back }, 10, 4, out _) == ParallelFit.Problem.None)
                throw new Exception("Bridged a disconnected road");
            Console.WriteLine("Parallel corners pass on both sides, both click orders, graded and curved approaches.");
        }

        private static void CheckNodeChoice()
        {
            // The two lane groups meet at one logical node, but their road
            // centres are offset. A translated long straight needs no split.
            LanePose[] Line(double x, double y, double z) => new[] { new LanePose(x,y,z,1,0), new LanePose(x+35,y,z+1,1,0),
                new LanePose(x+65,y,z+2,1,0), new LanePose(x+100,y,z+3,1,0) };
            var drop = new[] { Line(0, 0, 0), Line(100, 4, 3) };
            if (!ConnectPath.TrySurveyConnected(drop, out var path) ||
                Abs(path.SurveySection(0).End - 100) > .001 || Abs(path.SurveySection(1).End - 200) > .001 ||
                path.SurveySection(1).Start != path.SurveySection(0).End ||
                path.At(path.SurveySection(0).End).Y != 0 || path.SurveySection(1).First.Y != 4)
                throw new Exception("Parallel preview bridged the two staggered road centres");
            foreach (double d in new[] { -30d, 30d })
            {
                if (ParallelFit.TryFit(drop, d, new[] { 12d, 8d }, out var copy, null, new[] { false, true }) !=
                    ParallelFit.Problem.None || copy.Length != 2 || Abs(copy[0].Curve.At(.5).Y - d) > .001 ||
                    Abs(copy[1].Curve.At(.5).Y - d - 4) > .001 || Abs(copy[1].Curve.A.Y - copy[0].Curve.D.Y - 4) > .001)
                    throw new Exception("Parallel bent or split a staggered straight");
            }

            // Six short sections on one gently rising circle. Keep must line
            // up with the originals. Change may combine across unpinned joins.
            const double radius = 240, length = 12;
            LanePose Station(double s) => new LanePose(radius * Sin(s / radius), radius * (1 - Cos(s / radius)),
                s * .02, Cos(s / radius), Sin(s / radius), 1 / radius);
            var survey = new LanePose[6][];
            var widths = new double[survey.Length];
            for (int i = 0; i < survey.Length; ++i)
            {
                survey[i] = Points(new NativeSegment(Station(i * length), Station((i + 1) * length), length, 2, 2));
                widths[i] = 4;
            }
            foreach (double offset in new[] { -12, 8, 8.01, 12 })
            {
                if (ParallelFit.TryFit(survey, offset, widths, out var keep) != ParallelFit.Problem.None ||
                    keep.Length != survey.Length ||
                    ParallelFit.TryFit(survey, offset, widths, out var changed, i => i != 3) != ParallelFit.Problem.None ||
                    changed.Length != 2 || changed[0].Source != 0 || changed[0].LastSource != 2 ||
                    changed[1].Source != 3 || changed[1].LastSource != 5)
                    throw new Exception("Parallel lost a pinned node or retained unnecessary joins.");
                foreach (var section in changed)
                for (int j = 0; j <= 100; ++j)
                {
                    var q = section.Curve.At(j / 100d);
                    double r = Sqrt(q.X * q.X + (radius - q.Y) * (radius - q.Y));
                    double s = Atan2(q.X, radius - q.Y) * radius;
                    if (Abs(radius - r - offset) > (offset <= 8.01 && offset > 0 ? .001 : NativeFit.PositionTolerance) ||
                        Abs(q.Z - s * .02) > NativeFit.HeightTolerance)
                        throw new Exception("Parallel changed the gap or height when combining copied sections.");
                }
            }
            widths[3] = 6;
            if (ParallelFit.TryFit(survey, 16, widths, out var mixed, _ => true) != ParallelFit.Problem.None ||
                mixed.Length != 3 || mixed[1].Source != 3 || mixed[1].LastSource != 3)
                throw new Exception("Parallel lost the wider section.");
        }

        internal static void Run()
        {
            CheckNodeChoice();
            double worst = 0, vertical = 0;
            int tested = 0, pieces = 0, samples = 0;
            foreach (int length in new[] { 28, 56, 80, 96, 128 })
            foreach (int radius in new[] { 45, 60, 90, 125, 200, 500 })
            foreach (double start in new[] { -1.0, -.5, 0, .5, 1.0 })
            foreach (int d in new[] { -24, -12, 8, 12, 24 })
            {
                if (length > radius * 1.5) continue;
                var curve = Euler(length, start / radius, 1.0 / radius);
                var status = ParallelFit.TryFit(new[] { Points(curve) }, d, 4, out var spans);
                if (status != ParallelFit.Problem.None) throw new Exception($"Offset {length} {radius} {d} {start}, {status}");
                ++tested;
                double next = 0;
                foreach (var s in spans)
                {
                    if (s.From != next || s.To <= next || s.Source != 0) throw new Exception("Offset coverage");
                    next = s.To;
                    ++pieces;
                    for (int i = 0; i <= 200; i++)
                    {
                        ++samples;
                        var p = curve.At(s.From + i * .005 * (s.To - s.From));
                        // Independent bisection at the original normal.
                        double first = 0, last = 1;
                        for (int j = 0; j < 36; ++j)
                        {
                            double t = (first + last) / 2;
                            var m = s.Curve.At(t);
                            if ((m.X - p.X) * p.Tx + (m.Y - p.Y) * p.Ty < 0) first = t;
                            else last = t;
                        }
                        var q = s.Curve.At((first + last) / 2);
                        double error = Abs(p.Tx * (q.Y - p.Y) - p.Ty * (q.X - p.X) - d);
                        worst = Max(worst, error);
                        vertical = Max(vertical, Abs(q.Z - p.Z));
                        if (!(worst < .0122 && vertical < .0152)) throw new Exception("Offset tolerance");
                    }
                }
                if (next != 1) throw new Exception("Did not reach last offset station");
            }

            var fold = Euler(10, .05, .05);
            if (ParallelFit.TryFit(new[] { Points(fold) }, 18, 4, out _) != ParallelFit.Problem.Fold ||
                ParallelFit.TryFit(new[] { Points(fold) }, 22, 1, out _) != ParallelFit.Problem.Fold ||
                ParallelFit.TryFit(new[] { Points(fold) }, -22, 4, out _) != ParallelFit.Problem.None)
                throw new Exception("Inside edge fold or outside offset");
            LanePose Point(int x, int y) => new LanePose(x, y, 0, 1, 0);
            var line = new[] { Point(0,0), Point(30,0), Point(55,0), Point(80,0) };
            var nextLine = new[] { Point(80,0), Point(100,0), Point(120,0), Point(140,0) };
            var corner = new[] { Point(80,0), Point(80,20), Point(80,40), Point(80,60) };
            if (ParallelFit.TryFit(new[] { line, nextLine }, 12, 4, out var pair) != ParallelFit.Problem.None ||
                pair.Length != 2 || pair[0].Curve.A.Y != 12 || pair[1].Source != 1 || pair[1].Curve.D.X != 140)
                throw new Exception("Offset changed the sign or lost a straight");
            CheckCorners(line, corner);
            // A 16 m offset leaves a 6 m inner radius on the narrow road.
            // Applying the 16 m approach's width to that bend would reject it.
            var bend = Euler(14, 1d / 22, 1d / 22);
            var mouth = bend.At(0);
            LanePose Before(double back) => new LanePose(mouth.X - back * mouth.Tx,
                mouth.Y - back * mouth.Ty, mouth.Z, mouth.Tx, mouth.Ty);
            var wideThenNarrow = new[] { new[] { Before(72), Before(48), Before(24), mouth }, Points(bend) };
            var narrowResult = ParallelFit.TryFit(wideThenNarrow, 16, new[] { 8d, 4 }, out var narrow);
            if (narrowResult != ParallelFit.Problem.None || narrow[0].Source != 0 || narrow[1].Source != 1 ||
                ParallelFit.TryFit(wideThenNarrow, 16, new[] { 4d, 8 }, out _) != ParallelFit.Problem.Fold ||
                ParallelFit.TryFit(wideThenNarrow, 20, new[] { 8d, 4 }, out _) != ParallelFit.Problem.Fold ||
                ParallelFit.TryFit(wideThenNarrow, 16, new[] { 8d }, out _) != ParallelFit.Problem.Fit)
                throw new Exception($"Parallel must check folds against each section's actual width ({narrowResult})");
            if (ParallelFit.TryFit(new[] { line, corner }, -14, new[] { 7d, 4 }, out var rounded) != ParallelFit.Problem.None ||
                rounded.Length != 3 || rounded[1].Source != 0 || rounded[1].From != 1 || rounded[1].To != 1)
                throw new Exception("Mixed-width round corner lost the preceding section");
            Console.WriteLine($"Parallel offsets {tested} curves, {pieces} pieces, {samples} normals. Worst gap {worst:F5} m, height {vertical:F5} m.");
        }
    }
}
