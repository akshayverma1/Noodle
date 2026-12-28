using System;
using System.Linq;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class DrawSpanTests
    {
        private static LanePose P(double x, double y, double tx = 1, double ty = 0) => new LanePose(x, y, 0, tx, ty);
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("Draw spans: " + name);
        }

        private static void Straight(ConnectPath path, NativeFit fit, int piece)
        {
            double start = piece == 0 ? 0 : path.EndStation(piece - 1), end = path.EndStation(piece);
            var a = path.At(start);
            var b = path.At(end);
            double dx = (b.X - a.X) / (end - start), dy = (b.Y - a.Y) / (end - start);
            Check(Abs(dx * dx + dy * dy - 1) < 1e-10, "straight distance");
            Check(fit.Segments.Any(c => c.Start == start) && fit.Segments.Any(c => c.End == end),
                "straight ends retained");
            void OnLine(LanePose p) => Check(Abs((p.X - a.X) * dy - (p.Y - a.Y) * dx) < 1e-8 &&
                Abs(p.Tx - dx) < 1e-8 && Abs(p.Ty - dy) < 1e-8 && Abs(p.Curvature) < 1e-8,
                "straight changed direction or curvature");
            foreach (var span in fit.Segments.Where(c => c.Start >= start && c.End <= end))
                for (int i = 0; i <= 10; ++i) OnLine(span.At(i * .1));
            for (int i = 1; i <= 10; ++i) OnLine(path.At(i == 10 ? end : start + (end - start) * i / 10));
        }

        internal static void Run()
        {
            var points = new[] { P(0, 0), P(50, 0), P(130, 32), P(180, 32) };
            foreach (bool eased in new[] { false, true })
            {
                Check(ThroughSolver.TrySolve(points, out var ordinary, eased), "ordinary fit");
                Check(ThroughSolver.TrySolve(points, out var unchanged, eased, straight: new bool[3]) &&
                    unchanged.Points.SequenceEqual(ordinary.Points), "unmodified curve");
                Check(ThroughSolver.TrySolve(points, out var bend, eased, straight: new[] { true, false, true }),
                    "curve between two straights");
                bend = bend.WithVertical(VerticalCurve.Between(3, 7, bend.Length));
                Check(NativeFit.TryFitDrawing(bend, out var smooth, 10), "graded curve between straights");
                Straight(bend, smooth, 0);
                Straight(bend, smooth, 2);
                Check(bend.CornerStations.Count == 0 && smooth.Segments.Single(c => c.Start == bend.EndStation(0)).At(0).Tx > .999999 &&
                    smooth.Segments.Single(c => c.End == bend.EndStation(1)).At(1).Tx > .999999,
                    "curve is tangent to adjoining straights");

                var locked = new[] { P(0, 0, 1, .4), P(70, 30), P(130, 30), P(200, 5, 1, -.5) };
                Check(ThroughSolver.TrySolve(locked, out var extension, eased, lockStart: true, lockEnd: true,
                    straight: new[] { false, true, false }), "two snapped curves with a straight");
                var entry = extension.At(0);
                var exit = extension.At(extension.Length);
                Check(Abs(entry.Ty - .4 * entry.Tx) < 1e-9 && Abs(exit.Ty + .5 * exit.Tx) < 1e-9,
                    "snapped curve headings");

                var oval = new[] { P(0, 30), P(30, 0), P(130, 0), P(160, 30), P(130, 60), P(30, 60) };
                Check(ThroughSolver.TrySolve(oval, out var ring, eased, closed: true,
                    straight: new[] { false, true, false, false, true, false }), "closed curve through seam");
                ring = ring.WithVertical(VerticalCurve.Between(0, 0, ring.Length));
                Check(NativeFit.TryFitDrawing(ring, out var loop, 8), "fit closed curve through seam");
                Straight(ring, loop, 1);
                Straight(ring, loop, 4);
                var first = loop.Segments[0].At(0);
                var last = loop.Segments[^1].At(1);
                Check(first.DistanceTo(last) < 1e-9 && first.Tx * last.Tx + first.Ty * last.Ty > .999999 &&
                    Abs(first.Curvature - last.Curvature) < 1e-7, "curved seam keeps its tangent and radius");
            }

            var corners = new[] { P(0, 0), P(45, 0), P(45, 4), P(125, 4) };
            Check(ThroughSolver.TrySolve(corners, out var sharp, straight: new[] { true, true, true }), "short dogleg");
            var at = new[] { 0, sharp.EndStation(0), sharp.EndStation(1), sharp.Length };
            sharp = sharp.WithVertical(VerticalCurve.Terrain(at, new[] { 2d, 4, 4.2, 7 }, false));
            Check(NativeFit.TryFitDrawing(sharp, out var dogleg, 12, p => Abs(p.X - 45) > 2, new[] { 25d }),
                "draw clearance fallback");
            Check(sharp.CornerStations.Count == 2 && dogleg.Segments.Any(c => c.End == 25), "crossing and corners retained");
            for (int i = 0; i < 3; ++i) Straight(sharp, dogleg, i);
            foreach (double d in sharp.CornerStations)
            {
                var before = dogleg.Segments.Single(c => c.End == d);
                var after = dogleg.Segments.Single(c => c.Start == d);
                Check(Abs(before.D.Z - after.A.Z) < 1e-10 && Abs(before.D.Z - sharp.Vertical.Height(d)) < 1e-10 &&
                    Abs(before.GradeAt(1) - after.GradeAt(0)) < 1e-8, "height and grade through a corner");
            }

            // A straight pointing away from the next snapped end cannot
            // dictate its departure tangent. The snap still fixes arrival.
            var reverse = new[] { P(0, 0), P(50, 0), P(10, 20, -1, 0) };
            Check(ThroughSolver.TrySolve(reverse, out var turn, lockEnd: true, straight: new[] { true, false }) &&
                turn.CornerStations.Count == 1 && turn.At(turn.Length).Tx < -.999999, "keep snapped end on a difficult join");
            turn = turn.WithVertical(VerticalCurve.Between(0, 2, turn.Length));
            Check(NativeFit.TryFitDrawing(turn, out var turning, 10), "fit snapped end after a corner");
            Straight(turn, turning, 0);

            var box = new[] { P(0, 0), P(50, 0), P(50, 50), P(0, 50) };
            Check(ThroughSolver.TrySolve(box, out var square, closed: true, straight: new[] { true, true, true, true }),
                "square ring");
            Check(NativeFit.TryFitDrawing(square, out var polygon, 10) && polygon.Segments.Count == 4,
                "one edge per side");
            for (int i = 0; i < 4; ++i) Straight(square, polygon, i);
            Check(!ThroughSolver.TrySolve(box, out _, closed: true, straight: new bool[3]), "missing closing flag");
            Check(!ThroughSolver.TrySolve(new[] { points[0], points[0] }, out _, straight: new[] { true }),
                "zero-length straight");
        }
    }
}
