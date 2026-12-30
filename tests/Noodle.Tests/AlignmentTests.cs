using System;
using System.Linq;
using static System.Math;
using Noodle.Core;

namespace Noodle.Tests
{
    internal static class AlignmentTests
    {
        private static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception("Alignment: " + reason);
        }

        private static LanePose[][] Arc(double radius, int count)
        {
            const double step = .365;
            double handle = 4 * radius * Tan(step / 4) / 3;
            LanePose At(double angle, double distance = 0) => new LanePose(
                radius * Sin(angle) + distance * Cos(angle),
                radius * (1 - Cos(angle)) + distance * Sin(angle),
                90 + .01 * (angle * radius + distance), Cos(angle), Sin(angle));
            return Enumerable.Range(0, count).Select(i => new[] {
                At(i * step), At(i * step, handle), At((i + 1) * step, -handle), At((i + 1) * step)
            }).ToArray();
        }

        private static void Follow()
        {
            const double radius = 190;
            var road = Arc(radius, 5);
            var end = road.Last().Last();
            foreach (bool reverse in new[] { false, true })
            foreach (int side in new[] { -1, 1 })
            {
                var guide = reverse ? road.Reverse().Select(c => c.Reverse().ToArray()).ToArray() : road;
                var b = reverse ? new LanePose(0, 0, 90, -1, 0) : end;
                double offset = side * (10 + 4 + .5);
                Check(ParallelFork.TryFollow(guide, 5 * side, offset, 99, 4, out var fork),
                    $"curved road reverse={reverse} side={side}");
                var last = fork.Path.At(fork.Path.Length);
                Check(last.DistanceTo(ForkSolver.Offset(b, offset)) < .001 && Abs(last.Z - b.Z) < .001 &&
                    last.Tx * b.Tx + last.Ty * b.Ty > .9999999, "lost B or its direction");
                Check(fork.Segments.Count <= 12, "excess nodes on a gentle bend");
                double gapError = 0;
                for (double s = fork.TaperLength; s < fork.Path.Length; s += .35)
                {
                    var q = fork.Path.At(s);
                    double radial = Sqrt(q.X * q.X + (radius - q.Y) * (radius - q.Y));
                    gapError = Max(gapError, Abs(radial - (radius + (reverse ? offset : -offset))));
                }
                Check(gapError < .05, "parallel gap drifted by " + gapError);
                Check(ParallelFork.TryFollow(guide, 5 * side, offset, 99, 4, out var slope,
                    grade: 4), "independent slope");
                var peak = slope.Segments.Max(c => GradeExtrema.Measure(c.A, c.B, c.C, c.D).Magnitude);
                Check(Abs(peak - 4) < .06, "wrong grade on a bend: " + peak);
                Check(Abs(slope.Path.At(slope.TaperLength).Z - guide[0][0].Z) < .002 &&
                    Abs(slope.Rise - (slope.Path.Length - slope.TaperLength) * .03) < .003, "wrong taper height");
                Check(ParallelFork.TryFollow(guide, offset, offset, 80, 4, out var lifted, rise: 7),
                    "constant offset ramp");
                Check(Abs(lifted.Path.At(lifted.Path.Length).Z - guide[0][0].Z - 7) < .001,
                    "rise when the mouth is already beside the main road");
                Console.WriteLine($"Follow side={side} reverse={reverse}: max gap error {gapError:F4} m, peak {peak:F3}%");
            }
            Check(!ParallelFork.TryFollow(Arc(20, 3), 4, 18, 15, 4, out _), "inside fold");
            Check(!ParallelFork.TryFollow(road, 4, 16, 400, 4, out _, rise: 2), "rise with no run");
        }

        private static void Smooth()
        {
            LanePose P(double x, double y) => new LanePose(x, y, 18 + .01 * x, 1, 0);
            var nodes = Enumerable.Range(0, 11).Select(i => P(i * 42, 37 * Pow(Sin(i * PI / 10), 2))).ToArray();
            var spans = Enumerable.Range(0, 10).Select(i => new[] { nodes[i], P(42 * i + 14, nodes[i].Y),
                P(42 * i + 28, nodes[i + 1].Y), nodes[i + 1] }).ToArray();
            double previous = 100;
            foreach (var strength in new[] { 0d, .25, .5, .75, 1 })
            {
                Check(ThroughSolver.TryRefit(nodes, 0, true, false, 1, 1, out var result, out _,
                    spans, 160, strength, 120), "could not refit " + strength);
                var a = result.First().At(0);
                var b = result.Last().At(1);
                Check(a.DistanceTo(nodes[0]) < 1e-5 && b.DistanceTo(nodes.Last()) < 1e-5 &&
                    a.Tx > .999999 && b.Tx > .999999, "fixed contacts drifted");
                for (int i = 0; i < result.Length; ++i)
                    Check(Abs(result[i].D.Z - nodes[i+1].Z) < 1e-6, "moved an existing height");
                var deviation = Abs(result[4].D.Y);
                Check(deviation < previous && (strength > 0 || deviation > 33), "nonmonotone slider");
                previous = deviation;
            }
            Check(previous < .01, "full freedom retained the old bow");
        }

        internal static void Run()
        {
            var a = new LanePose(0, 0, 2, 1, 0);
            var b = new LanePose(250, -180, 5, Cos(PI*25/180), Sin(PI*25/180));
            Check(ConnectSolver.TrySolve(a,b,out var baseline,eased:true), "reference curve");
            Check(AlignmentSolver.TryConnect(a,b,out var chosen,120), "search failed");
            var q = AlignmentQuality.Measure(chosen);
            Check(q.Cost(120) < AlignmentQuality.Measure(baseline).Cost(120) - .01, "no improvement");
            Check(chosen.At(0).DistanceTo(a)<1e-6 && chosen.At(chosen.Length).DistanceTo(b)<1e-6,
                "automatic fit moved a contact");
            Check(AlignmentSolver.TryConnect(a,new LanePose(370,0,6,1,0),out var straight,240) &&
                AlignmentQuality.Measure(straight).Turn < 1e-6, "straight connection");
            Check(!AlignmentSolver.TryConnect(a,a,out _,120), "identical picks");
            Smooth();
            Follow();
        }
    }
}
