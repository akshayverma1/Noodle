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
            // Unequal native headings on both sides of a seam, varying
            // curvature, a width change and a staggered lane drop. Cover
            // partial stretches on both sides of the first taper knot.
            LanePose P(double x, double y) => new LanePose(x, y, 27 + .013 * x, 1, 0);
            var highway = new[] {
                new[] { P(0,0), P(15,0), P(30,1), P(45,4) },
                new[] { P(45,4), P(82,13), P(116,31), P(141,56) },
                new[] { P(141,56), P(152,66), P(162,83), P(169,104) },
                new[] { P(169,104), P(183,144), P(187,192), P(174,243) }
            };
            foreach (int side in new[] { -1, 1 })
            foreach (bool reverse in new[] { false, true })
            foreach (int taper in new[] { 35, 105, 192 })
            {
                var guide = reverse ? highway.Reverse().Select(c => c.Reverse().ToArray()).ToArray() : highway;
                Check(ParallelFork.TryFollow(guide, side * 3, side * 10.5, taper, 4, out var joined, 5, true),
                    $"Follow graded joints, side={side} reverse={reverse} taper={taper}");
                var last = joined.Path.At(joined.Path.Length);
                var goal = new NativeSegment(guide.Last()).At(1);
                Check(last.DistanceTo(ForkSolver.Offset(goal, side * 10.5)) < .001 &&
                    Abs(last.Z - goal.Z) < .001 && last.Tx * goal.Tx + last.Ty * goal.Ty > .9999999,
                    "multi-section gap at B");
                foreach (var pair in joined.Segments.Zip(joined.Segments.Skip(1), (u,v) => (u.At(1),v.At(0))))
                    Check(pair.Item1.Tx * pair.Item2.Tx + pair.Item1.Ty * pair.Item2.Ty > .99999999,
                        "copied a heading jump into the ramp");
            }
            highway[1][0] = P(45, 2);
            Check(!ParallelFork.TryFollow(highway, 3, 10.5, 90, 4, out _), "spanned unconnected roads");
            Check(ParallelFork.TryFollow(highway, 3, 10.5, 90, 4, out var widened,
                connectedOffsets: new[] { 10.5, 12.5, 12.5, 14.5 }), "connected staggered widths");
            Check(widened.Path.At(widened.Path.Length).DistanceTo(
                ForkSolver.Offset(new NativeSegment(highway.Last()).At(1), 14.5)) < .001, "used wrong end width");
            var pitched = highway.Select((c,i) => c.Select(q => new LanePose(q.X, q.Y,
                i == 0 ? q.Z : q.Z + .32, 1, 0)).ToArray()).ToArray();
            Check(!ConnectPath.TrySurveyConnected(pitched, out _) &&
                ParallelFork.TryFollow(pitched, 3, 10.5, 90, 4, out var climbed,
                    connectedOffsets: new[] { 10.5, 12.5, 12.5, 14.5 }) &&
                Abs(climbed.Path.At(climbed.Path.Length).Z - pitched.Last()[3].Z) < .001,
                "Follow blends staggered heights without relaxing the checks on new curves");

            // One lane appears just before B. The artificial subdivisions
            // of the approach should not force a tight wiggle in the ramp.
            LanePose[] Line(double x, double y, double end) => Enumerable.Range(0,4)
                .Select(i => P(x + (end - x) * i / 3, y)).ToArray();
            foreach (bool reverse in new[] { false, true })
            foreach (int side in new[] { -1, 1 })
            foreach (double tail in new[] { .5, 1, 16, 60 })
            {
                var parts = new[] { Line(0,0,38), Line(38,0,74), Line(74,0,76), Line(76,2 * side,76 + tail) };
                var facing = reverse ? parts.Reverse().Select(c => c.Reverse().ToArray()).ToArray() : parts;
                var offsets = new double[] { 12, 12, 12, 14 }.Select(q => q * side * (reverse ? -1 : 1)).ToArray();
                if (reverse) Array.Reverse(offsets);
                Check(ParallelFork.TryFollow(facing, offsets[0], offsets[0], 70, 4, out var follow,
                    connectedOffsets: offsets), "Follow near the end of a widening");
                var path = follow.Path;
                Check(Abs(path.At(0).Y - (reverse ? 16 : 12) * side) < .001 &&
                    Abs(path.At(path.Length).Y - (reverse ? 12 : 16) * side) < .001,
                    "the widening kept both selected points");
                Check(AlignmentQuality.Measure(path).Radius > 160, "the widening used the available approach");
            }
        }

        private static void Reconnect()
        {
            foreach (int side in new[] { -1, 1 })
            foreach (bool eased in new[] { false, true })
            foreach (double radius in new[] { 43d, 150, 590 })
            foreach (double sweep in new[] { .23, .9, 1.8 })
            {
                // Cut an arbitrary length out of a circular ramp, then
                // reconnect using only the contacts. No straight at either end.
                LanePose At(double u) => new LanePose(280 + radius * Sin(u), 30 + side * radius * (1 - Cos(u)),
                    10, Cos(u), side * Sin(u), side / radius);
                var a = At(0);
                var b = At(sweep);
                Check(ConnectSolver.TrySolve(a, b, out var path, eased: eased), "reconnect arc");
                Check(path.Points.All(p => Abs(radius * p.Curvature - side) < 1e-6),
                    "curve unnecessarily straightened at a contact");
                Check(NativeFit.TryFit(path, out var fit, 3) &&
                    fit.Segments.All(c => c.At(.5).Curvature * side > 0), "native turn changed direction");
                Check(AlignmentSolver.TryConnect(a, b, out var best, 120, eased: eased) &&
                    AlignmentQuality.Measure(best).Variation < 1e-6, "Best fit flattened a continuous turn");
                foreach (var target in new[] { 12d, 120d, 240d })
                {
                    Check(AlignmentSolver.TryJoin(a, b, out var direct, false, false, target, 0, eased) &&
                        AlignmentQuality.Measure(direct).CounterTurn < 1e-7, "mode changed a direct curve");
                    var guide = At(.35 * sweep);
                    Check(AlignmentSolver.TryGuided(new[] { a, guide, b }, out var via, target, eased, true, true) &&
                        via.Points.Any(p => p.DistanceTo(guide) < .001) &&
                        AlignmentQuality.Measure(via).CounterTurn < 1e-7, "guided arc changed direction");
                }
            }
            // A steadily tightening turn, then a genuine change of direction.
            // Both outcomes should respect what the two adjacent roads imply.
            foreach (bool eased in new[] { false, true })
            foreach (int sign in new[] { -1, 1 })
            {
                double k = .002, end = sign * .005, x = 0, y = 0;
                ConnectSolver.Integrate(0, k, end, 220, 0, 1, ref x, ref y, eased);
                double heading = 110 * (k + end);
                var a = new LanePose(0, 0, 0, 1, 0, k);
                var b = new LanePose(x, y, 0, Cos(heading), Sin(heading), end);
                Check(ConnectSolver.TrySolve(a, b, out var path, eased: eased) &&
                    Abs(path.At(0).Curvature - k) < 1e-8 && Abs(path.At(path.Length).Curvature - end) < 1e-8,
                    "curvature lost on noncircular gap");
                Check(AlignmentQuality.Measure(path).Reversals == (sign < 0 ? 1 : 0),
                    "wrong number of steering changes");
                var mark = path.At(.43 * path.Length);
                Check(AlignmentSolver.TryGuided(new[] { a, mark, b }, out var through, 240, eased, true, true) &&
                    through.Points.Any(p => p.DistanceTo(mark) < .001) &&
                    AlignmentQuality.Measure(through).Reversals == (sign < 0 ? 1 : 0),
                    "fixed guide introduced countersteering on a varying curve");
            }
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
            Reconnect();
            Follow();
        }
    }
}
