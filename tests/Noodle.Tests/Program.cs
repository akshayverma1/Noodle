using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Noodle.Core;

namespace Noodle.Tests
{
    internal static class Program
    {
        private static double maxError;

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "--loop-sweep") CrossingTests.Sweep();
                else if (args.Length == 1 && args[0] == "--loop-sweep-full") CrossingTests.Sweep(true);
                else if (args.Length == 2 && args[0] == "--loop-case") CrossingTests.Sweep(true, int.Parse(args[1]));
                else if (args.Length == 1 && args[0] == "--grade-sweep") LoopGradeTests.Run(true);
                else if (args.Length == 1 && args[0] == "--grade-sweep-full") LoopGradeTests.Run(true, 12000);
                else Run();
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        private static void Run()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            using var baselines = Load("expected");
            foreach (var name in new[] { "first-connect", "first-straight", "connect", "connect-lanes", "flyover", "bend",
                "loop-15", "loop-40", "loop-fixed", "loop-72", "loop-left", "loop-eased" })
                Compare(name, baselines.RootElement.GetProperty(name));

            CheckLoopLimits(baselines.RootElement);
            CheckInterchanges(baselines.RootElement);
            CheckTightLoopSweep();
            CheckTrimmedNodes();
            CheckLoopEndClearance();
            CheckRampNodes();
            CheckRampFits();
            CheckNativeFitRules();
            CheckNodeCounts();
            DrawSpanTests.Run();
            CheckForks();
            CheckRampAngles();
            CheckDivideAngles();
            PlainsReplay.CheckAll();
            SlopeTests.Run();
            ClearanceTests.Run();
            ConnectTurnTests.Run();
            BendTests.Run();
            LoopGradeTests.Run();
            SpiralFitTests.Run();
            AlignmentTests.Run();
            SavedSpiralTests.Run();
            ParallelTests.Run();
            ElasticTests.Run();
            CrossingTests.Run();
            EditingTests.Run();
            CheckMoves();
            CheckCrossings();
            foreach (string name in new[] { "through", "split", "split-down", "divide" })
                CheckAlignment(name, baselines.RootElement.GetProperty(name));
            CheckGradesAndCurvature();
            CheckFailures();
            Console.WriteLine("Grade, signed curvature, endpoint and invalid input checks passed.");
        }

        private static void CheckNodeCounts()
        {
            var a = new LanePose(0, 0, 0, 1, 0);
            var b = new LanePose(160, 0, 0, 1, 0);
            Check(ThroughSolver.TrySolve(new[] { a, new LanePose(80, 20, 0, 1, 0), b }, out var bend),
                "Three-point Draw bend");
            // Sample the same three-point bend every 12 m or less, as Draw
            // does when following terrain. Keep the middle point exactly.
            var stations = new System.Collections.Generic.List<double> { 0 };
            for (int i = 0; i < bend.Pieces.Count; ++i)
            {
                double start = stations[^1], length = bend.EndStation(i) - start;
                int n = (int)Math.Ceiling(length / 12);
                for (int j = 1; j <= n; ++j) stations.Add(start + length * j / n);
            }
            foreach (double rise in new[] { 0, .5 })
            {
                var heights = stations.Select(d => rise * Math.Sin(d * Math.PI / 45)).ToArray();
                var path = bend.WithVertical(VerticalCurve.Terrain(stations, heights, false));
                Check(NativeFit.TryFitDrawing(path, out var fit, NativeFit.PreferredSpan(16)) &&
                    fit.Segments.Count <= (rise == 0 ? 2 : 5) && fit.Segments.Any(s => s.End == path.EndStation(0)) &&
                    fit.MaxPositionError <= .05 && fit.MaxHeadingError <= .25 * Math.PI / 180 &&
                    fit.MaxHeightError <= .10, "Draw bend should need few nodes and keep the requested shape");
                Console.WriteLine($"Draw {path.Length:F1} m, terrain amplitude {rise:F1} m, {fit.Segments.Count - 1} intermediate nodes, " +
                    $"max plan {fit.MaxPositionError:F4} m, height {fit.MaxHeightError:F4} m");
            }

            Check(ConnectSolver.TrySolve(a, b, out var straight, straight: true), "Straight grade fixture");
            var ramp = straight.WithVertical(VerticalCurve.Crest(0, 7, straight.Length, 5, null, out _));
            Check(NativeFit.TryFit(ramp, out var slope) && slope.Segments.Count == 4 &&
                slope.MaxHeightError < 1e-8 && slope.Segments[0].End == 20 && slope.Segments[^1].Start == 140,
                "Level ends and eased climb share only the length cut on the constant grade");

            bool Level(NativeSegment c, double z) => Math.Abs(c.A.Z - z) < 1e-8 && Math.Abs(c.B.Z - z) < 1e-8 &&
                Math.Abs(c.C.Z - z) < 1e-8 && Math.Abs(c.D.Z - z) < 1e-8;
            foreach (double flat in new[] { .5, 4, 16 })
            {
                var climb = straight.WithVertical(VerticalCurve.Crest(0, 1, 160, 1, null, out _, flat, flat));
                Check(NativeFit.TryFitWithFallback(climb, out var fit, 10) && fit.Segments.Any(s => s.End == flat) &&
                    fit.Segments.Any(s => s.Start == 160 - flat) && Level(fit.Segments[0], 0) && Level(fit.Segments[^1], 1),
                    "Compaction preserves both level landings even below ordinary spacing");
                Check(ParallelFork.TryCreate(a, 0, flat, 60, 1, null, out var fork) &&
                    Level(fork.Segments[0], 0) && fork.Segments[0].D.X == flat,
                    "The straight run cannot absorb a short junction taper");
            }
            Check(ParallelFork.TryCreate(a, 0, 32, 60, 0, null, out var levelFork) &&
                levelFork.Segments.Count == 1, "A fully straight level fork can share a single section");
            var middle = new LanePose(40, 0, 0, 1, 0);
            Check(ThroughSolver.TrySolve(new[] { a, middle, new LanePose(80, 0, 0, 1, 0) }, out var drawn),
                "Straight Draw control fixture");
            drawn = drawn.WithVertical(VerticalCurve.Between(0, 0, drawn.Length));
            Check(NativeFit.TryFitDrawing(drawn, out var pinned, 10, junctions: new[] { 60d }) &&
                pinned.Segments.Any(c => c.End == drawn.EndStation(0)) && pinned.Segments.Any(c => c.End == 60),
                "A picked point and a crossing survive even on a straight line");

            bool Clear(LanePose p) => p.Y > 11.1 && p.Y < 128.9;
            (ConnectPath path, NativeFit fit, double landing) HighwayBend(double along, double rise, double angle)
            {
                double rad = angle * Math.PI / 180;
                var origin = new LanePose(0, 0, 0, Math.Cos(rad), Math.Sin(rad));
                Check(ConnectSolver.TrySolve(origin, new LanePose(along, 140, rise, origin.Tx, origin.Ty), out var s),
                    "Highway S bend fixture");
                double flat = NativeFit.Landing(s, 22.2, false, Clear);
                double g = VerticalCurve.CrestGrade(0, rise, s.Length, flat, flat, 0, 0);
                s = s.WithVertical(VerticalCurve.Crest(0, rise, s.Length, g, null, out _, flat, flat));
                Check(NativeFit.TryFitWithFallback(s, out var fit, NativeFit.PreferredSpan(12), Clear) ||
                    NativeFit.TryFit(s, out fit, NativeFit.MinimumSpan), "Highway S bend fit");
                return (s, fit, flat);
            }

            foreach (double rise in new[] { 0d, 1.5d })
            {
                var (path, fit, flat) = HighwayBend(44.8, rise, 6);
                var parts = fit.Segments;
                string name = $"Birdsong {rise} m rise, {parts.Count - 1} intermediate nodes";
                Check(parts.Count - 1 <= 4, name + " exceeds four intermediate nodes");
                Check(parts.Skip(1).All(c => Clear(c.At(0))), name + " lost junction clearance");
                Check(Level(parts[0], 0) && Level(parts[^1], rise), name + " lost a level landing");
                if (rise > 0)
                {
                    Near(name + " start landing", parts[0].End, flat);
                    Near(name + " end landing", path.Length - parts[^1].Start, flat);
                }
                CheckOptimisedFit(name, path, fit);
            }

            // Daisyfield approximation. The highways are nearly opposite
            // each other in plan, with a 12 m difference in elevation.
            foreach (double along in new[] { 11.16, 13.95, 16.74 })
            {
                const double rise = 12, landing = 32.2;
                Check(ConnectSolver.TrySolve(a, new LanePose(along, 186, rise, 1, 0), out var path),
                    "Long highway S bend");
                double grade = VerticalCurve.CrestGrade(0, rise, path.Length, landing, landing, 0, 0);
                path = path.WithVertical(VerticalCurve.Crest(0, rise, path.Length, grade, null, out _, landing, landing));
                Check(NativeFit.TryFit(path, out var fit, NativeFit.MinimumSpan), "Steep S bend fit");
                var spans = fit.Segments;
                string name = $"Daisyfield {along} m along, {spans.Count - 1} intermediate nodes";
                Check(spans.Count - 1 <= (along == 13.95 ? 6 : 8), name + " left too many nodes");
                Check(spans.All(s => s.End - s.Start >= 20 && s.End - s.Start <= NativeFit.MaxLength + 1e-6),
                    name + " left a cluster or an overlong section");
                Check(Level(spans[0], 0) && Level(spans[^1], rise), name + " lost a level landing");
                Near(name + " start landing", spans[0].End, landing);
                Near(name + " end landing", path.Length - spans[^1].Start, landing);
                CheckOptimisedFit(name, path, fit);
            }

            // Two parallel highways, 45 m along and 140 m across, with a
            // range of endpoint positions and both tangent and ramp entries.
            foreach (double along in new[] { 36d, 45d, 54d })
            foreach (double rise in new[] { 0d, 1.5d })
            foreach (double angle in new[] { 0d, 6d })
            {
                var fit = HighwayBend(along, rise, angle).fit;
                Check(fit.Segments.Count <= (along == 45 ? 7 : 9) + (rise == 0 ? 0 : 2) &&
                    fit.MaxPositionError <= .05 && fit.MaxHeadingError <= NativeFit.HeadingTolerance &&
                    fit.MaxHeightError <= .1 && Level(fit.Segments[0], 0) && Level(fit.Segments[^1], rise),
                    $"Highway S bend {along}/{rise}/{angle} got {fit.Segments.Count - 1} nodes");
            }

            foreach (bool eased in new[] { false, true })
            {
                Check(ConnectSolver.TrySolve(a, new LanePose(120, 120, 0, 0, 1), out var corner,
                    bend: 10, eased: eased), "Adjusted right-angle turn");
                var curve = corner.WithVertical(VerticalCurve.Crest(0, 0, corner.Length, 0, null, out _));
                Check(NativeFit.TryFitWithFallback(curve, out var fit, NativeFit.PreferredSpan(16)) &&
                    fit.Segments.Count <= 5,
                    "Adjusted turn avoids repeated short sections while following the bend");
                CheckOptimisedFit($"Connect {curve.Length:F1} m, eased={eased}, {fit.Segments.Count - 1} intermediate nodes", curve, fit);
            }
        }

        private static void CheckOptimisedFit(string name, ConnectPath path, NativeFit fit)
        {
            // Sample the submitted cubics back onto the requested path so
            // the check is independent of the fitter's choice of stations.
            double plan = 0, height = 0, heading = 0, grade = 0, previous = 0;
            foreach (var c in fit.Segments)
            {
                Near(name + " contiguous stations", c.Start, previous);
                CheckControl(c.A, c.B, path.At(c.Start), path.GradeAt(c.Start), 1);
                CheckControl(c.D, c.C, path.At(c.End), path.GradeAt(c.End), -1);
                double integrated = 0, prior = 0, peak = 0;
                const int count = 1024;
                for (int i = 0; i <= count; ++i)
                {
                    double t = (double)i / count;
                    var q = c.At(t);
                    double d = c.Start + t * (c.End - c.Start);
                    for (int j = 0; j < 6 && i > 0 && i < count; ++j)
                    {
                        var v = path.At(d);
                        d = Math.Clamp(d + (q.X - v.X) * v.Tx + (q.Y - v.Y) * v.Ty, c.Start, c.End);
                    }
                    if (i > 0 && !(d > previous)) throw new InvalidOperationException(name + " doubles back");
                    var p = path.At(d);
                    double error = Math.Abs(p.Curvature - q.Curvature);
                    if (i == 0 || i == count) Check(error <= .0004, $"{name} join curvature error {error}");
                    integrated += .5 * (prior + error) * (d - previous);
                    peak = Math.Max(peak, error);
                    previous = d;
                    prior = error;
                    plan = Math.Max(plan, Length(p.X - q.X, p.Y - q.Y));
                    height = Math.Max(height, Math.Abs(p.Z - q.Z));
                    heading = Math.Max(heading, Math.Abs(Math.Atan2(p.Tx * q.Ty - p.Ty * q.Tx,
                        p.Tx * q.Tx + p.Ty * q.Ty)) * 180 / Math.PI);
                    grade = Math.Max(grade, Math.Abs(path.GradeAt(d) - c.GradeAt(t)));
                }
                Check(peak <= .0004 || integrated <= 2 * Math.PI / 180, $"{name} accumulated turn error {integrated}");
            }
            Near(name + " terminal station", previous, path.Length);
            string report = $"{name}, max errors {plan:F4} m plan, {height:F4} m height, " +
                $"{heading:F3} deg heading, {grade:F3} percentage points grade";
            Check(plan <= .05 && height <= .10 && heading <= .5 && grade <= .25, report);
            Console.WriteLine(report);
        }

        private static void CheckNativeFitRules()
        {
            Near("narrow road spacing", NativeFit.PreferredSpan(4), 5);
            Near("ordinary road spacing", NativeFit.PreferredSpan(16), 10);
            Near("wide road spacing", NativeFit.PreferredSpan(48), 20);

            var origin = new LanePose(0, 0, 0, 1, 0);
            Check(ConnectSolver.TrySolve(origin, new LanePose(210, 0, 0, 1, 0), out var path, straight: true),
                "Straight junction fixture");
            // A junction 4 m from the start requires the shorter-span retry.
            // Keep the junction itself and forbid any other node before 80 m.
            var cuts = new[] { 4d };
            Check(!NativeFit.TryFit(path, out _, 10, requiredNodes: cuts), "Preferred spacing rejects a short stub");
            Check(NativeFit.TryFitWithFallback(path, out var fit, 10, p => p.X >= 80, cuts) &&
                fit.Segments[0].End == 4 && fit.Segments.Skip(1).All(s => s.End >= 80),
                "Retry keeps required junctions and moves optional nodes clear");
            Check(!NativeFit.TryFitWithFallback(path, out _, 10, _ => false, cuts) &&
                !NativeFit.TryFitWithFallback(path, out _, 10, requiredNodes: new[] { 2d }),
                "Retry must not discard a node restriction or create a sub-3 m stub");

            foreach (int sign in new[] { -1, 1 })
            {
                var pose = new LanePose(0, 0, 0, 1, 0, sign * .125);
                Check(!pose.FoldsInsideEdge(15.99) && pose.FoldsInsideEdge(16), "Fold at exactly half the full width");
                Check(ConnectSolver.TrySolve(origin, new LanePose(40, 40 * sign, 0, 0, sign), out var turn) &&
                    !turn.FoldsInsideEdge(8) && turn.FoldsInsideEdge(100), "Check the inside of both turns");
            }
            foreach (var (taper, offset, parts) in new[] { (96d, 0d, 1), (96.01, 0, 2), (287, 6, 3), (289, 6, 6) })
                Check(ParallelFork.TryCreate(origin, offset, taper, 0, 0, null, out var fork, approachDegrees: 0) &&
                    fork.Segments.Count == parts, $"Taper subdivisions at {taper} m");
            Console.WriteLine("PASS native fit spacing, junction constraints, inner edges and taper subdivisions.");
        }

        private static void CheckForks()
        {
            foreach (bool right in new[] { false, true })
            {
                int sign = right ? 1 : -1;
                var one = new float[] { 0 };
                var two = new float[] { -2, 2 };
                var four = new float[] { -6, -2, 2, 6 };
                var five = new float[] { -8, -4, 0, 4, 8 };
                double entry = ParallelFork.OutsideLane(five, right);
                Near("5 to 4 tangent gap", ParallelFork.TangentGap(24, 20, 8, entry, right), -4);
                foreach (var gap in new[] { -12.0, -4.25, 0, 4.75 })
                {
                    double centre = ParallelFork.BranchOffset(23.5, 20.25, 7, gap, right);
                    Near("Inverse shoulder gap", ParallelFork.TangentGap(23.5, 20.25, 7, centre, right), gap);
                }
                Near("5 to 4 through centre", ParallelFork.ThroughOffset(24, 20, right), -sign * 2);
                Near("Separate bridge mouths", ParallelFork.SeparateMouth(sign * 4, -sign * 2, sign * 20,
                    12, 8, right), sign * 8.5);
                Near("Respect narrow ramp", ParallelFork.SeparateMouth(sign * 4, -sign * 2, sign * 6,
                    12, 8, right), sign * 6);
                Near("5 to 4 exit", ParallelFork.ConnectorOffset(entry, one, right), sign * 8);
                Near("5 to 3 exit", ParallelFork.ConnectorOffset(entry, two, right), sign * 6);
                double receive = ParallelFork.ThroughOffset(16, 20, right) + ParallelFork.OutsideLane(four, right);
                Near("3 to 4 merge", ParallelFork.ConnectorOffset(receive, one, right), sign * 8);
                Near("2 to 4 merge", ParallelFork.ConnectorOffset(ParallelFork.ThroughOffset(12, 20, right) +
                    ParallelFork.OutsideLane(four, right), two, right), sign * 8);
                var offsetRamp = new float[] { -1.75f, 2.25f };
                var custom = new float[] { -6, -1.5f, 1.5f, 5.5f };
                double outer = ParallelFork.ThroughOffset(15, 19.5, right) + ParallelFork.OutsideLane(custom, right);
                Near("asymmetric ramp and shoulders", ParallelFork.ConnectorOffset(outer, offsetRamp, right),
                    right ? 5.5 : -6.5);
            }
            Console.WriteLine("PASS outer lane alignment on left and right splits, merges and asymmetric ramps.");
            int count = 0;
            foreach (bool right in new[] { false, true })
            foreach (double heading in new[] { 0, Math.PI, .482, -2.53 })
            foreach (var widths in new[] { (24d, 20d, 8d), (24, 16, 12), (20, 12, 12), (17.5, 13.2, 7.7) })
            foreach (double gap in new[] { 0, .25, 1, 6, 15.75 })
            foreach (double run in new[] { 0, 21, 117.5 })
            foreach (double? rise in new double?[] { null, 0, -4.75, 6 })
            {
                var (original, through, branch) = widths;
                int sign = right ? 1 : -1;
                var start = new LanePose(3700, 2500, 460, Math.Cos(heading), Math.Sin(heading));
                double Side(LanePose p) => (p.Y - start.Y) * start.Tx - (p.X - start.X) * start.Ty;
                var shift = ParallelFork.ThroughOffset(original, through, right);
                var wanted = ParallelFork.BranchOffset(original, through, branch, gap, right);
                Near("unchanged edge", shift - sign * through * .5, -sign * original * .5);
                double inlet = sign * (original - branch) / 2;
                var mouth = ForkSolver.Offset(start, inlet);
                bool possible = ParallelFork.TryCreate(mouth, wanted - inlet, 72, run, -2.25, rise, out var fork);
                if (run == 0 && (rise ?? 0) != 0)
                {
                    Check(!possible, "No vertical jump when the straight is absent");
                    ++count;
                    continue;
                }
                Check(possible, "Native fork");
                var p = fork.Path;
                var last = p.At(p.Length);
                Near("near edge alignment", sign * (Side(last) - shift) - (through + branch) * .5, gap);
                Near("end direction", last.Tx * start.Tx + last.Ty * start.Ty, 1);
                Near("tangent curvature", last.Curvature, 0);
                Near("absolute rise", last.Z - start.Z, rise ?? (-.0225 * .75 * run));
                if (!rise.HasValue) Near("grade", fork.Grade, -2.25);
                foreach (var ctrl in new[] { fork.Segments[0].A, fork.Segments[0].B, fork.Segments[0].C, fork.Segments[0].D })
                    Near("flat junction across taper", ctrl.Z, start.Z);
                if (run > 0)
                {
                    var lead = fork.Segments[1];
                    var tail = fork.Segments[fork.Segments.Count - 1];
                    Near("no step at straight", lead.A.Z, lead.B.Z);
                    Near("finish level", tail.C.Z, tail.D.Z);
                    if (last.Z != start.Z && run < 384)
                    {
                        Near("parabolic lead", lead.At(.5).Z - start.Z, (lead.D.Z - start.Z) * .25);
                        Near("straight reaches exact grade", (lead.D.Z - lead.C.Z) / (run / 12) * 100, fork.Grade);
                    }
                }
                double previous = sign * inlet;
                foreach (var pose in p.Points)
                {
                    double side = sign * Side(pose);
                    Check(side >= previous - 1e-6 && side <= sign * wanted + 1e-6, "No overlap or overshoot");
                    previous = side;
                }
                foreach (var part in fork.Segments.Skip(1))
                    for (int i = 0; i <= 10; ++i) Near("no curved tail", part.At(i / 10d).Curvature, 0);
                ++count;
            }
            Check(!ParallelFork.TryCreate(default, 1, 40, 40, 2, 1, out _), "Missing direction");
            Check(!ParallelFork.TryCreate(new LanePose(0, 0, 0, 1, 0), 4, 0, 20, 0, null, out _), "Zero taper");
            Console.WriteLine($"{count} parallel forks passed with preserved road edges, exact gaps, rise and no curved tail.");
        }

        private static void CheckRampAngles()
        {
            int count = 0;
            var start = new LanePose(3692, 2468, 128, Math.Cos(.73), Math.Sin(.73));
            foreach (int sign in new[] { -1, 1 })
            foreach (bool clear in new[] { false, true })
            foreach (double gap in new[] { 0d, 14, 25 })
            foreach (double degrees in new[] { .5, 16.75, 45, 90 })
            foreach (double run in new[] { 0d, 76, 240 })
            foreach (double taper in new[] { 72d, 297 })
            {
                double turn = sign * degrees * Math.PI / 180;
                var dir = ForkSolver.Offset(start, 0, turn);
                double approach = clear ? 5 : 0;
                Check(ParallelFork.TryCreate(start, gap * sign, taper, run, 2, null, out var fork,
                    approach, clear, degrees * sign), "Rotated ramp failed to fit");
                var head = fork.Segments[0].At(0);
                var last = fork.Path.At(fork.Path.Length);
                double mouth = gap == 0 ? 0 : sign * Math.Min(3 * gap / taper, Math.Tan(approach * Math.PI / 180));
                Near("Ramp mouth angle", (head.Ty * start.Tx - head.Tx * start.Ty) /
                    (head.Tx * start.Tx + head.Ty * start.Ty), mouth);
                Near("Ramp end heading X", last.Tx, dir.Tx);
                Near("Ramp end heading Y", last.Ty, dir.Ty);
                Near("Ramp end curvature", last.Curvature, 0);
                Near("Ramp rise", last.Z - start.Z, run * .015);
                double radius = run + taper * ParallelFork.TurnFraction;
                double lead = taper * (1 - ParallelFork.TurnFraction);
                Near("Ramp end X", last.X, start.X + lead * start.Tx - sign * gap * start.Ty + radius * dir.Tx);
                Near("Ramp end Y", last.Y, start.Y + lead * start.Ty + sign * gap * start.Tx + radius * dir.Ty);
                for (int i = 1; i < fork.Segments.Count; i++)
                {
                    var a = fork.Segments[i - 1].At(1);
                    var b = fork.Segments[i].At(0);
                    Near("Ramp tangent continuity", a.Tx * b.Tx + a.Ty * b.Ty, 1);
                    Near("Ramp curvature continuity", a.Curvature, b.Curvature);
                }
                foreach (var part in fork.Segments)
                {
                    if (part.D.Z == start.Z)
                        Check(part.A.Z == start.Z && part.B.Z == start.Z && part.C.Z == start.Z, "Taper grade changed");
                    else Near("Ramp straight run", part.At(.5).Curvature, 0);
                }
                ++count;
            }
            foreach (double bad in new[] { -91, 91, double.NaN })
                Check(!ParallelFork.TryCreate(start, 5, 72, 12, 0, null, out _, 5, true, bad), "Invalid ramp angle");
            Console.WriteLine($"PASS {count} rotated ramps with mirrored turns, level tapers, exact run headings and heights.");
        }

        private static void CheckDivideAngles()
        {
            var origin = new LanePose(3942, -2086, 71, Math.Cos(.61), Math.Sin(.61));
            const double taper = 148, firstWidth = 16, secondWidth = 8;
            int count = 0;
            foreach (int side in new[] { -1, 1 })
            foreach (bool clear in new[] { false, true })
            foreach (double turn in new[] { -90d, -18.5, 0, 37.75, 90 })
            foreach (double gap in new[] { 0d, 17 })
            foreach (double shift in new[] { -8.5, 0, 11 })
            foreach (double run in new[] { 0d, 82 })
            {
                var heading = ForkSolver.Offset(origin, 0, turn * Math.PI / 180);
                double approach = clear ? 5 : 2;
                LanePose Arm(double mouth, double centre)
                {
                    Check(ParallelFork.TryDivideArm(origin, mouth, centre, taper, run, -2, null, out var arm,
                        approach, clear, turn), "Divide arm did not fit");
                    var entry = ForkSolver.Offset(origin, mouth);
                    var head = arm.Segments[0].At(0);
                    Near("Fixed Divide start", head.DistanceTo(entry), 0);
                    Near("Level Divide start", head.Z, origin.Z);
                    var end = arm.Path.At(arm.Path.Length);
                    double lead = taper * (1 - ParallelFork.TurnFraction);
                    double length = taper * ParallelFork.TurnFraction + run;
                    Near("Divide end X", end.X, origin.X + lead * origin.Tx + length * heading.Tx - centre * heading.Ty);
                    Near("Divide end Y", end.Y, origin.Y + lead * origin.Ty + length * heading.Ty + centre * heading.Tx);
                    Near("Divide end heading", end.Tx * heading.Tx + end.Ty * heading.Ty, 1);
                    Near("Divide end height", end.Z, origin.Z - run * .015);
                    if (turn == 0 && shift == 0)
                    {
                        Check(ParallelFork.TryCreate(entry, centre - mouth, taper, run, -2, null, out var old,
                            approach, clear) && old.Segments.SequenceEqual(arm.Segments), "Default Divide cubics changed");
                    }
                    return end;
                }
                var a = Arm(5 * side, shift + side * (firstWidth + gap) * .5);
                var b = Arm(-3 * side, shift - side * (secondWidth + gap) * .5);
                Near("Signed Divide edge gap", side * ((a.Y - b.Y) * heading.Tx - (a.X - b.X) * heading.Ty) -
                    (firstWidth + secondWidth) * .5, gap);
                ++count;
            }
            Check(!ParallelFork.TryDivideArm(origin, 0, 40, 8, 30, 0, null, out _, 5, false, 90),
                "A negative inner taper must not reverse the junction");
            Console.WriteLine($"PASS {count} Divide layouts with fixed mouths, unequal widths and exact turned gaps.");
        }

        private static void CheckCrossings()
        {
            for (int i = 0; i < 16; ++i)
            {
                double cos = Math.Cos(Math.PI * i / 8), sin = Math.Sin(Math.PI * i / 8);
                NativePoint P(double x, double y, double z = 0) =>
                    new NativePoint(3963 + x * cos - y * sin, -2571 + x * sin + y * cos, z + 350);
                var road = new CrossingCurve(P(0, 0), P(40, 0), P(80, 0), P(120, 0));
                CrossingCurve Over(double y, double h) =>
                    new CrossingCurve(P(60, y, h), P(60, 20, h), P(60, 40, h), P(60, 60, h));
                Check(road.Separation(Over(-10, 8)) == 8, "Bridge at the clearance limit");
                Check(road.Separation(Over(-20, -7)) == 7, "Low tunnel clearance");
                Check(double.IsPositiveInfinity(road.Separation(Over(.1, 0))), "Non-intersecting roads");
                // The same two cubics meet at t=0 and again at t=0.5.
                var returnToParent = new CrossingCurve(P(0, 0), P(40, -10, 2), P(80, 0, 4), P(120, 30, 6));
                double second = returnToParent.Separation(road, sharedStart: true);
                Check(second > 2.99 && second <= 3, "Second intersection with a selected parent");
                var reverse = new CrossingCurve(P(120, 30, 6), P(80, 0, 4), P(40, -10, 2), P(0, 0));
                Check(Math.Abs(reverse.Separation(road, sharedEnd: true) - second) < .001,
                    "Reversed parent crossing");
                var tangent = new CrossingCurve(P(0, 30), P(40, -10), P(80, -10), P(120, 30));
                Check(tangent.Separation(road) == 0, "Tangency detected");
                var ramp = new CrossingCurve(P(0, 0), P(40, 15), P(80, 15), P(120, 30));
                Check(double.IsPositiveInfinity(ramp.Separation(road, sharedStart: true)), "Shared exit");
                // At x=30 and x=90 the ease first clears, then hits the road.
                var twice = new CrossingCurve(P(0, 9, 12), P(40, -7, 8), P(80, -7, 4), P(120, 9, 0));
                double least = road.Separation(twice);
                Check(least > 2.99 && least <= 3, "Both intersections tested");
            }
            var invalid = new NativePoint(0, double.NaN, 0);
            Check(new CrossingCurve(default, invalid, default, default).Separation(default) == 0,
                "Unverified crossings must be blocked");
            Console.WriteLine("129 checks for clearance, tangencies, shared junctions and multiple crossings passed.");
        }

        private static void CheckMoves()
        {
            double Grade(NativePoint a, NativePoint b) => (b.Z - a.Z) * 100 /
                Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
            int cases = 0;
            for (int direction = 0; direction < 12; ++direction)
            for (int mask = 0; mask < 4; ++mask)
            for (int side = -1; side <= 1; side += 2)
            {
                double angle = direction * Math.PI / 6;
                double x = Math.Cos(angle), y = Math.Sin(angle);
                LanePose Point(double u, double v, double z) =>
                    new LanePose(3360 + u*x - v*y, -2100 + u*y + v*x, z, x, y);
                var a = Point(0, 0, 100);
                var m = Point(115, 25 * side, 102);
                var b = Point(246, 0, 103);
                bool start = (mask & 1) != 0, end = (mask & 2) != 0;
                Check(ThroughSolver.TryElastic(new[] { a, Point(115, 0, 102), b }, new[] { 0d, 115, 246 },
                    1, m, 45, true, null, start ? .5 : (double?)null, end ? -1 : (double?)null,
                    out var parts) && parts.Length == 2, "Move refit failed");
                var left = parts[0]; var right = parts[1];
                var i = left.At(1); var j = right.At(0);
                Check(i.X == m.X && i.Y == m.Y && i.Z == m.Z && j.X == i.X && j.Y == i.Y && j.Z == i.Z &&
                    i.Tx*j.Tx + i.Ty*j.Ty > 1 - 1e-12, "Discontinuous moved join");
                Check(Math.Abs(Grade(left.C, left.D) - Grade(right.A, right.B)) < 1e-10, "Moved join slope");
                var p = left.At(0); var q = right.At(1);
                if (start) Check(p.Tx*x + p.Ty*y > 1 - 1e-12 && Math.Abs(Grade(left.A, left.B) - .5) < 1e-10,
                    "First existing alignment changed");
                if (end) Check(q.Tx*x + q.Ty*y > 1 - 1e-12 && Math.Abs(Grade(right.C, right.D) + 1) < 1e-10,
                    "Last existing alignment changed");
                ++cases;
            }
            var at = new LanePose(10, 1, 0, 1, 0);
            Check(!ThroughSolver.TryElastic(new[] { at, at, at }, new[] { 0d, 1, 2 },
                1, at, 45, true, null, null, null, out _), "Zero move spans");
            Console.WriteLine($"{cases} moved nodes with free or fixed endpoint directions and grades passed.");
        }

        private static JsonDocument Load(string name) => JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".json")));

        private static double Number(this JsonElement e, string key) => e.GetProperty(key).GetDouble();

        private static LanePose Anchor(JsonElement pose, double z)
        {
            var dir = pose.GetProperty("dir");
            return new LanePose(pose.Number("x"), pose.Number("y"), z,
                dir.Number("x"), dir.Number("y"), pose.Number("curv"));
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static void Near(string name, double actual, double expected)
        {
            var error = Math.Abs(actual - expected);
            Check(error < 1e-7, $"{name} expected {expected:R}, got {actual:R}");
            maxError = Math.Max(maxError, error);
        }

        private static void Compare(string name, JsonElement expected)
        {
            using var project = Load(name);
            var road = project.RootElement.GetProperty("roads").EnumerateArray()
                .Single(r => r.Number("id") == project.RootElement.Number("sel"));
            maxError = 0;
            var a = Anchor(expected.GetProperty("A"), expected.Number("z0"));
            var b = Anchor(expected.GetProperty("B"), expected.Number("z1"));
            string shape = road.GetProperty("shape").GetString();
            ConnectPath path;
            if (shape == "loop")
            {
                // Use the fixture's resolved contact poses and radius. The solver
                // cannot move the contacts or increase the requested radius.
                double radius = expected.GetProperty("layout").Number("radius");
                bool right = road.Number("loopSide") > 0;
                Check(PrototypeLoops.TrySolve(a, b, radius, right, road.Number("grade"), out path, road.Number("k") == 3),
                    name + " loop");
                var circle = path.Pieces.Single(p => p.Start == p.End && p.Start != 0);
                Near(name + " signed radius", 1 / circle.Start, right ? radius : -radius);
                Near(name + " sweep", circle.Start * circle.Length, expected.GetProperty("circle").Number("sweep"));
            }
            else
                Check(ConnectSolver.TrySolve(a, b, out path, shape == "straight", road.Number("grade"), road.Number("bend")),
                    $"{name} failed to fit");

            Check(path.IsLoop == (shape == "loop"), name + " loop flag");
            Near(name + ".L", path.Length, expected.Number("L"));
            Near(name + ".handleZ", path.At(path.Length / 2).Z, expected.Number("handleZ"));
            Near(name + ".gradeAt", path.GradeForMidpoint(expected.Number("handleZ")), road.Number("grade"));
            if (shape != "straight")
            {
                var pieces = expected.GetProperty("pieces");
                Check(pieces.GetArrayLength() == path.Pieces.Count, name + " piece count");
                for (int i = 0; i < path.Pieces.Count; i++)
                {
                    var piece = path.Pieces[i];
                    Near($"{name}.piece[{i}].start", piece.Start, pieces[i].Number("start"));
                    Near($"{name}.piece[{i}].end", piece.End, pieces[i].Number("end"));
                    Near($"{name}.piece[{i}].length", piece.Length, pieces[i].Number("length"));
                }
            }

            var samples = expected.GetProperty("samples");
            Check(samples.GetArrayLength() == 33, name + " station count");
            for (int i = 0; i <= 32; i++)
            {
                string row = $"{name}[{i}].";
                var s = samples[i];
                double d = path.Length * i / 32;
                var p = path.At(d);
                Near(row + "d", d, s.Number("d"));
                Near(row + "x", p.X, s.Number("x"));
                Near(row + "y", p.Y, s.Number("y"));
                Near(row + "tx", p.Tx, s.Number("tx"));
                Near(row + "ty", p.Ty, s.Number("ty"));
                Near(row + "curvature", p.Curvature, s.Number("curvature"));
                Near(row + "z", p.Z, s.Number("z"));
            }
            Console.WriteLine($"{name,-14} {path.Length,13:F9} m, 33 stations passed, max absolute error {maxError:E2}");
            if (name == "loop-15" || name == "loop-eased") Check(!NativeFit.TryFit(path, out _), "Reject a short transition");
            else CheckNative(name, path);
        }

        private static void CheckNative(string name, ConnectPath path)
        {
            Check(NativeFit.TryFit(path, out var fit), name + " native fit");
            Check(fit.Segments.Count <= Math.Ceiling(path.Length * 6 / 200), name + " excessive nodes");
            double start = 0;
            double plan = 0, height = 0, heading = 0, curvature = 0;
            foreach (var segment in fit.Segments)
            {
                Near(name + " contiguous stations", segment.Start, start);
                double span = segment.End - segment.Start;
                Check(span >= (path.IsLoop ? 15 : 20) - 1e-8 && span <= 96 + 1e-8, name + " native span length");
                start = segment.End;
                CheckControl(segment.A, segment.B, path.At(segment.Start), path.GradeAt(segment.Start), 1);
                CheckControl(segment.D, segment.C, path.At(segment.End), path.GradeAt(segment.End), -1);

                // Independently compare equal fractions of measured arc length.
                // NativeFit measures by closest point on the cubic instead.
                const int n = 1024;
                var stations = new double[n + 1];
                var p = segment.At(0);
                for (int i = 1; i <= n; i++)
                {
                    var q = segment.At((double)i / n);
                    stations[i] = stations[i - 1] + Length(p.X - q.X, p.Y - q.Y);
                    p = q;
                }
                for (int i = 0; i <= n; i++)
                {
                    var q = segment.At((double)i / n);
                    p = path.At(segment.Start + span * stations[i] / stations[n]);
                    plan = Math.Max(plan, Length(p.X - q.X, p.Y - q.Y));
                    height = Math.Max(height, Math.Abs(p.Z - q.Z));
                    heading = Math.Max(heading, Math.Abs(Math.Atan2(p.Tx * q.Ty - p.Ty * q.Tx, p.Tx * q.Tx + p.Ty * q.Ty)));
                    curvature = Math.Max(curvature, Math.Abs(p.Curvature - q.Curvature));
                }
            }
            Near(name + " terminal station", start, path.Length);
            Check(plan <= (path.IsLoop ? .01 : NativeFit.PositionTolerance) &&
                height <= (path.IsLoop ? .04 : NativeFit.HeightTolerance) &&
                heading <= (path.IsLoop ? .04 * Math.PI / 180 : NativeFit.HeadingTolerance) &&
                curvature <= (path.IsLoop ? .0004 : .0002),
                $"{name} native deviations {plan}, {height}, {heading}, {curvature}");
            Check(Math.Abs(fit.MaxPositionError - plan) < .001 && Math.Abs(fit.MaxHeightError - height) < .001 &&
                Math.Abs(fit.MaxHeadingError - heading) < .00003 && Math.Abs(fit.MaxCurvatureError - curvature) < .00001,
                $"{name} measured vs reported {plan} / {fit.MaxPositionError}, {height} / {fit.MaxHeightError}, " +
                $"{heading} / {fit.MaxHeadingError}, {curvature} / {fit.MaxCurvatureError}");
            Console.WriteLine($"  {fit.Segments.Count} cubics, max plan {fit.MaxPositionError:F6} m, " +
                $"height {fit.MaxHeightError:F6} m, heading {fit.MaxHeadingError * 180 / Math.PI:F6} deg, " +
                $"curvature {fit.MaxCurvatureError:E3} /m");
        }

        private static double Length(double x, double y) => Math.Sqrt(x * x + y * y);

        private static void CheckControl(NativePoint end, NativePoint handle, LanePose p, double grade, int sign)
        {
            Near("native endpoint x", end.X, p.X);
            Near("native endpoint y", end.Y, p.Y);
            Near("native endpoint z", end.Z, p.Z);
            double dx = handle.X - end.X, dy = handle.Y - end.Y;
            double distance = sign * Length(dx, dy);
            Near("native tangent x", dx / distance, p.Tx);
            Near("native tangent y", dy / distance, p.Ty);
            Near("native grade", 100 * (handle.Z - end.Z) / distance, grade);
        }

        private static void CheckGradesAndCurvature()
        {
            var a = new LanePose(0, 0, 24, 2, 0, .003);
            var b = new LanePose(200, 40, 32, .8, .6, -.002);
            Check(ConnectSolver.TrySolve(a, b, out var path, entryGrade: 5), "Unequal heights");
            Near("start curvature", path.At(0).Curvature, a.Curvature);
            Near("end curvature", path.At(path.Length).Curvature, b.Curvature);
            Near("start tangent", path.At(0).Tx, 1);
            Near("end tangent", path.At(path.Length).Ty, b.Ty);
            Near("start elevation", path.At(-1).Z, a.Z);
            Near("end elevation", path.At(path.Length + 1).Z, b.Z);
            Near("entry grade", 100 * (path.At(1).Z - a.Z), 5);
            Near("exit grade", 100 * (b.Z - path.At(path.Length - 1).Z), 200 * (b.Z - a.Z) / path.Length - 5);
            Near("reported exit grade", path.ExitGrade, 100 * (b.Z - path.At(path.Length - 1).Z));
            Near("midpoint inverse", path.GradeForMidpoint(path.At(path.Length / 2).Z), 5);
            Check(ConnectSolver.TrySolve(a, b, out var line, straight: true, entryGrade: 3), "Straight slope");
            Near("straight length", line.Length, Math.Sqrt(200 * 200 + 40 * 40));
            Near("straight heading", line.At(0).Ty, 40 / line.Length);
            Near("straight curvature", line.At(0).Curvature, 0);
            Near("straight midpoint", line.GradeForMidpoint(line.At(line.Length / 2).Z), 3);
        }

        private static void CheckLoopLimits(JsonElement fixtures)
        {
            var fixedEnds = fixtures.GetProperty("loop-fixed");
            var a = Anchor(fixedEnds.GetProperty("A"), fixedEnds.Number("z0"));
            var b = Anchor(fixedEnds.GetProperty("B"), fixedEnds.Number("z1"));
            Check(PrototypeLoops.TryMinimumRadius(a, b, true, out double minimum), "Fixed loop lower bound");
            Near("minimum fixed radius", minimum, 51);
            foreach (double r in new[] { -1, 0, 14, 40, 50, double.PositiveInfinity, double.NaN })
                Check(!PrototypeLoops.TrySolve(a, b, r, true, 3, out _), $"No silent loop adjustment from {r}");

            for (int r = 51; r <= 150; r++)
            {
                Check(PrototypeLoops.TrySolve(a, b, r, true, 3, out var path), $"Right loop {r}");
                LanePose Mirror(LanePose p) => new LanePose(p.X, -p.Y, p.Z, p.Tx, -p.Ty, -p.Curvature);
                Check(PrototypeLoops.TrySolve(Mirror(a), Mirror(b), r, false, 3, out var left), $"Left loop {r}");
                Near("mirror length", left.Length, path.Length);
                Near("fixed A", path.At(0).X, a.X);
                Near("fixed B", path.At(path.Length).Y, b.Y);
                Near("requested radius", 1 / path.Pieces.Max(piece => piece.Start), r);
            }

            var crossing = fixtures.GetProperty("loop-crossing");
            Check(!PrototypeLoops.TrySolve(Anchor(crossing.GetProperty("A"), 0), Anchor(crossing.GetProperty("B"), 8),
                40, false, 3, out _), "Reject crossing fixture with corrective turns");
            var east = new LanePose(0, 0, 0, 1, 0);
            var distant = new LanePose(-312, 312, 0, 0, -1);
            Check(PrototypeLoops.TryLimits(east, distant, true, 51, 0, 0, out var large) &&
                Math.Ceiling(large.Minimum) == 385 && double.IsPositiveInfinity(large.Maximum),
                "385 m loop is available without a radius ceiling");
            foreach (double r in new[] { large.Minimum, 385, 513.875, 1000 })
            {
                Check(PrototypeLoops.TrySolve(east, distant, r, true, 0, out var path) && path.Length > 1500 &&
                    NativeFit.TryFit(path, out var fit, 5) && fit.Segments.Count <= NativeFit.MaxSegments,
                    "Large loop reaches a native road fit");
                Near("direct loop precision", 1 / path.Pieces.Max(piece => piece.Start), r);
            }
            Check(PrototypeLoops.TrySolve(east, new LanePose(-4, 4, 0, 0, -1), 12.25, true, 0, out _),
                "No arbitrary radius floor on short approaches");
            var north = new LanePose(80, -80, 10, 0, -1);
            Check(PrototypeLoops.TryMinimumRadius(east, north, true, out _) &&
                !PrototypeLoops.TrySolve(east, north, 60, true, 0, out _), "Reject crossing tangent runs");
            Check(PrototypeLoops.TrySolve(new LanePose(0, 0, 10, 1, 0, .002),
                new LanePose(-40, 40, 20, 0, -1, -.003), 80, true, 0, out var curved), "Curved approaches");
            Near("loop curvature at A", curved.At(0).Curvature, .002);
            Near("loop curvature at B", curved.At(curved.Length).Curvature, -.003);
            Console.WriteLine("200 fixed-end loops, radius bounds, curved contacts and crossing rejection passed.");
        }

        private static void CheckFailures()
        {
            var a = new LanePose(0, 0, 0, 1, 0);
            var b = new LanePose(200, 0, 0, 1, 0);
            Check(!ConnectSolver.TrySolve(a, a, out _), "Coincident endpoints");
            Check(!ConnectSolver.TrySolve(a, new LanePose(10, 0, 0, 0, 0), out _), "Zero heading");
            Check(!ConnectSolver.TrySolve(a, new LanePose(200, 0, double.NaN, 1, 0), out _), "Non-finite height");
            Check(!ConnectSolver.TrySolve(a, b, out _, entryGrade: double.PositiveInfinity), "Non-finite grade");
            Check(!ConnectSolver.TrySolve(a, b, out _, bend: double.NaN), "Non-finite bend");
            Check(ConnectSolver.TrySolve(a, new LanePose(19, 0, 0, 1, 0), out var shortPath) &&
                !NativeFit.TryFit(shortPath, out _), "Reject undersized native segments");
            Check(ConnectSolver.TrySolve(a, new LanePose(32, 0, 0, 1, 0), out var steep, entryGrade: 10) &&
                !NativeFit.TryFit(steep, out var fit) && fit == null, "Reject excessive fit error without partial output");
        }

        private static void CheckInterchanges(JsonElement fixtures)
        {
            var fixedCase = fixtures.GetProperty("loop-fixed");
            var a = Anchor(fixedCase.GetProperty("A"), 0);
            var b = Anchor(fixedCase.GetProperty("B"), 8);
            foreach (string name in new[] { "loop-15", "loop-40", "loop-eased" })
            {
                var fixture = fixtures.GetProperty(name);
                var target = fixture.GetProperty("layout");
                double r = target.Number("radius");
                bool eased = name == "loop-eased";
                Check(PrototypeLoops.TryLimits(a, b, true, r, 80, 80, out var fit, eased), "Sliding layout");
                Near("A slide", fit.ShiftA, target.Number("shiftA"));
                Near("B slide", fit.ShiftB, target.Number("shiftB"));
                // The archived prototype reports whole metres with a 15 m
                // slider floor. The live solver accepts continuous radii.
                Near("sliding limit", Math.Max(15, Math.Ceiling(fit.Minimum)), target.Number("minRadius"));
                Near("fixed limit", Math.Ceiling(fit.FixedMinimum), target.Number("fixed"));
                Check(PrototypeLoops.TryLimits(a, b, true, r, fit.ShiftA - .1, 80, out var limited, eased)
                    && limited.Minimum > r, "Do not overrun the available straight");
            }
            var origin = new LanePose(0, 0, 0, 1, 0);
            foreach (bool right in new[] { false, true })
            foreach (bool eased in new[] { false, true })
            foreach (int stagger in new[] { -60, 0, 25 })
            {
                var far = new LanePose(220, stagger, 5, 1, 0);
                Check(PrototypeLoops.TrySolve(origin, far, 51, right, 1, out var back, eased)
                    && back.Eased == eased && back.Pieces.Count == 9, "Parallel same-direction loop");
                if (!eased) Check(NativeFit.TryFit(back, out _), "Native return loop");
                Check(PrototypeLoops.TrySolve(origin, far, 85, right, 0, out _, eased), "Wide return fits fixed ends");
                const double wide = 140;
                Check(PrototypeLoops.TryLimits(origin, far, right, wide, 0, 0, out var fixedEnds, eased, halfWidth: 8) &&
                    fixedEnds.Maximum < wide, "Return with fixed ends is too wide");
                Check(PrototypeLoops.TryLimits(origin, far, right, wide, 6, 84, out var slide, eased, halfWidth: 8) &&
                    slide.Maximum >= wide && slide.ShiftA == 6 && slide.ShiftB > 6 && slide.ShiftB < 84,
                    "Distribute a parallel slide within the two available straights");
                var movedA = new LanePose(-slide.ShiftA, 0, 0, 1, 0);
                var movedB = new LanePose(far.X + slide.ShiftB, far.Y, far.Z, 1, 0);
                Check(PrototypeLoops.TrySolve(movedA, movedB, wide, right, 0, out _, eased), "Build moved return");
                Check(PrototypeLoops.TryLimits(origin, far, right, wide, 6, slide.ShiftB - .01, out var shortRun, eased, halfWidth: 8) &&
                    shortRun.Maximum < wide && shortRun.ShiftA == 0 && shortRun.ShiftB == 0,
                    "Unbuildable return cannot move the roads");
            }
            var entry = new LanePose(0, 0, 0, 1, 0, .002, .00005);
            var exit = new LanePose(200, 60, 0, 1, 0, -.003, -.00004);
            Check(ConnectSolver.TrySolve(entry, exit, out var path3, eased: true), "G3 curved parents");
            Near("G3 start rate", path3.At(0).CurvatureRate, entry.CurvatureRate);
            Near("G3 end rate", path3.At(path3.Length).CurvatureRate, exit.CurvatureRate);
            for (int n = 1; n < path3.Pieces.Count; n++)
                Near("G3 internal rate", path3.Pieces[n - 1].RateAt(1), path3.Pieces[n].RateAt(0));
            Check(NativeFit.TryFit(path3, out _, 10), "G3 native fit");
            Console.WriteLine("Prototype parallel returns, bounded slide and G3 rate checks passed.");
        }

        // Reproduce tests/loop-study.cjs on the frozen reference solver.
        // These are alignment checks. Road widths, nodes and routing have their
        // own limits, so a passing curve need not be buildable at every radius.
        private static void CheckTightLoopSweep()
        {
            using var project = Load("loop-40");
            var roads = project.RootElement.GetProperty("roads");
            var exit = roads[0].GetProperty("points")[2];
            var entry = roads[1].GetProperty("points")[0];
            const double lane = 4.1;
            int count = 0;
            double radialError = 0, centreStep = 0;
            double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
            foreach (bool eased in new[] { false, true })
            for (int i = 1; i <= 3; ++i)
            for (int j = 1; j <= 2; ++j)
            foreach (double ratio in new[] { .1, .39, .75, 1.25 })
            {
                var a = new LanePose(exit.Number("x"), exit.Number("y") + (i - 2) * lane, 0, 1, 0);
                var b = new LanePose(entry.Number("x") + (j - 1.5) * lane, entry.Number("y"), 8, 0, -1);
                double cx = 0, cy = 0;
                for (int r = 15; r <= 150; ++r)
                {
                    string label = $"A{i} to B{j}, R{r}, spiral {ratio}, eased {eased}";
                    Check(PrototypeLoops.TryLimits(a, b, true, r, 400, 400, out var limits, eased, ratio) &&
                        limits.Kind == LoopKind.Direct && limits.Minimum <= r && limits.Maximum >= r, label);
                    var from = new LanePose(a.X - limits.ShiftA, a.Y, a.Z, 1, 0);
                    var to = new LanePose(b.X, b.Y - limits.ShiftB, b.Z, 0, -1);
                    Check(PrototypeLoops.TrySolve(from, to, r, true, 3, out var path, eased, ratio), label);
                    Check(path.Eased == eased && path.Pieces.All(p => p.Start >= 0 && p.End >= 0) &&
                        path.Pieces.Count(p => p.Start != p.End) == 2, label + " transitions");
                    var circle = path.Pieces.Single(p => p.Start == p.End && p.Start > 0);
                    Check(Math.Abs(circle.Start - 1.0 / r) < 1e-9 &&
                        Math.Abs(circle.Length / r - 1.5 * Math.PI + ratio) < 1e-8, label + " circle");
                    int samples = 0;
                    foreach (var p in path.Points)
                    {
                        if (Math.Abs(p.Curvature - circle.Start) > 1e-12) continue;
                        if (samples++ == 0)
                        {
                            double x = p.X - r * p.Ty, y = p.Y + r * p.Tx;
                            if (r > 15) centreStep = Math.Max(centreStep, Distance(x - cx, y - cy));
                            cx = x;
                            cy = y;
                        }
                        radialError = Math.Max(radialError, Math.Abs(Distance(p.X - cx, p.Y - cy) - r));
                    }
                    Check(samples > 2 && radialError < 1e-8 && centreStep < 1.55, label + " arc continuity");
                    ++count;
                }
            }
            Check(count == 6528, "Incomplete tight-loop grid");
            Console.WriteLine($"{count} tight loops passed. Maximum radial error {radialError:E2} m, " +
                $"maximum centre movement per metre of radius {centreStep:F6} m.");
        }

        private static void CheckTrimmedNodes()
        {
            var start = new LanePose(3500, 2670, 460, 1, 0);
            var end = new LanePose(3700, 2610, 460, 1, 0);
            bool Clear(LanePose p) => Math.Pow(p.X - start.X, 2) + Math.Pow(p.Y - start.Y, 2) >= 16 &&
                Math.Pow(p.X - end.X, 2) + Math.Pow(p.Y - end.Y, 2) >= 16;
            Check(PrototypeLoops.TryLimits(start, end, true, 140, 64, 64, out var limits, halfWidth: 12), "Parallel shift");
            var a = new LanePose(start.X - limits.ShiftA, start.Y, 460, 1, 0);
            var b = new LanePose(end.X + limits.ShiftB, end.Y, 460, 1, 0);
            Check(PrototypeLoops.TrySolve(a, b, 140, true, 0, out var path), "Shifted return");
            Check(NativeFit.TryFit(path, out var fit, 5, Clear), "Refit around decommissioned nodes");
            foreach (var c in fit.Segments) Check(Clear(c.At(0)) && Clear(c.At(1)), "Snap hazard at old end");
            Check(!NativeFit.TryFit(path, out _, 5, _ => false), "No room for nodes on 600 m return");
            Console.WriteLine("Internal nodes clear both previous road ends on the 140 m sliding return.");
        }

        private static void CheckLoopEndClearance()
        {
            // The practice loop's 85 m radius leaves a 7.98 m tangent,
            // just inside the overlapping 4 m ends of two one-lane roads.
            // Check fractional radii on both sides of that coincidence.
            int count = 0;
            foreach (int side in new[] { 1, -1 })
            {
                var a = new LanePose(3350, -2350, 315, 1, 0);
                var b = new LanePose(3289, -2350 + 61 * side, 315, 0, -side);
                bool Clear(LanePose p) =>
                    Math.Pow(p.X - a.X, 2) + Math.Pow(p.Y - a.Y, 2) > 8.1 * 8.1 &&
                    Math.Pow(p.X - b.X, 2) + Math.Pow(p.Y - b.Y, 2) > 8.1 * 8.1;
                for (double radius = 76; radius <= 120; radius += .25)
                {
                    Check(PrototypeLoops.TrySolve(a, b, radius, side > 0, 0, out var path, false, .39),
                        $"Fixed loop radius {radius}");
                    Near("Manual radius", 1 / path.Pieces.Max(piece => Math.Abs(piece.Start)), radius);
                    Check(NativeFit.TryFit(path, out var fit, 5, Clear) || NativeFit.TryFit(path, out fit, 3, Clear),
                        $"Loop fit at {radius} m");
                    CheckControl(fit.Segments[0].A, fit.Segments[0].B, a, 0, 1);
                    CheckControl(fit.Segments[^1].D, fit.Segments[^1].C, b, 0, -1);
                    foreach (var part in fit.Segments.Skip(1))
                        Check(Clear(part.At(0)), $"Internal node too close to a road end at {radius} m");
                    Check(fit.MaxPositionError < .01 && fit.MaxHeightError < .001 &&
                        fit.MaxHeadingError < .06 * Math.PI / 180 && fit.MaxCurvatureError <= .0004,
                        $"Inaccurate loop fit at {radius} m");
                    ++count;
                }
            }
            Console.WriteLine($"{count} fixed loops at 76–120 m in quarter-metre steps clear both road ends.");
        }

        private static void CheckRampNodes()
        {
            // The first and last internal nodes of an unconstrained eased
            // loop used to land inside the 16 m wide through roads.
            double angle = Math.PI / 10, cos = Math.Cos(angle), sin = Math.Sin(angle);
            foreach (int side in new[] { -1, 1 })
            {
                var a = new LanePose(60, -60 * side, 0, 1, 0);
                var b = new LanePose(-60, 60 * side, 0, 0, -side);
                Check(PrototypeLoops.TryLimits(a, b, side > 0, 127, 29.6, 29.6, out var limits, true,
                    turnA: side * angle, turnB: -side * angle), "Eased exit bounds");
                var start = new LanePose(a.X - limits.ShiftA * cos, a.Y + side * limits.ShiftA * sin, 0, 1, 0);
                var end = new LanePose(b.X + limits.ShiftB * sin, b.Y - side * limits.ShiftB * cos, 0, 0, -side);
                Check(PrototypeLoops.TrySolve(start, end, 127, side > 0, 0, out var path, true), "Eased sliding turn");
                bool Free(double along, double across) =>
                    Math.Pow(Math.Max(0, Math.Abs(along) - 68), 2) + across * across >= 12.1 * 12.1;
                bool Allow(LanePose p)
                {
                    double u = p.X - a.X, v = side * (p.Y - a.Y);
                    if (!Free(u * cos - v * sin, u * sin + v * cos)) return false;
                    u = p.X - b.X;
                    v = side * (p.Y - b.Y);
                    return Free(u * sin - v * cos, u * cos + v * sin);
                }
                Check(NativeFit.TryFit(path, out var fit, 5, Allow), "Clear the through highways");
                Near("A stays fixed in x", fit.Segments[0].A.X, start.X);
                Near("A stays fixed in y", fit.Segments[0].A.Y, start.Y);
                Near("B stays fixed in x", fit.Segments[^1].D.X, end.X);
                Near("B stays fixed in y", fit.Segments[^1].D.Y, end.Y);
                foreach (var part in fit.Segments.Skip(1)) Check(Allow(part.At(0)), "A ramp node could snap");
                Check(fit.MaxPositionError < .01, "Eased loop within 1 cm after partition");
            }
            Console.WriteLine("Eased loops clear both mainlines with unchanged contacts on both turn sides.");
        }

        private static void CheckRampFits()
        {
            LanePose Axis(double x) => new LanePose(x, 0, 0, 1, 0);
            var a = Axis(0);
            int sliding = 0;
            foreach (int side in new[] { -1, 1 })
            {
                var b = new LanePose(-120, side * 120, 0, 0, -side);
                double angle = side * Math.PI / 10;
                foreach (double radius in new[] { 93, 94, 110, 127, 148, 150 })
                {
                    Check(PrototypeLoops.TryLimits(a, b, side > 0, radius, 35, 35, out var limits,
                        turnA: angle, turnB: -angle), "Angled slide bounds");
                    Near("Angled slide minimum", Math.Ceiling(limits.Minimum), 94);
                    Near("Fixed counterpart", Math.Ceiling(limits.FixedMinimum), 148);
                    double x = limits.ShiftA, y = limits.ShiftB;
                    Near("Symmetric ramp shifts", x, y);
                    Check(x >= 0 && x <= 35 && (x == 0) == (radius < 94 || radius >= 148), "Bounded slide");
                    var first = new LanePose(-x * Math.Cos(angle), x * Math.Sin(angle), 0, 1, 0);
                    var last = new LanePose(b.X + y * Math.Sin(angle) * side, b.Y - y * Math.Cos(angle) * side,
                        0, 0, -side);
                    Check(PrototypeLoops.TrySolve(first, last, radius, side > 0, 0, out _) == (radius >= 94),
                        "Slider follows the highway rather than the ramp");
                    ++sliding;
                }
                foreach (int offset in new[] { 17, 19, 21, 23 })
                foreach (bool level in new[] { true, false })
                {
                    Check(PrototypeFork.TrySplit(Axis, 0, offset * side, 148, 9, 108, 89, side * 4, level,
                        out var ramp, out var mark, throat: 48), "Split with a native junction");
                    var parallel = ramp.At(mark - 22);
                    Near("Parallel clearance", parallel.Y, side * offset);
                    Near("Parallel heading", parallel.Tx, 1);
                    Near("Parallel curvature", parallel.Curvature, 0);
                    Near("Split exit grade", ramp.ExitGrade, level ? 0 : side * 4);
                    Check(NativeFit.TryFit(ramp, out var fit, 6) && fit.Segments[0].End > 48,
                        "Room for a real gore at the first node");
                }
            }
            Check(ConnectSolver.TrySolve(a, new LanePose(200, -60, 0, 1, 0), out var g3, eased: true) &&
                NativeFit.TryFit(g3, out var easedFit, 10) && easedFit.Segments.Count <= 6 &&
                easedFit.Segments.All(q => q.End - q.Start > 20), "No redundant short eased junctions");
            Console.WriteLine($"{sliding} oblique slides, 16 split profiles and six-section G3 fit passed.");
        }

        private static void CheckAlignment(string name, JsonElement expected)
        {
            using var project = Load(name);
            var roads = project.RootElement.GetProperty("roads").EnumerateArray();
            var source = roads.Single(r => r.Number("id") == 1);
            var pts = source.GetProperty("points").EnumerateArray()
                .Select(k => new LanePose(k.Number("x"), k.Number("y"), source.Number("z"), 1, 0)).ToList();
            Check(ThroughSolver.TrySolve(pts, out var path, grade: source.Number("grade")), name + " parent fit");
            int checkedStations = 0;
            maxError = 0;
            void Samples(ConnectPath curve, string key)
            {
                foreach (var s in expected.GetProperty(key).EnumerateArray())
                {
                    double d = s.Number("d");
                    var p = name == "through" ? curve.At(d) : PrototypeFork.Sample(curve, d);
                    string label = name + " " + key + " at " + d.ToString("F2");
                    Near(label + " x", p.X, s.Number("x"));
                    Near(label + " y", p.Y, s.Number("y"));
                    Near(label + " tx", p.Tx, s.Number("tx"));
                    Near(label + " ty", p.Ty, s.Number("ty"));
                    Near(label + " k", p.Curvature, s.Number("curvature"));
                    if (key == "samples") Near(label + " height", p.Z, s.Number("z"));
                    ++checkedStations;
                }
                Near(name + " length", curve.Length, expected.GetProperty(key)[32].Number("d"));
            }
            if (name != "through")
            {
                var settings = roads.Single(r => r.Number("id") == project.RootElement.Number("sel"));
                var parent = path;
                double start = parent.Length * settings.Number("t");
                LanePose Axis(double d) => PrototypeFork.Along(parent, start + d);
                double run = settings.Number("run"), gap = settings.Number("gap"), grade = settings.Number("grade");
                const double laneWidth = 4.1, verge = 1.1, median = 3;
                double half = source.Number("lanes") * laneWidth + 2 * verge + median / 2;
                if (name == "divide")
                {
                    double first = (half - median / 2) / 2 + median / 2;
                    foreach (int side in new[] { -1, 1 })
                    {
                        Check(PrototypeFork.TryCarriageway(Axis, side, first, first + gap / 2, run, parent.Length - start,
                            grade, out path), name + " " + side);
                        if (side == -1) Samples(path, "leftSamples");
                    }
                }
                else
                {
                    double first = half - verge - laneWidth / 2;
                    Check(PrototypeFork.TrySplit(Axis, first, first + gap + 2 * verge, run, gap, settings.Number("forward"),
                        settings.Number("out"), grade, settings.GetProperty("level").GetBoolean(), out path, out var mark), name);
                    Near(name + " parallel run", mark, expected.Number("mark"));
                    Near(name + " level exit", path.GradeAt(path.Length), 0);
                }
            }
            Samples(path, "samples");
            var pieces = expected.GetProperty("pieces");
            Check(path.Pieces.Count == pieces.GetArrayLength(), name + " pieces");
            for (int i = 0; i < path.Pieces.Count; i++)
            {
                Near(name + " transition length", path.Pieces[i].Length, pieces[i].Number("length"));
                Near(name + " transition start", path.Pieces[i].Start, pieces[i].Number("start"));
                Near(name + " transition end", path.Pieces[i].End, pieces[i].Number("end"));
            }
            Console.WriteLine($"{name,-14} {path.Length,13:F9} m, {checkedStations} stations passed, max error {maxError:E2}");
        }
    }
}
