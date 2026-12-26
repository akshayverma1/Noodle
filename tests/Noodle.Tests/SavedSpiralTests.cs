using System;
using System.IO;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    // The city stores cubics. Compare the actual five saved sections with
    // the continuous spiral fit of the original road in CopySmoke, including
    // the interior where the two representations can differ most.
    internal static class SavedSpiralTests
    {
        private static NativeSegment[] ReadSurvey()
        {
            using var data = new BinaryReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Plains-0.8.routes")));
            if (data.ReadInt32() != 2) throw new InvalidDataException("Route archive version");
            int count = data.ReadInt32();
            for (int i = 0; i < count; ++i)
            {
                data.ReadString();
                string name = data.ReadString();
                data.ReadInt32();
                int sections = data.ReadInt32();
                if (name != "spiral-source")
                {
                    data.BaseStream.Seek(48L * sections, SeekOrigin.Current);
                    continue;
                }
                if (sections != 5) throw new InvalidDataException("Expected five sections in the saved bow");
                var saved = new NativeSegment[sections];
                LanePose ReadPoint()
                {
                    double x = data.ReadSingle(), height = data.ReadSingle(), z = data.ReadSingle();
                    return new LanePose(x, -z, height, 1, 0);
                }
                for (int j = 0; j < sections; ++j)
                    saved[j] = new NativeSegment(new[] { ReadPoint(), ReadPoint(), ReadPoint(), ReadPoint() });
                return saved;
            }
            throw new InvalidDataException("Missing fitted road");
        }

        internal static void Run()
        {
            var saved = ReadSurvey();
            var origin = saved[0].At(0);
            var nodes = new LanePose[6];
            var source = new LanePose[5][];
            for (int i = 0; i < nodes.Length; i++)
            {
                double Y(int j) => origin.Y - (j == 2 || j == 3 ? 18 : 0);
                LanePose Point(double x, double y) => new LanePose(x, y, origin.Z, 1, 0);
                nodes[i] = Point(origin.X + 56 * i, Y(i));
                if (i == 0) continue;
                var a = nodes[i - 1];
                var b = nodes[i];
                LanePose Interior(double t) => Point(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
                source[i - 1] = new[] { a, Interior(1.0 / 3), Interior(2.0 / 3), b };
            }
            if (!ThroughSolver.TrySmooth(nodes, 0, false, false, null, null, out _, out var design, source, 160))
                throw new Exception("Cannot fit saved survey");
            double maxOffset = 0, maxAngle = 0, maxCurvature = 0, maxJump = 0;
            const int steps = 1024;
            for (int i = 0; i < saved.Length; i++)
            {
                var c = saved[i];
                double start = i == 0 ? 0 : design.EndStation(i-1);
                double length = design.EndStation(i) - start;
                if (i > 0)
                    maxJump = Max(maxJump, Abs(saved[i - 1].At(1).Curvature - c.At(0).Curvature));
                // Match by fraction of arclength, independent of handle length.
                var distance = new double[steps + 1];
                LanePose previous = c.At(0);
                for (int j = 1; j <= steps; j++)
                {
                    var p = c.At((double)j / steps);
                    distance[j] = distance[j - 1] + p.DistanceTo(previous);
                    previous = p;
                }
                for (int j = 0; j <= steps; j++)
                {
                    var a = c.At((double)j / steps);
                    var b = design.At(start + length * (distance[j] / distance[steps]));
                    maxOffset = Max(maxOffset, a.DistanceTo(b));
                    maxAngle = Max(maxAngle, Abs(Atan2(a.Tx * b.Ty - a.Ty * b.Tx, a.Tx * b.Tx + a.Ty * b.Ty)) * 180 / PI);
                    maxCurvature = Max(maxCurvature, Abs(a.Curvature - b.Curvature));
                }
            }
            if (!(maxOffset < .003 && maxAngle < .01 && maxCurvature < .00002 && maxJump < .000001))
                throw new Exception($"Saved bow departed from its clothoid fit. Position {maxOffset} m, " +
                    $"heading {maxAngle} degrees, curvature {maxCurvature} /m, jump at join {maxJump} /m.");
            Console.WriteLine($"Saved spiral {saved.Length * (steps + 1)} samples. Maximum deviations {1000 * maxOffset:F3} mm, " +
                $"{maxAngle:F6} degrees, {1000 * maxCurvature:F5} /km. Largest join step {1000 * maxJump:F5} /km.");
        }
    }
}
