using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    // Plains.json holds the centreline cubics recorded after native Apply.
    // Each item contains A,B,C,D in plan X,Y and height Z (game X,-Z,Y).
    // The inputs below are the unslid picks on the test pad in MapSmokeTest.
    // Compare by distance because Cities II can subdivide a span, for
    // example at the boundary between a bridge and its approach.
    internal static class PlainsReplay
    {
        public static void CheckAll()
        {
            using var data = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plains.json")));
            const double angle = PI / 10;
            int cases = 0, stations = 0;
            double worst = 0, vertical = 0;
            LanePose Pick(double x, double y, double t) =>
                new LanePose(3600 + x, 2640 + y, 460.132019, Cos(t), Sin(t));
            void Replay(string name, LanePose a, LanePose b, int radius = 0, bool right = true,
                bool eased = false, double grade = 0, double turnA = 0, double turnB = 0,
                double roomA = 0, double roomB = 0, double minSpan = 5)
            {
                void Require(bool ok, string stage)
                {
                    if (!ok) throw new InvalidOperationException($"Plains replay {name} failed at {stage}");
                }

                var recorded = data.RootElement.GetProperty(name).EnumerateArray()
                    .Select(c => c.EnumerateArray().Select(p =>
                        new LanePose(p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble(), 1, 0)).ToArray()).ToArray();
                Require(ConnectPath.TryFromBeziers(recorded, out var saved), "reading built road");

                // Resolve the tangent offsets along the original mainlines.
                double axisA = Atan2(a.Ty, a.Tx) - turnA, axisB = Atan2(b.Ty, b.Tx) - turnB;
                ConnectPath reference;
                if (radius > 0)
                {
                    Require(PrototypeLoops.TryLimits(a, b, right, radius, roomA, roomB, out var limits,
                        eased, turnA: turnA, turnB: turnB) &&
                        limits.Minimum <= radius && limits.Maximum >= radius, "radius limits");
                    // Even the flat pad varies by hundredths of a millimetre.
                    // Estimate the original slide heights from the adjacent
                    // handles. The game can snap the nodes back to their old
                    // heights. This estimate is only valid on the flat pad.
                    double za = recorded[0][1].Z, zb = recorded[^1][2].Z;
                    Require(grade == 0 && Abs(za - a.Z) < .0001 && Abs(zb - b.Z) < .0001, "test pad elevations");
                    var start = new LanePose(a.X - limits.ShiftA * Cos(axisA), a.Y - limits.ShiftA * Sin(axisA),
                        za, a.Tx, a.Ty);
                    var end = new LanePose(b.X + limits.ShiftB * Cos(axisB), b.Y + limits.ShiftB * Sin(axisB),
                        zb, b.Tx, b.Ty);
                    Require(PrototypeLoops.TrySolve(start, end, radius, right, grade, out reference, eased), "loop");
                }
                else Require(ConnectSolver.TrySolve(a, b, out reference, entryGrade: grade, eased: eased), "curve");

                // Reserve the original node or the combined half-width of
                // the mainline and ramp in the cases that need a slide.
                bool Clear(LanePose p, LanePose end, double axis, double turn, double room)
                {
                    double x = p.X - end.X, y = p.Y - end.Y;
                    if (turn == 0) return room == 0 || x * x + y * y >= 16;
                    double along = Max(0, Abs(x * Cos(axis) + y * Sin(axis)) - (radius > 0 ? 68 : 88));
                    double across = y * Cos(axis) - x * Sin(axis);
                    return along * along + across * across >= 12.1 * 12.1;
                }
                bool Allow(LanePose p) => Clear(p, a, axisA, turnA, roomA) && Clear(p, b, axisB, turnB, roomB);
                Require(NativeFit.TryFit(reference, out var fit, minSpan, Allow), "native fit");
                Require(fit.MaxPositionError < .015 && fit.MaxHeadingError * 180 / PI < .08, "fit to design");
                Require(fit.Segments.Skip(1).All(c => Allow(c.At(0))), "internal nodes");
                LanePose Point(NativePoint p) => new LanePose(p.X, p.Y, p.Z, 1, 0);
                var sections = fit.Segments.Select(c =>
                    new[] { Point(c.A), Point(c.B), Point(c.C), Point(c.D) }).ToArray();
                Require(ConnectPath.TryFromBeziers(sections, out var rebuilt), "fitted cubics");
                double localPlan = 0, localHeight = 0, heading = 0, unchanged = 0;
                int n = (int)Ceiling(saved.Length / .25);
                for (int i = 0; i <= n; ++i)
                {
                    var p = saved.At(saved.Length * i / n);
                    double station = rebuilt.Length * i / n;
                    var q = rebuilt.At(station);
                    // A tighter fit can change total length by millimetres.
                    // Compare across the road, retaining both exact ends.
                    if (i != 0 && i != n)
                        q = rebuilt.At(station + (p.X - q.X) * q.Tx + (p.Y - q.Y) * q.Ty);
                    double d = Sqrt(Pow(p.X - q.X, 2) + Pow(p.Y - q.Y, 2));
                    double h = Abs(p.Z - q.Z);
                    localPlan = Max(localPlan, d);
                    if (name != "return" || saved.Length * i / n > 43) unchanged = Max(unchanged, d);
                    localHeight = Max(localHeight, h);
                    heading = Max(heading, Abs(Atan2(p.Tx * q.Ty - p.Ty * q.Tx, p.Tx * q.Tx + p.Ty * q.Ty)));
                    worst = Max(worst, d);
                    vertical = Max(vertical, h);
                    ++stations;
                }
                Console.WriteLine($"Replay {name,-12} {recorded.Length} built, {sections.Length} fitted, " +
                    $"plan {localPlan:F6} m, height {localHeight:F6} m, heading {heading * 180 / PI:F6} deg");
                // The archived return precedes the short-span refinement.
                // Its first 42 m cubic is now two pieces with a tighter fit.
                Require(Abs(rebuilt.Length - saved.Length) < .01 && localHeight < .001 &&
                    localPlan < .02 && unchanged < .002 && heading * 180 / PI < .1,
                    $"match to saved shape ({unchanged:F6} m on unmodified sections)");
                ++cases;
            }

            var start = Pick(-100, 30, 0);
            var end = Pick(100, -30, 0);
            Replay("rht-suite", start, end, grade: .5, minSpan: 10);
            Replay("lht-suite", start, end, grade: .5, minSpan: 10, eased: true);
            Replay("custom", Pick(-100, 30, -angle), Pick(100, -30, -angle),
                grade: .5, turnA: -angle, turnB: -angle);
            Replay("return", start, end, 80, roomA: 64, roomB: 64);
            // The former switchback capture "scan" is used as a negative control in CrossingTests.
            Replay("slide-free", Pick(-15, -76, 0), Pick(-76.5, -14.5, -PI / 2), 62, roomA: 26, roomB: 12);
            Replay("flyover", Pick(-210, 0, 0), Pick(210, 0, 0), grade: 8);
            Replay("underpass", Pick(-210, 0, 0), Pick(210, 0, 0), grade: -8);
            foreach (int side in new[] { 1, -1 })
            {
                var a = Pick(60, -60 * side, 0);
                var b = Pick(-60, 60 * side, -PI / 2 * side);
                Replay(side > 0 ? "slide-right" : "slide-left", a, b, 127, side > 0, false,
                    turnA: side * angle, turnB: -side * angle, roomA: 29.6, roomB: 29.6);
                double room = side > 0 ? 29.6 : 32.8;
                Replay(side > 0 ? "eased-right" : "eased-custom", a, b, 127, side > 0, true,
                    turnA: side * angle, turnB: -side * angle, roomA: room, roomB: room);
            }
            Console.WriteLine($"{cases} Plains replays, {stations} stations vs built roads, " +
                $"max plan {worst:F6} m, height {vertical:F6} m.");
        }
    }
}
