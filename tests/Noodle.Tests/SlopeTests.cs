using System;
using System.Linq;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class SlopeTests
    {
        public static void Run()
        {
            int checks = 0;
            void Near(double n, double expected)
            {
                if (!(Abs(n - expected) < 1e-7)) throw new Exception($"Grade profile {n} != {expected}");
                ++checks;
            }
            // Height-only survey of two existing straight edges with a
            // turn at their node. A gap is never a valid survey.
            LanePose Pt(double a, double b, double h) => new LanePose(a, b, h, 1, 0);
            var corner = new[] {
                new[] { Pt(0, 0, 0), Pt(10, 0, 0), Pt(20, 0, 2), Pt(30, 0, 2) },
                new[] { Pt(30, 0, 2), Pt(38, 6, 2), Pt(46, 12, 0), Pt(54, 18, 0) }
            };
            if (!ConnectPath.TrySurvey(corner, out var survey) || ConnectPath.TryFromBeziers(corner, out _))
                throw new Exception("Existing corner treated as a new join");
            Near(survey.Length, 60);
            Near(survey.CornerStations.Count, 1);
            Near(survey.CornerStations[0], 30);
            Near(survey.EntryGrade, 0);
            Near(survey.GradeAt(15), 10);
            Near(survey.GradeAt(30), 0);
            Near(survey.GradeAt(45), -10);
            Near(survey.ExitGrade, 0);
            Near(survey.At(30).X, 30);
            Near(survey.At(30).Y, 0);
            Near(survey.At(30).Z, 2);
            var plotted = survey.SampleGrades(3);
            Near(plotted.Grades.Min(), -10);
            Near(plotted.Grades.Max(), 10);
            Near(plotted.Distances[Array.IndexOf(plotted.Grades, plotted.Grades.Min())], 45);
            Near(plotted.Distances[Array.IndexOf(plotted.Grades, plotted.Grades.Max())], 15);
            // A discontinuity at the exact same distance must be drawn in
            // travel order, even when the maximum precedes the minimum.
            foreach (int sign in new[] { -1, 1 })
            {
                var jump = new[] {
                    new[] { Pt(0, 0, 0), Pt(10, 0, 0), Pt(20, 0, 0), Pt(30, 0, sign) },
                    new[] { Pt(30, 0, sign), Pt(40, 0, 0), Pt(50, 0, 0), Pt(60, 0, 0) }
                };
                if (!ConnectPath.TrySurvey(jump, out var step)) throw new Exception("Missing survey join");
                foreach (int count in new[] { 3, 64 })
                {
                    var profile = step.SampleGrades(count);
                    int i = Array.FindIndex(profile.Distances, d => Abs(d - 30) < 1e-8);
                    Near(profile.Grades[i], sign * 10);
                    Near(profile.Grades[i + 1], -sign * 10);
                    Near(profile.Distances[i + 1], 30);
                }
            }
            if (!ConnectSolver.TrySolve(Pt(0, 0, 0), Pt(100, 0, 0), out var line, straight: true))
                throw new Exception("No straight grade fixture");
            var hill = VerticalCurve.Terrain(new[] { 0d, 5, 5.1, 5.2, line.Length },
                new[] { 0d, 0, .006, 0, 0 }, false);
            var peaks = line.WithVertical(hill).SampleGrades(64);
            Near(peaks.Grades.Max(), 12);
            Near(peaks.Grades.Min(), -12);
            Near(peaks.Distances[Array.IndexOf(peaks.Grades, peaks.Grades.Max())], 5.05);
            Near(peaks.Distances[Array.IndexOf(peaks.Grades, peaks.Grades.Min())], 5.15);
            foreach (int sign in new[] { -1, 1 })
            {
                var climb = line.WithVertical(VerticalCurve.Between(0, 4 * sign, line.Length, sign, 2 * sign));
                var g = climb.SampleGrades(64).Grades;
                Near(sign > 0 ? g.Min() : g.Max(), sign);
                Near(sign > 0 ? g.Max() : g.Min(), climb.GradeAt(50));
            }
            Console.WriteLine("PASS signed grade range, narrow terrain peak and both measured cubic extrema");
            foreach (var gap in new[] { Pt(31, 0, 2), Pt(30, 0, 3) })
            {
                corner[1][0] = gap;
                if (ConnectPath.TrySurvey(corner, out _)) throw new Exception("Survey accepted a gap");
            }
            // A physical join can have a median offset. The survey station
            // advances along each pavement, never across the lateral seam.
            var offset = new[] {
                new[] { Pt(0, 0, 1), Pt(10, 0, 1), Pt(20, 0, 2), Pt(30, 0, 2) },
                new[] { Pt(30, 3, 2), Pt(40, 3, 2), Pt(50, 3, 1), Pt(60, 3, 1) }
            };
            if (ConnectPath.TrySurvey(offset, out _) || !ConnectPath.TrySurveyConnected(offset, out var joined) ||
                ConnectPath.TrySurveyConnected(corner, out _)) throw new Exception("Wrong network survey seam");
            Near(joined.Length, 60);
            Near(joined.At(30.1).Y, 3);
            Near(joined.At(30.1).X, 30.1);
            Near(joined.GradeAt(45), -5);
            // The survey used to veto an otherwise valid horizontal drag
            // if the next physical mouth differed by more than one cm.
            foreach (double difference in new[] { -.35, .011, 1.25 })
            {
                var adjacent = new[] { offset[0], new[] { Pt(30, 3, 2 + difference), Pt(40, 3, 2 + difference),
                    Pt(50, 3, 1 + difference), Pt(60, 3, 1 + difference) } };
                if (ConnectPath.TrySurveyConnected(adjacent, out _)) throw new Exception("Height check for new geometry lost");
                var graph = ConnectPath.ExistingProfile(adjacent) ?? throw new Exception("Offset join lost the Move graph");
                Near(graph.Length, 60);
                Near(graph.At(30).Z, 2);
                Near(graph.At(45).Z, 1.5 + difference);
                Near(graph.GradeAt(45), -5);
            }
            var longRun = Enumerable.Range(0, 128).Select(i => new[] { Pt(300*i, 0, 0), Pt(300*i+100, 0, 0),
                Pt(300*i+200, 0, 0), Pt(300*i+300, 0, 0) }).ToArray();
            var longGraph = ConnectPath.ExistingProfile(longRun);
            if (longGraph == null || longGraph.Points.Count >= 65536) throw new Exception("Unbounded Move samples");
            Near(longGraph.Length, 38400);

            // Extra points must stay on their own side of a junction or
            // type boundary. This also checks that Slide still moves them.
            double[] marked = { 0, 35, 90, 130, 165, 240, 280, 310 };
            var redistribute = new SlopeProfile(marked, 0, 6, 0, 0, ease: 48);
            var movedNodes = SlopeStations.Fit(marked, redistribute, fixedNodes: new[] { 2, 4 });
            Near(movedNodes[1], 48);
            Near(movedNodes[2], 90);
            Near(movedNodes[3], 130);
            Near(movedNodes[4], 165);
            Near(movedNodes[6], 262);
            var keepAll = SlopeStations.Fit(marked, redistribute, fixedNodes: new[] { 1, 2, 3, 4, 5, 6 });
            for (int i = 0; i < marked.Length; ++i) Near(keepAll[i], marked[i]);
            // An automatic rise or fall can level at the junction. An
            // explicitly positioned crest still gets its own node.
            double[] road = { 0, 45, 100, 160, 200 };
            foreach (bool reverse in new[] { false, true })
            {
                var automatic = new SlopeProfile(road, 0, 0, 0, 0, SlopeShape.End, 0, false,
                    reverse ? -5 : 5, reverse, limit: 4.9, junctions: new[] { 100d });
                Near(automatic.LevelStart, 100);
                Near(automatic.Rise, reverse ? -4.9 : 4.9);
                var adjusted = SlopeStations.Fit(road, automatic, fixedNodes: new[] { 2 });
                Near(adjusted[1], 45);
                Near(adjusted[3], 160);
            }
            var manual = new SlopeProfile(new[] { 0d, 98, 100, 160, 200 }, 0, 0, 0, 0,
                SlopeShape.Crest, 0, true, 4.9, peak: 1);
            Near(SlopeStations.Fit(road, manual, fixedNodes: new[] { 2 })[1], 98);
            // Change reuses nodes within each uninterrupted run. Keep maps
            // the two controls back to real nodes, even near either end.
            double[] single = { 0, 100 };
            var deckProfile = new SlopeProfile(new[] { 0d, 25, 60, 100 }, 0, 0, 0, 0,
                SlopeShape.Crest, value: 2, peak: 1, plateauEnd: 2);
            var inserted = SlopeStations.Change(single, deckProfile, null, out var ids);
            Near(inserted.Length, 4);
            Near(inserted[1], 25); Near(inserted[2], 60);
            Near(ids[0], 0); Near(ids[1], 3);
            var withPin = SlopeStations.Change(new[] { 0d, 40, 80, 100 }, deckProfile, new[] { 1 }, out ids);
            Near(withPin.Length, 5); Near(withPin[ids[1]], 40); Near(withPin[ids[2]], 60);
            Near(withPin[1], 25); Near(withPin[ids[3]], 100);
            var shifted = SlopeStations.Change(new[] { 0d, 30, 75, 100 }, deckProfile, null, out ids);
            Near(shifted.Length, 4); Near(shifted[ids[1]], 25); Near(shifted[ids[2]], 60);
            // At 20%, a 125 m climb has easing points at 25 and 100 m.
            // Taking either with only one spare node leaves a 100 m span
            // that Parallel would have to split. Keep the lane change at 180.
            foreach (double peak in new[] { 125d, 235d })
            {
                var profile = new SlopeProfile(new[] { 0d, peak, 360 }, 0, 0, 0, 0,
                    SlopeShape.Crest, value: 1.25, peak: 1);
                var placed = SlopeStations.Change(new[] { 0d, 60, 120, 180, 240, 300, 360 },
                    profile, new[] { 3 }, out ids);
                Near(placed.Length, 7);
                Near(placed[ids[3]], 180);
                Near(placed[peak == 125 ? 2 : 4], peak);
                for (int i = 1; i < placed.Length; ++i)
                    if (placed[i] - placed[i - 1] > NativeFit.MaxLength)
                        throw new Exception("An optional easing point left an overlong span");
            }
            var snapped = SlopeStations.SnapLevel(road, 53, 145);
            Near(snapped.Start, 45); Near(snapped.End, 160);
            snapped = SlopeStations.SnapLevel(road, 151, 165);
            Near(snapped.Start, 100); Near(snapped.End, 160);
            snapped = SlopeStations.SnapLevel(new[] { 0d, 50, 100 }, 35, 65);
            Near(snapped.Start, 50); Near(snapped.End, 50);
            // A level or evenly graded road does not need extra easing cuts.
            var flat = new SlopeProfile(new[] { 0d, 34, 68 }, 0, 0, 0, 0);
            Near(SlopeStations.EasingPoints(flat).Count(), 0);
            var hundred = new[] { 0d, 100 };
            var defaults = new SlopeProfile(hundred, 0, 8, 0, 0);
            Near(defaults.Grade, 10);
            Near(defaults.GradeAt(10), 5);
            Near(defaults.GradeAt(90), 5);
            Near(defaults.Height(20), 1);
            Near(defaults.Height(80), 7);
            foreach (var (into, away) in new[] { (10d, 35d), (65, 15), (0, 15), (20, 0), (40, 60),
                                                (0, 100), (100, 0), (0, 0), (3.7, 96.3) })
            {
                // Approach and departure parabolas integrate their mean grades.
                double rise = .01 * (8 * (100 - into - away) + 5 * into + 3 * away);
                var fixedEnds = new SlopeProfile(hundred, 0, rise, 2, -2, easeIn: into, easeOut: away);
                var freeA = new SlopeProfile(hundred, 0, 0, 2, -2, SlopeShape.End,
                    byHeight: false, value: 8, fromEnd: true, easeIn: into, easeOut: away);
                Near(fixedEnds.Grade, 8);
                Near(fixedEnds.End, rise);
                Near(freeA.Rise, rise);
                Near(freeA.Start, rise);
                Near(freeA.End, 0);
                Near(fixedEnds.GradeAt(into), 8);
                Near(fixedEnds.Height(into), .05 * into);
                Near(fixedEnds.Height(100 - away), rise - .03 * away);
                if (into > 0) Near(fixedEnds.GradeAt(into / 2), 5);
                if (away > 0) Near(fixedEnds.GradeAt(100 - away / 2), 3);
                for (int i = 0; i <= 100; ++i)
                {
                    Near(freeA.Height(100 - i), fixedEnds.Height(i));
                    Near(freeA.GradeAt(100 - i), -fixedEnds.GradeAt(i));
                }
                foreach (double at in SlopeStations.EasingPoints(fixedEnds))
                    if (!(at > 0 && at < 100)) throw new Exception("Easing created an endpoint twice");
            }
            foreach (int sign in new[] { -1, 1 })
            {
                // 100 m approach, 40 m level, 200 m return. The 35% end
                // of each parabola faces the level part on both sides.
                var top = new SlopeProfile(new[] { 0d, 100, 140, 340 }, 0, 0, 0, 0, SlopeShape.Crest,
                    peak: 1, plateauEnd: 2, value: sign * 7.75, easeIn: 10, easeOut: 35);
                Near(top.Grade, sign * 10);
                Near(top.ReturnGrade, -sign * 5);
                Near(top.GradeAt(5), sign * 5);
                Near(top.GradeAt(82.5), sign * 5);
                Near(top.GradeAt(120), 0);
                Near(top.GradeAt(175), -sign * 2.5);
                Near(top.GradeAt(330), -sign * 2.5);
                foreach (double at in new[] { 10d, 65, 210, 320 })
                    Near(SlopeStations.EasingPoints(top).Min(x => Abs(at - x)), 0);
                var capped = new SlopeProfile(new[] { 0d, 150, 190, 340 }, 0, 0, 0, 0, SlopeShape.Crest,
                    peak: 1, plateauEnd: 2, byHeight: false, value: sign * 10, limit: 7.75, easeIn: 10, easeOut: 35);
                Near(capped.LevelStart, 100);
                Near(capped.LevelEnd, 140);
                for (int i = 0; i <= 340; i++) Near(capped.Height(i), top.Height(i));
            }
            var dense = Enumerable.Range(0, 12).Select(i => Enumerable.Range(0, 4)
                .Select(j => Pt(i * 12 + j * 4, 0, (i * 12 + j * 4) * .02)).ToArray()).ToArray();
            var combined = SpanReduction.Reduce(dense, null, out var map);
            Near(combined.Length, 2);
            Near(combined[0][3].X, 72);
            Near(combined[1][3].Z, 144 * .02);
            Near(map[0], 0); Near(map[6], 1); Near(map[12], 2);
            Near(map.Count(v => v < 0), 10);
            combined = SpanReduction.Reduce(dense, i => i == 2 || i == 10, out map);
            Near(combined.Length, 3); Near(map[2], 1); Near(map[10], 2);
            Near(combined[0][3].X, 24); Near(combined[1][3].X, 120);
            Near(SpanReduction.Reduce(corner, null, out _).Length, 2);
            var splitCrest = new[] {
                new[] { Pt(0, 0, 0), Pt(10, 0, 0), Pt(20, 0, 2), Pt(30, 0, 2) },
                new[] { Pt(30, 0, 2), Pt(40, 0, 2), Pt(50, 0, 0), Pt(60, 0, 0) }
            };
            Near(SpanReduction.Reduce(splitCrest, null, out _).Length, 2);
            Console.WriteLine("PASS dense road reduction, even spacing, protected nodes, corner and crest");
            Console.WriteLine("PASS single-section crest, level run, pinned split, reuse and snap back");
            Console.WriteLine("PASS offset mouths, grade stations and sliding on either side of fixed junctions");
            double[] x = { 0, 35, 80, 150, 225, 320, 430 };
            foreach (double e in new[] { 0d, 13, 40, 1000 })
            foreach (double entry in new[] { 0d, -4, 2 })
            foreach (double exit in new[] { -2d, 0, 5 })
            foreach (double delta in new[] { -12.5, 0, 8.75 })
            {
                double z = 461;
                var p = new SlopeProfile(x, z, z + delta, entry, exit, ease: e);
                Near(p.Start, z); Near(p.End, z + delta);
                Near(p.Ease, Min(e, 215));
                Near(p.GradeAt(0), e == 0 ? 100 * delta / 430 : entry);
                Near(p.GradeAt(430), e == 0 ? 100 * delta / 430 : exit);
                var q = new SlopeProfile(x, z, z, entry, exit, SlopeShape.End, e, false, p.Grade);
                var r = new SlopeProfile(x, z + delta, z, -exit, -entry, SlopeShape.End, e, true, delta, true);
                Near(p.OutboundGrade, p.Grade); Near(r.OutboundGrade, -r.Grade);
                Near(r.ReturnGrade, r.GradeAt(215));
                foreach (double d in x) { Near(q.Height(d), p.Height(d)); Near(r.Height(430 - d), p.Height(d)); }
                var c = new SlopeProfile(x, z, z + 2, entry, exit, SlopeShape.Crest, e, true, delta, false, 3, 4);
                Near(c.Start, z); Near(c.End, z + 2);
                Near(c.OutboundGrade, c.GradeAt(75));
                Near(c.ReturnGrade, c.GradeAt((225 + 430) * .5));
                Near(c.Height(150), z + delta); Near(c.Height(225), z + delta);
                Near(c.Height(200), z + delta); Near(c.GradeAt(200), 0);
                Near(c.GradeAt(150), 0); Near(c.GradeAt(225, false), 0);
                if (e > 0) { Near(c.GradeAt(150, false), 0); Near(c.GradeAt(225), 0); }
                var twin = new SlopeProfile(x, z, z + 2, entry, exit, SlopeShape.Crest, e, false, c.Grade, false, 3, 4);
                foreach (double d in x) Near(twin.Height(d), c.Height(d));
                if (p.Ease > 0)
                {
                    Near(p.GradeAt(.5 * p.Ease), .5 * (entry + p.Grade));
                    Near(p.Height(p.Ease), z + .005 * p.Ease * (entry + p.Grade));
                }
            }
            double[] stations = { 0, 74, 192, 264, 350, 440, 560, 640, 715, 790, 860, 940, 1000 };
            foreach (double grade in new[] { 3d, -3d })
            foreach (double? ease in new double?[] { null, 0, 30, 500 })
            foreach (bool holdB in new[] { false, true })
            {
                var free = new SlopeProfile(stations, 72, 72, 0, 0, SlopeShape.End, ease,
                    false, grade, holdB, limit: 8.75);
                if (!free.Limited) throw new Exception("Missed level run");
                Near(free.Grade, grade);
                Near(free.OutboundGrade, holdB ? -grade : grade);
                Near(free.LevelStart, 875 / 3d + free.Ease);
                Near(free.Rise, Sign(grade) * 8.75);
                Near(free.Height(holdB ? 1 : 999), 72 + free.Rise);
                Near(free.GradeAt(holdB ? 1 : 999), 0);
                Near(free.Height(holdB ? 1000 : 0), 72);
                var moved = SlopeStations.Fit(stations, free);
                if (Array.IndexOf(moved, holdB ? 1000 - free.LevelStart : free.LevelStart) < 0)
                    throw new Exception("Missed exact limit station");
                var shortRun = new SlopeProfile(x, 72, 72, 0, 0, SlopeShape.End, ease, false, grade, holdB, limit: 25);
                Near(shortRun.LevelStart, 430);
                if (shortRun.Limited) throw new Exception("Short grades must not steepen to reach the limit");
                var target = SlopeStations.Place(stations, new[] { 615.125, 660.75 });
                int peak = Array.IndexOf(target, 615.125), end = Array.IndexOf(target, 660.75);
                var crest = new SlopeProfile(target, 72, 72, 0, 0, SlopeShape.Crest, ease, false, grade, false, peak, end, 8.75);
                Near(crest.End, 72);
                Near(crest.Rise, Sign(grade) * 8.75);
                Near(crest.LevelEnd - crest.LevelStart, 45.625);
                Near(crest.GradeAt(crest.LevelStart + 1), 0);
                Near(crest.Height(crest.LevelEnd), 72 + crest.Rise);
                var fit = SlopeStations.Fit(stations, crest, new[] { 264d });
                Near(fit[0], 0); Near(fit[fit.Length - 1], 1000);
                foreach (var at in new[] { 264d, crest.LevelStart, crest.LevelEnd })
                    if (Array.IndexOf(fit, at) < 0) throw new Exception("Profile station lost");
                for (int i = 1; i < fit.Length; i++)
                    if (!(fit[i] > fit[i - 1])) throw new Exception("Reversed station order");
            }
            var zero = new NativePoint(0, 0, 0);
            NativePoint P(double x, double z) => new NativePoint(x, 0, z);
            var hump = GradeExtrema.Measure(zero, P(40, 0), P(80, 4.8), P(120, 4.8));
            Near(hump.Parameter, .5); Near(hump.Grade, 6);
            Near(GradeExtrema.Measure(zero, zero, P(20, -.3), P(100, -1.5)).Grade, -1.5);
            var repeated = GradeExtrema.Range(zero, P(20, -.3), P(100, -1.5), P(100, -1.5));
            Near(repeated.Minimum.Grade, -1.5); Near(repeated.Maximum.Grade, -1.5);
            Near(GradeExtrema.Measure(zero, P(10, .6), P(20, 1.2), P(30, 1.8)).Magnitude, 6);
            var random = new Random(817);
            for (int caseNo = 0; caseNo < 500; caseNo++)
            {
                NativePoint Point(double h) => new NativePoint(h + 10 * random.NextDouble(),
                    90 * random.NextDouble(), 12 * random.NextDouble() - 6);
                var a = Point(0); var b = Point(20); var c = Point(40); var d = Point(60);
                var steep = GradeExtrema.Measure(a, b, c, d);
                var (minimum, maximum) = GradeExtrema.Range(a, b, c, d);
                double G(double t)
                {
                    double D(double p, double q, double r, double s) =>
                        (1-t)*(1-t)*(q-p) + 2*t*(1-t)*(r-q) + t*t*(s-r);
                    double x1 = D(a.X, b.X, c.X, d.X), y1 = D(a.Y, b.Y, c.Y, d.Y);
                    return 100 * D(a.Z, b.Z, c.Z, d.Z) / Sqrt(x1*x1 + y1*y1);
                }
                Near(steep.Grade, G(steep.Parameter));
                Near(minimum.Grade, G(minimum.Parameter));
                Near(maximum.Grade, G(maximum.Parameter));
                for (int j = 0; j <= 2500; j++)
                {
                    double g = G(j / 2500.0);
                    if (g < minimum.Grade - 1e-7 || g > maximum.Grade + 1e-7 || Abs(g) > steep.Magnitude + 1e-7)
                        throw new Exception($"Missed an interior grade in case {caseNo}");
                }
            }
            Console.WriteLine("PASS steepest grade on 500 curves against 1,250,500 independent samples");
            Console.WriteLine($"PASS Slope · {checks} checks of both directions, fixed ends, easing, crests, dips and level decks");
        }
    }
}
