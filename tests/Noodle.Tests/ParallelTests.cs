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

        internal static void Run()
        {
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
                pair.Length != 2 || pair[0].Curve.A.Y != 12 || pair[1].Source != 1 || pair[1].Curve.D.X != 140 ||
                ParallelFit.TryFit(new[] { line, corner }, 8, 4, out _) != ParallelFit.Problem.Corner)
                throw new Exception("Offset joined a sharp corner, changed the sign or lost a straight");
            Console.WriteLine($"Parallel offsets {tested} curves, {pieces} pieces, {samples} normals. Worst gap {worst:F5} m, height {vertical:F5} m.");
        }
    }
}
