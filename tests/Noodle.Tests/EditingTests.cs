using System;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class EditingTests
    {
        private static void Require(bool value, string reason)
        {
            if (!value) throw new Exception(reason);
        }

        private static void Joins(NativeSegment[] pieces)
        {
            for (int i = 1; i < pieces.Length; ++i)
            {
                var a = pieces[i - 1].At(1);
                var b = pieces[i].At(0);
                Require(a.DistanceTo(b) < .000001 && Abs(a.Z - b.Z) < .000001 &&
                    a.Tx * b.Tx + a.Ty * b.Ty > .9999999, "Chain join " + i);
                double Grade(NativePoint p, NativePoint q) =>
                    (p.Z - q.Z) / Sqrt(Pow(p.X - q.X, 2) + Pow(p.Y - q.Y, 2));
                Require(Abs(Grade(pieces[i - 1].D, pieces[i - 1].C) -
                    Grade(pieces[i].B, pieces[i].A)) < 1e-7, "Vertical jog " + i);
            }
        }

        internal static void Run()
        {
            int moves = 0, smooth = 0, merges = 0, taps = 0, radii = 0;
            foreach (int n in new[] { 4, 6, 10, 24 })
            foreach (int side in new[] { -1, 1 })
            {
                var nodes = new LanePose[n + 1];
                var stations = new double[n + 1];
                for (int i = 0; i <= n; ++i)
                {
                    double t = (double)i / n;
                    nodes[i] = new LanePose(1000 + 240 * t, -1000 + side * (45 * t + 2 * Sin(6 * PI * t)), 440 + t * 5,
                        1, 0);
                    if (i > 0) stations[i] = stations[i - 1] + nodes[i].DistanceTo(nodes[i - 1]);
                }
                foreach (var start in new double?[] { null, 0, 3 })
                foreach (var end in new double?[] { null, -1 })
                {
                    int pivot = n / 2;
                    var target = new LanePose(1123, nodes[pivot].Y + side * 16, 446, 1, 0);
                    Require(ThroughSolver.TryElastic(nodes, stations, pivot, target, 45, false, null,
                        start, end, out var segments), "Drag failed");
                    Require(segments.Length == n && segments[pivot].At(0).DistanceTo(target) < 1e-7 &&
                        Abs(segments[pivot].A.Z - target.Z) < 1e-7, "Drag missed the target");
                    // Move holds attached junctions in place. A free end follows the pull.
                    double Movement(int i) => (i == n ? segments[n - 1].At(1) : segments[i].At(0)).DistanceTo(nodes[i]);
                    Require((Movement(0) < 1e-7) == start.HasValue && (Movement(n) < 1e-7) == end.HasValue,
                        "Drag did not respect the boundary connections");
                    for (int i = 1; i <= n; i++)
                    {
                        Require(i <= pivot ? Movement(i) > Movement(i - 1) : Movement(i) < Movement(i - 1),
                            "Non-monotone drag influence");
                    }
                    Joins(segments);
                    moves++;
                    foreach (bool eased in new[] { false, true })
                    foreach (bool even in new[] { false, true })
                    {
                        Require(ThroughSolver.TrySmooth(nodes, 0, eased, even, start, end, out var fitted, out var design),
                            "Smooth failed");
                        Require(design.Pieces.Count == n && fitted.Length == n, "Expected a fitted spiral for each section");
                        Joins(fitted);
                        if (even)
                        {
                            Require(Abs(design.EntryGrade - (start ?? 0)) < 1e-7 && Abs(design.ExitGrade - (end ?? 0)) < 1e-7,
                                "Smoothing changed the grade of an attached road");
                            Require(Abs(design.GradeAt(design.Length * .125) * 2 - design.EntryGrade -
                                design.GradeAt(design.Length * .5)) < 1e-7, "Smooth needs a parabolic grade transition");
                        }
                        for (int i = 0; i < n; i++)
                        {
                            var station = design.At(i == 0 ? 0 : design.EndStation(i - 1));
                            Require(fitted[i].At(0).DistanceTo(station) < 1e-6 &&
                                Abs(fitted[i].A.Z - (even ? station.Z : nodes[i].Z)) < 1e-7, "Node outside the clothoid");
                        }
                        smooth++;
                    }
                }
                foreach (bool clear in new[] { true, false })
                foreach (double angle in new[] { 0, 2, 5 })
                foreach (double gap in new[] { 0, 3, 12 })
                {
                    Require(ParallelFork.TryCreate(nodes[0], side * (gap + 4), 100, 70, -1, null,
                        out var fork, angle, clear), "Smooth ramp failed");
                    var first = fork.Segments[0].At(0);
                    Require(Abs(Atan2(first.Ty, first.Tx)) <= angle * PI / 180 + .0001, "Steep ramp mouth");
                    for (int i = 1; i < fork.Segments.Count; i++)
                    {
                        var p = fork.Segments[i - 1].At(1);
                        var q = fork.Segments[i].At(0);
                        Require(Abs(p.Curvature - q.Curvature) < 1e-6 && p.Tx * q.Tx + p.Ty * q.Ty > .9999999,
                            "Ramp curve discontinuity");
                    }
                    if (clear && gap >= 3)
                    {
                        var node = fork.Segments[0].At(1);
                        Require(Abs(node.Y - first.Y) > 4 && node.X - first.X > 55,
                            "First node is inside the shared shoulders");
                    }
                    taps++;
                }
            }
            foreach (int sign in new[] { -1, 1 })
            foreach (double angle in new[] { -.38, -.1, 0, .23, .41 })
            foreach (bool clear in new[] { true, false })
            foreach (double shift in new[] { -7, 0, 12 })
            foreach (bool eased in new[] { false, true })
            {
                var a = new LanePose(0, 30 * sign, 1, 1, 0);
                var b = new LanePose(12, -30 * sign, 2, Cos(angle), Sin(angle));
                Require(MergeSolver.TryCreate(a, b, 4 * sign, -4 * sign, 134, 82, shift, 0, 0, 3, out var p, eased, clear),
                    "Two-way merge failed");
                var x = p.Approach.At(p.Approach.Length);
                var y = p.Return.At(p.Return.Length);
                Require(p.Approach.At(0).DistanceTo(a) < 1e-6 && p.Return.At(0).DistanceTo(b) < 1e-6 &&
                    Abs(x.DistanceTo(y) - 8) < 1e-5 && Abs(x.Z - p.Junction.Z) < 1e-5 &&
                    Abs(y.Z - p.Junction.Z) < 1e-5 && Abs(p.Stem.At(p.Stem.Length).Z - 4.5) < 1e-5 &&
                    Abs(p.Stem.Length - 82) < 1e-5, "Merge mouths, offsets or height");
                Require(NativeFit.TryFit(p.Approach, out _, 3) && NativeFit.TryFit(p.Return, out _, 3),
                    "Merge did not fit cubic arms");
                merges++;
            }
            {
                var a = new LanePose(0, -17, 0, 1, 0);
                var b = new LanePose(0, 17, 0, 1, 0);
                Require(MergeSolver.TryCreate(a, b, -1.5, 3, 128, 62, 0, 0, 0, null, out var p,
                    clearJunction: true), "Asymmetric street merge failed");
                Require(NativeFit.TryFit(p.Approach, out var first, 3) && NativeFit.TryFit(p.Return, out var second, 3) &&
                    p.Approach.At(first.Segments[first.Segments.Count - 1].Start).DistanceTo(
                        p.Return.At(second.Segments[second.Segments.Count - 1].Start)) > 16,
                    "Street approach nodes should clear both sidewalks");
            }
            foreach (double side in new[] { 1d, -1d })
            foreach (bool eased in new[] { true, false })
            {
                var a = new LanePose(0, 13 * side, 0, 1, 0);
                var b = new LanePose(0, -13 * side, 0, 1, 0);
                Require(MergeSolver.TryCreate(a, b, 0, 0, 128, 62, 0, 0, 0, null, out var p,
                    eased, clearJunction: true, sharedTrack: true), "Single-track merge failed");
                var x = p.Approach;
                var y = p.Return;
                Require(x.At(x.Length).DistanceTo(p.Junction) < .001 && y.At(y.Length).DistanceTo(p.Junction) < .001 &&
                    x.At(x.Length - 32).DistanceTo(y.At(y.Length - 32)) > 8 &&
                    NativeFit.TryFit(x, out _, 3) && NativeFit.TryFit(y, out _, 3),
                    "Single track must clear both arms and share a single junction");
                merges++;
            }
            foreach (double half in new[] { 3, 4, 8, 12 })
            foreach (double spiral in new[] { .1, .39, .95, 1.25 })
            foreach (bool eased in new[] { true, false })
            {
                var a = new LanePose(0, 0, 0, 0, 1);
                var b = new LanePose(130, 96, 0, 1, 0);
                double radius = LoopSolver.RadiusFloor(half, PI / 2, spiral, eased);
                Require(LoopSolver.TryCrossing(a, b, radius, true, true, 12, 0, null,
                    out var path, eased, spiral, half) && path.Pieces.Count == 5 &&
                    path.Crossing.DeckHalf >= half && radius > half, "Invalid radius stop");
                Require(NativeFit.TryFit(path, out _, 3) || NativeFit.TryTightLoop(path, out _),
                    $"No preview at minimum {radius} m, half width {half}, spiral {spiral}, eased {eased}");
                radii++;
            }
            Console.WriteLine($"{moves} multi-node drags, {smooth} smooth stretches, {merges} two-way merges, " +
                $"{taps} shallow tapers, {radii} loop limits passed.");
        }
    }
}
