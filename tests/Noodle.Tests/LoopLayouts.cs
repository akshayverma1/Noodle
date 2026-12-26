using Noodle.Core;
using System;
using static System.Math;

namespace Noodle.Testing
{
    // Use the same deterministic geometry stream in the numerical tests
    // and in the game adapter's endpoint and radius controls.
    internal static class LoopLayouts
    {
        internal static (LanePose a, LanePose b, double half, bool eased, bool over, double ratio)[] Generate(int layouts)
        {
            var random = new Random(176893);
            double Next(double low, double high) => low + (high - low) * random.NextDouble();
            var samples = new (LanePose a, LanePose b, double half, bool eased, bool over, double ratio)[layouts];
            for (int i = 0; i < layouts; i++)
            {
                double half = 1 + 2 * random.Next(1, 7), x = Next(-340, 340), y = Next(-280, 280);
                double t0 = Next(-PI, PI), t1 = Next(-PI, PI);
                var a = new LanePose(0, 0, 0, Cos(t0), Sin(t0), i % 7 == 0 ? Next(-.01, .01) : 0);
                var b = new LanePose(x, y, Next(-10, 10), Cos(t1), Sin(t1), i % 5 == 0 ? Next(-.007, .007) : 0);
                bool eased = i % 2 == 0, over = i % 3 == 0;
                double ratio = i % 4 == 0 ? LoopSolver.SpiralRatio : Round(Next(.1, 1.25), 2);
                samples[i] = (a, b, half, eased, over, ratio);
            }
            return samples;
        }
    }
}
