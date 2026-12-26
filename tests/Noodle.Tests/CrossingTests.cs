using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class CrossingTests
    {
        private static void Require(bool ok, string message)
        {
            if (!ok) throw new Exception("Crossing loop: " + message);
        }

        private static CrossingCurve Cubic(NativeSegment s) => new CrossingCurve(s.A, s.B, s.C, s.D);

        // Optional broader drag test. An arbitrary pair of picks need not
        // admit a loop. Once a preview exists, no drag towards its geometric
        // minimum should make the crossing, deck or native curves disappear.
        internal static void Sweep(bool extended = false, int? sample = null)
        {
            int layouts = extended ? 38000 : 6000;
            int valid = 0, attempts = 0;
            int close = 0, noPlan = 0, noFit = 0;
            double furthest = 0;
            bool Preview(ConnectPath path) =>
                NativeFit.TryFit(path, out _, 3) || NativeFit.TryTightLoop(path, out _);
            var fractions = extended
                ? new[] { .85, .75, .625, .5, .36, .25, .13, .12, .09, .05, .001, 0 }
                : new[] { .75, .5, .12, .05, .001, 0 };
            // Keep the random stream identical regardless of worker count.
            var samples = Noodle.Testing.LoopLayouts.Generate(layouts);
            var missed = new System.Collections.Generic.List<int>();
            var options = new ParallelOptions { MaxDegreeOfParallelism = Min(6, Environment.ProcessorCount) };
            Parallel.For(sample ?? 0, sample.HasValue ? sample.Value + 1 : layouts, options, i =>
            {
                var (a, b, half, eased, over, ratio) = samples[i];
                double radius = LoopSolver.SuggestRadius(a.DistanceTo(b), 2 * half);
                if (!LoopSolver.TryCrossing(a, b, radius, null, over, 12, 0, null, out var first,
                    eased, ratio, half, Preview, clampToMinimum: true))
                {
                    // Separate initial approach problems from resizing a
                    // valid shape. Don't count a fallback guide as a fit.
                    double distance = a.DistanceTo(b);
                    bool planned = LoopSolver.TryCrossing(a, b, radius, null, over, 12, 0, null, out _,
                        eased, ratio, half, clampToMinimum: true);
                    lock (missed)
                    {
                        missed.Add(i);
                        if (distance < 2 * half) ++close;
                        furthest = Max(furthest, distance);
                        if (planned) ++noFit;
                        else ++noPlan;
                    }
                    return;
                }
                Interlocked.Increment(ref valid);
                var c = first.Crossing;
                var centre = first.At(c.First);
                var angle = c.CrossingAngle;
                double low = LoopSolver.RadiusFloor(half, angle, ratio, eased);
                double span = half * (1 + Abs(Cos(angle))) / Sin(angle);
                double high = c.Radius;
                foreach (var fraction in fractions)
                {
                    double request = fraction == 0 ? half + .001 : low + fraction * (high - low);
                    Require(LoopSolver.TryCrossing(a, b, request, null, over, 12, 0, null, out var turn,
                        eased, ratio, half, previous: c, clampToMinimum: true), $"layout {i}, drag {request:F4}");
                    c = turn.Crossing;
                    if (sample.HasValue)
                        Console.WriteLine($"Case {i} width {2 * half}, r {c.Radius:F6}, angle {angle * 180 / PI:F2}, spiral {ratio}, " +
                            $"deck {c.DeckHalf:F3}/{span:F3}, shift {turn.At(c.First).DistanceTo(centre):F5}, fit {Preview(turn)}, " +
                            $"crossings {c.First:F4} {c.Second:F4}, length {turn.Length:F4}, ends " +
                            string.Join(" ", Enumerable.Range(0, turn.Pieces.Count).Select(j => turn.EndStation(j).ToString("F4"))));
                    Require(c.Radius == Max(low, request) && c.CrossingAngle == angle &&
                        c.DeckHalf >= span - .001 && turn.At(c.First).DistanceTo(centre) < .001 &&
                        Preview(turn), $"layout {i}, preview {c.Radius:F4} m");
                    Interlocked.Increment(ref attempts);
                }
            });
            if (sample.HasValue) { Require(valid == 1, "Could not fit initial example"); return; }
            if (missed.Count != 0) Console.WriteLine("Unfitted indices " + string.Join(", ", missed.OrderBy(i => i)));
            // Some randomly generated picks fall within one road width.
            // Retain coverage of at least 99.75% of all initial layouts.
            Require(valid >= layouts - layouts / 400, $"initial layouts lost, only {valid} of {layouts} had previews");
            Console.WriteLine($"{valid} of {layouts} pairs fit. {attempts} radius drags kept the crossing, deck and preview.");
            Console.WriteLine($"Initial misses included {noPlan} without a plan and {noFit} without a cubic fit. " +
                $"{close} pairs were closer than a road width. Largest distance among misses {furthest:F2} m.");
        }

        private static void CheckLoopDrag()
        {
            int moves = 0;
            foreach (int sign in new[] { -1, 1 })
            foreach (bool eased in new[] { false, true })
            foreach (bool over in new[] { false, true })
            foreach (double spiral in new[] { .15, .39, .72 })
            {
                // Unequal setbacks on perpendicular highways, like the
                // photographed cloverleaf. Neither leg should turn away first.
                var a = new LanePose(0, 0, 102, 0, sign);
                var b = new LanePose(304, sign * 166, 104, 1, 0);
                Require(LoopSolver.TryCrossing(a, b, 78, null, over, 10, 0, null, out var initial, eased, spiral, 4)
                    && initial.Pieces.Count == 5, "The cloverleaf requires straight approaches");
                var centre = LoopSolver.ArcCentre(initial);
                Require(Abs(Abs(centre.X) - Abs(centre.Y - 166 * sign)) < .002 &&
                    initial.Crossing.Right == (sign > 0), "The initial arc is off the bisector");
                var prior = initial;
                foreach (var delta in new[] { (7.0, 0.0), (0.0, 9.0), (-12.0, 13.0), (5.0, -8.0), (0.0, 0.0) })
                {
                    double x = centre.X + delta.Item1, y = centre.Y + delta.Item2;
                    Require(LoopSolver.TryReposition(prior.Crossing, x, y, out var p), $"Could not move the centre {delta}");
                    var c = LoopSolver.ArcCentre(p);
                    Require(Abs(c.X - x) < .003 && Abs(c.Y - y) < .003 &&
                        p.At(0).DistanceTo(a) < 1e-6 && p.At(p.Length).DistanceTo(b) < 1e-6 &&
                        Abs(p.At(0).Ty - sign) < 1e-6 && Abs(p.At(p.Length).Tx - 1) < 1e-6 &&
                        p.Crossing.Over == over && p.Crossing.Radius == 78 && p.Crossing.Repositioned &&
                        Abs(Abs(p.Crossing.SecondLevel - p.Crossing.FirstLevel) - 10) < 1e-6, $"Centre drift {delta}");
                    Require(NativeFit.TryFit(p, out var fit, 3), $"Moved loop has no native fit {delta} {eased} {spiral}");
                    var chain = new List<CrossingCurve>();
                    foreach (var span in fit.Segments) chain.Add(new CrossingCurve(span.A, span.B, span.C, span.D));
                    Require(LoopCrossing.Measure(chain, over, out double h) && Abs(h - 10) < .002, "Moved crossing clearance");
                    prior = p;
                    moves++;
                }
                Require(!LoopSolver.TryReposition(prior.Crossing, 1e6, 1e6, out _), "Impossible centre accepted");
            }
            Console.WriteLine($"{moves} loop centre drags, mirrored approaches and both deck orders passed.");
        }

        private static void LevelJunctions()
        {
            var start = new LanePose(0, 0, 102, 0, 1);
            var end = new LanePose(304, 166, 104, 1, 0);
            void Check(ConnectPath path)
            {
                Require(NativeFit.TryFit(path, out var fit, 3), "Graded junction export");
                bool Flat(NativeSegment p, double h) => Abs(p.A.Z - h) < 1e-6 && Abs(p.B.Z - h) < 1e-6 &&
                    Abs(p.C.Z - h) < 1e-6 && Abs(p.D.Z - h) < 1e-6;
                Require(Flat(fit.Segments[0], start.Z) && Flat(fit.Segments[fit.Segments.Count - 1], end.Z),
                    "The first span at each junction must stay level, including all control points");
                Require(path.EntryGrade == 0 && path.ExitGrade == 0, "Both junctions meet the ramp level");
                // Deliberately miss the crests with the regular grid.
                // Landings at both ends would otherwise report 0 to 0.
                var samples = path.SampleGrades(2);
                double lo = samples.Grades.Min(), hi = samples.Grades.Max();
                Require(lo < 0 && hi > 0, "A level-ended loop or crest has both a climb and a descent");
                for (int i = 0; i < samples.Grades.Length; i++)
                    Require(Abs(samples.Grades[i] - path.GradeAt(samples.Distances[i])) < 1e-8,
                        "The grade probe must point at the marker on the map");
                for (int i = 0; i <= 1000; ++i)
                {
                    double grade = path.GradeAt(path.Length * i / 1000);
                    Require(grade >= lo - 1e-7 && grade <= hi + 1e-7, "Missing interior grade on the profile");
                }
            }
            foreach (bool eased in new[] { true, false })
            foreach (double slope in new[] { -4.5, 2.5, 5.0 })
            {
                Require(ConnectSolver.TrySolve(start, end, out var path, false, slope, 0, eased), "Curve profile plan");
                var crest = VerticalCurve.Crest(start.Z, end.Z, path.Length, slope, null, out _, 24, 32);
                Check(path.WithVertical(crest));
                var held = VerticalCurve.Crest(start.Z, end.Z, path.Length, 0, crest.Height(path.Length / 2),
                    out var inferred, 24, 32);
                Require(Abs(inferred - slope) < 1e-6, "Grade to rise conversion with unequal level spans");
                Check(path.WithVertical(held));
                foreach (bool over in new[] { true, false })
                {
                    Require(LoopSolver.TryCrossing(start, end, 78, null, over, 10, slope, null,
                        out var loop, eased, halfWidth: 4, flatStart: 24, flatEnd: 32), "Sloping loop with landings");
                    Check(loop);
                    var centre = LoopSolver.ArcCentre(loop);
                    Require(LoopSolver.TryReposition(loop.Crossing, centre.X + 4, centre.Y - 5, out var drag), "Move a graded loop");
                    Check(drag);
                    Require(Abs(loop.Crossing.LowerGrade - slope) < 1e-8 &&
                        Abs(loop.GradeAt(over ? 62 : loop.Length - 120) - slope) < 1e-6,
                        "Sustained lower grade after the junction landing");
                }
            }
            Console.WriteLine("36 native fits keep both ramp junctions level through grade, rise and loop centre edits.");

            foreach (bool over in new[] { true, false })
            foreach (double landing in new[] { 0d, 24d })
            foreach (var (ga, gb) in new[] { (0d, 0d), (1.25, -2.0), (-4.0, 3.75) })
            {
                const double desired = -5;
                bool Export(ConnectPath candidate) => NativeFit.TryFit(candidate, out _, 3) ||
                    NativeFit.TryTightLoop(candidate, out _);
                Require(LoopSolver.TryCrossing(start, end, 78, null, over, 10, desired, null,
                    out var loop, halfWidth: 4, accept: Export, flatStart: landing, flatEnd: landing, contactGradeA: ga,
                    contactGradeB: gb), "Contact grade fit");
                var c = loop.Crossing;
                double mid = over ? .5 * (landing + c.First - c.DeckHalf) :
                    .5 * (loop.Length - landing + c.Second + c.DeckHalf);
                Require(Abs(loop.GradeAt(mid) - desired) < 1e-8 &&
                    Abs(loop.GradeAt(.001) - ga) < .002 && Abs(loop.GradeAt(loop.Length - .001) - gb) < .002,
                    "The -5% grade needs a smooth transition to both roads");
                Require(NativeFit.TryFit(loop, out var native, 3) || NativeFit.TryTightLoop(loop, out native),
                    $"Native -5% loop ({ga}, {gb}, {landing}, {over})");
                var spans = native.Segments;
                Require(Abs(spans[0].GradeAt(0) - ga) < 1e-6 && Abs(spans[spans.Count - 1].GradeAt(1) - gb) < 1e-6,
                    "The native loop must preserve both road grades");
                for (int j = 1; j < spans.Count; ++j)
                    Require(Abs(spans[j - 1].GradeAt(1) - spans[j].GradeAt(0)) < 1e-6, "Grade break inside loop");
                Require(LoopSolver.TryCrossing(start, end, 78, null, over, 10, 0, c.LowerRise,
                    out var held, halfWidth: 4, previous: c, flatStart: landing, flatEnd: landing,
                    contactGradeA: ga, contactGradeB: gb) && Abs(held.Crossing.LowerGrade - desired) < 1e-6,
                    "Holding height changed the sustained slope");
                var centre = LoopSolver.ArcCentre(loop);
                Require(LoopSolver.TryReposition(c, centre.X + 4, centre.Y - 5, out var drag) &&
                    drag.EntryGrade == ga && drag.ExitGrade == gb, "Moving the loop lost the contact grade");
                var crest = VerticalCurve.Crest(start.Z, end.Z, 250, desired, null, out _, landing, landing, ga, gb);
                var roundTrip = VerticalCurve.Crest(start.Z, end.Z, 250, 0, crest.Height(125), out var recovered,
                    landing, landing, ga, gb);
                Require(Abs(roundTrip.End - end.Z) < 1e-8 && Abs(recovered - desired) < 1e-8 &&
                    roundTrip.Grade(0) == ga && roundTrip.Grade(250) == gb, "Crest lost the join slope");
            }
            Console.WriteLine("12 negative-grade loops matched both contact tangents through export, rise and drag.");
        }

        internal static void Run()
        {
            LevelJunctions();
            CheckLoopDrag();
            // A past in-game capture of a simple switchback must never be
            // accepted as a loop, regardless of its apparent turn radius.
            using var data = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plains.json")));
            NativePoint Read(JsonElement p) => new NativePoint(p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble());
            var old = data.RootElement.GetProperty("scan").EnumerateArray().Select(c =>
                new CrossingCurve(Read(c[0]), Read(c[1]), Read(c[2]), Read(c[3]))).ToArray();
            Require(!LoopCrossing.Measure(old, true, out _) && !LoopCrossing.Measure(old, false, out _), "uncrossed road");

            int fits = 0, most = 0, resizeChecks = 0;
            double worst = 0;
            var origin = new LanePose(0, 0, 0, 1, 0);
            void RunCase(string name, double x, double y, double travel, double radius, bool? side = null,
                double start = 0, double width = 8, double gap = 12, double? rise = null, double endHeight = 0)
            {
                foreach (bool eased in new[] { false, true })
                foreach (int sign in new[] { -1, 1 })
                foreach (bool over in new[] { true, false })
                {
                    var a = new LanePose(3678, -972, 450, Cos(start), sign * Sin(start));
                    var b = new LanePose(a.X + x, a.Y + sign * y, 450 + endHeight, Cos(travel), sign * Sin(travel));
                    bool? right = side.HasValue ? side.Value == (sign == 1) : (bool?)null;
                    var id = $"{name} sign {sign}, eased {eased}, over {over}";
                    int candidates = 0;
                    NativeFit fit = null;
                    bool Accept(ConnectPath path)
                    {
                        if (++candidates > 8) return false;
                        bool Allow(LanePose pt) => pt.DistanceTo(a) > 9 && pt.DistanceTo(b) > 9;
                        return NativeFit.TryFit(path, out fit, Max(5, width * .625), Allow) ||
                            NativeFit.TryFit(path, out fit, 3, Allow);
                    }
                    Require(LoopSolver.TryCrossing(a, b, radius, right, over, gap, 1.5, rise, out var p,
                        eased, halfWidth: width / 2, accept: Accept), id + $" native fit ({candidates})");
                    var c = p.Crossing;
                    Require(p.IsLoop && c != null && c.Over == over && (!right.HasValue || c.Right == right), id + " direction");
                    // A pre-entered value or wider connector can put the old
                    // radius below the new limit before any crossing is known.
                    Require(LoopSolver.TryCrossing(a, b, LoopSolver.RadiusFloor(width / 2), right, over, gap, 1.5,
                        rise, out var tiny, eased, halfWidth: width / 2, clampToMinimum: true) &&
                        tiny.Crossing.Radius == LoopSolver.RadiusFloor(width / 2, tiny.Crossing.CrossingAngle, eased: eased),
                        id + " radius entered before picking roads");
                    Require(NativeFit.TryFit(tiny, out _, 3) || NativeFit.TryTightLoop(tiny, out _),
                        id + " road preview missing at first minimum");
                    var first = p.At(c.First);
                    var second = p.At(c.Second);
                    var floor = LoopSolver.RadiusFloor(width / 2, c.CrossingAngle, eased: eased);
                    foreach (double resize in new[] { floor, floor + .01, .5 * (floor + radius), radius })
                    {
                        Require(LoopSolver.TryCrossing(a, b, resize, right, over, gap, 2.5, null,
                            out var held, eased, halfWidth: width / 2, previous: c), id + $" resize at {resize}");
                        Require(held.At(held.Crossing.First).DistanceTo(first) < .001 &&
                            held.Crossing.CrossingAngle == c.CrossingAngle && held.Crossing.Right == c.Right &&
                            held.Crossing.LowerGrade == 2.5, id + " changed approach or grade during drag");
                        Require(NativeFit.TryFit(held, out _, 3) || NativeFit.TryTightLoop(held, out _),
                            id + $" road fit lost during drag at {resize}");
                        resizeChecks++;
                    }
                    if (name.StartsWith("tangent"))
                    {
                        Require(p.Pieces.Count == 5 && p.Pieces[0].Start == 0 && p.Pieces[0].End == 0 &&
                            p.Pieces[4].Start == 0 && p.Pieces[4].End == 0, id + " no preliminary turn");
                        Require(Abs(c.First - 96) < .002 && Abs(p.Length - c.Second - 130) < .002 &&
                            Abs(c.CrossingAngle - Abs(travel - start)) < 1e-7, id + " exact crossing, no angle grid");
                    }
                    Require(p.At(0).DistanceTo(a) < 1e-5 && p.At(p.Length).DistanceTo(b) < 1e-5 &&
                        Abs(p.At(0).Z - a.Z) < 1e-6 && Abs(p.At(p.Length).Z - b.Z) < 1e-6, id + " ends");
                    Require(first.DistanceTo(second) < .0001 && c.First > 0 && c.Second < p.Length &&
                        Abs((second.Z - first.Z) * (over ? 1 : -1) - gap) < 1e-6, id + " crossing position");
                    Require(c.DeckHalf >= width / 2 && Abs(p.GradeAt(c.First - c.DeckHalf * .99)) < 1e-6 &&
                        Abs(p.GradeAt(c.Second + c.DeckHalf * .99)) < 1e-6, id + " level deck");
                    double middle = over ? .5 * (c.First - c.DeckHalf) : .5 * (p.Length + c.Second + c.DeckHalf);
                    Require(Abs(p.EntryGrade) < 1e-8 && Abs(p.ExitGrade) < 1e-8 &&
                        Abs(p.GradeAt(middle) - c.LowerGrade) < 1e-6 &&
                        Abs(rise.HasValue ? c.LowerRise - rise.Value : c.LowerGrade - 1.5) < 1e-6, id + " lower approach");
                    Require(p.Pieces.Any(q => Abs(q.Start - q.End) < 1e-10 &&
                        Abs(q.Start * radius - (c.Right ? 1 : -1)) < 1e-7 && q.Length > 2 * radius), id + " radius");
                    for (int j = 1; j < p.Pieces.Count; j++)
                    {
                        var prev = p.Pieces[j - 1];
                        var next = p.Pieces[j];
                        Require(Abs(prev.End - next.Start) < 1e-8 && (!eased ||
                            Abs(prev.RateAt(1) - next.RateAt(0)) < 1e-7), id + " continuous joins");
                    }
                    var actual = fit.Segments.Select(Cubic).ToArray();
                    Require(LoopCrossing.Measure(actual, over, out double measured) &&
                        !LoopCrossing.Measure(actual, !over, out _) && Abs(measured - gap) < .002, id + $" measured {measured}");
                    foreach (var part in fit.Segments)
                        Require(Abs(part.Start - c.First) >= c.DeckHalf - .001 && Abs(part.Start - c.Second)
                            >= c.DeckHalf - .001, id + " no deck node");
                    worst = Max(worst, Abs(measured - gap));
                    most = Max(most, candidates);
                    ++fits;
                }
            }

            RunCase("parallel", 220, 0, 0, 65);
            RunCase("offset", 200, -60, 0, 60);
            RunCase("branch", 200, -60, -PI / 10, 60, false, -PI / 10);
            RunCase("opposed", 0, 154, PI, 55);
            RunCase("fractional", 0, 154, PI, 81.25);
            RunCase("wide bridge", 0, 154, PI, 85, width: 16);
            RunCase("close opposing", 0, 45, PI, 60);
            RunCase("old 385 m", -312, 312, -PI / 2, 95);
            RunCase("perpendicular", 170, -170, -PI / 2, 60, true, gap: 8);
            RunCase("tangent screenshot", 130, 96, 0, 60, start: PI / 2);
            RunCase("tangent off grid", 130 + 96 * Cos(1.631), 96 * Sin(1.631), 0, 60, start: 1.631);
            RunCase("under example", 260, 0, 0, 75, false, rise: 2.25, endHeight: 3);
            RunCase("tight", -61, 61, -PI / 2, 60);
            RunCase("large radius", 400, 30, 0, 175.5, width: 12, gap: 14.5);

            // A short approach on a 22 m road used to leave nearly a metre
            // of the crossing outside the level span.
            const double ta = -2.654429583648517, tb = .5948288096502004;
            var aWide = new LanePose(0, 0, 0, Cos(ta), Sin(ta));
            var bWide = new LanePose(-9.562232657131858, 25.805092596358236, -9.213527654862743,
                Cos(tb), Sin(tb), -.006585612868697202);
            Require(LoopSolver.TryCrossing(aWide, bWide, 89, null, true, 12, 0, null, out var wide,
                ratio: .91, halfWidth: 11, accept: q => NativeFit.TryFit(q, out _, 3) || NativeFit.TryTightLoop(q, out _)) &&
                wide.Crossing.DeckHalf >= 11, "width of level crossing");
            double minWide = LoopSolver.RadiusFloor(11, wide.Crossing.CrossingAngle, .91);
            Require(LoopSolver.TryCrossing(aWide, bWide, minWide, null, true, 12, 0, null, out var narrow,
                ratio: .91, halfWidth: 11, previous: wide.Crossing) && narrow.Crossing.DeckHalf >= 11 &&
                (NativeFit.TryFit(narrow, out _, 3) || NativeFit.TryTightLoop(narrow, out _)), "wide road at limit");

            // A flat span needs enough room for the width of the crossing.
            // It cannot take a junction in its middle or extend over a bend
            // merely to provide extra space on an approach.
            void ShortDeck(double x, double y, double z, double start, double finish,
                double half, double ratio, bool over)
            {
                var a = new LanePose(0, 0, 0, Cos(start), Sin(start));
                var b = new LanePose(x, y, z, Cos(finish), Sin(finish));
                double radius = LoopSolver.SuggestRadius(a.DistanceTo(b), 2 * half);
                bool Preview(ConnectPath curve) => NativeFit.TryFit(curve, out _, 3) ||
                    NativeFit.TryTightLoop(curve, out _);
                Require(LoopSolver.TryCrossing(a, b, radius, null, over, 12, 0, null, out var shape,
                    true, ratio, half, Preview, clampToMinimum: true), "short approach at automatic radius");
                var c = shape.Crossing;
                var floor = LoopSolver.RadiusFloor(half, c.CrossingAngle, ratio, true);
                double footprint = half * (1 + Abs(Cos(c.CrossingAngle))) / Sin(c.CrossingAngle);
                Require(c.Radius == radius && c.DeckHalf >= footprint - .001 &&
                    LoopSolver.TryCrossing(a, b, floor, null, over, 12, 0, null, out var smallest,
                        true, ratio, half, Preview, c) && smallest.Crossing.DeckHalf >= footprint - .001,
                    "short approach keeps the whole deck at the radius limit");
            }
            ShortDeck(-24.525917, -10.590916, -9.86970, 1.485971, -1.517167, 11, 1.09, false);
            ShortDeck(44.974487, 42.202955, 7.14920, .750116, .779012, 5, .44, true);

            // A 287-degree arc shorter than the maximum native segment
            // length used to fail on the first out-of-order projection.
            // Both ends of the drag must survive without changing radius.
            const double t0 = -2.530831608359183, t1 = 2.6036407720212873;
            var upper = new LanePose(0, 0, 0, Cos(t0), Sin(t0));
            var lower = new LanePose(-273.3193296442364, 29.485560836962236, 9.870606930866188, Cos(t1), Sin(t1));
            foreach (double radius in new[] { 18.42, 18.49958 })
            {
                Require(LoopSolver.TryCrossing(upper, lower, radius, null, false, 12, 0, null,
                    out var arc, ratio: .12, halfWidth: 7) && arc.Crossing.Radius == radius &&
                    arc.Pieces.Count == 5, "compact arc geometry");
                Require((NativeFit.TryFit(arc, out var sectioned, 3) || NativeFit.TryTightLoop(arc, out sectioned)) &&
                    sectioned.MaxPositionError <= .03 && sectioned.MaxHeightError <= .04 &&
                    sectioned.MaxHeadingError <= .15 * PI / 180 &&
                    LoopCrossing.Measure(sectioned.Segments.Select(Cubic).ToArray(), false, out var clearance) &&
                    Abs(clearance - 12) < .002, "overlong arc must subdivide");
            }

            var end = new LanePose(220, 0, 0, 1, 0);
            Require(!LoopSolver.TryCrossing(origin, origin, 50, null, true, 8, 0, null, out _), "coincident picks");
            foreach (var invalid in new[] { -1, 0, double.NaN, double.PositiveInfinity })
                Require(!LoopSolver.TryCrossing(origin, end, invalid, true, false, 12, 0, null, out _) &&
                    !LoopSolver.TryCrossing(origin, end, 55, true, false, invalid, 0, null, out _), "invalid input");
            Require(!LoopSolver.TryCrossing(origin, end, 8, null, true, 12, 0, null, out _, halfWidth: 8),
                "inner edge folded");
            Console.WriteLine($"{fits} grade-separated loop fits, {fits} initial limits, {resizeChecks} radius drags, worst separation error {worst:F6} m, " +
                $"at most {most} candidates, archived switchback rejected.");
        }
    }
}
