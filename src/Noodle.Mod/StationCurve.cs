using System;
using Colossal.Mathematics;
using Noodle.Core;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Horizontal resectioning for Slope. Stay on the survey and preserve
    // tangents at the new endpoints. Never replace a bend with its chord.
    internal static class StationCurve
    {
        private static int Locate(double[] x, double d, bool departing)
        {
            int i = Array.BinarySearch(x, d);
            return i < 0 ? ~i - 1 : Math.Max(0, Math.Min(x.Length - 2, departing ? i : i - 1));
        }

        private static float Parameter(Bezier4x3 c, double at, double length)
        {
            if (at <= 0) return 0;
            if (at >= length) return 1;
            float lo = 0, hi = 1;
            for (int i = 0; i < 20; ++i)
            {
                float t = (lo + hi) * .5f;
                if (MathUtils.Length(MathUtils.Cut(c, new float2(0, t)).xz) < at) lo = t;
                else hi = t;
            }
            return (lo + hi) * .5f;
        }

        internal static float3 Position(RoadRun chain, double[] x, double at)
        {
            int i = Locate(x, at, true);
            var axis = chain.Axis(i);
            return MathUtils.Position(axis, Parameter(axis, at - x[i], x[i + 1] - x[i]));
        }

        internal static bool TryFit(RoadRun chain, double[] x, double from, double to, out Bezier4x3 c, bool bestFit = false)
        {
            int first = Locate(x, from, true), last = Locate(x, to, false);
            var a = chain.Axis(first);
            var b = chain.Axis(last);
            float u = Parameter(a, from - x[first], x[first + 1] - x[first]);
            float v = Parameter(b, to - x[last], x[last + 1] - x[last]);
            if (first == last)
            {
                c = u == 0 && v == 1 ? a : MathUtils.Cut(a, new float2(u, v));
                return true;
            }

            var start = MathUtils.Position(a, u);
            var end = MathUtils.Position(b, v);
            float2 d1 = math.normalizesafe(MathUtils.Tangent(a.xz, u));
            float2 d2 = math.normalizesafe(MathUtils.Tangent(b.xz, v));
            float length = (float)(to - from);
            float chord = math.distance(start.xz, end.xz);
            c = new Bezier4x3(start, start, end, end);
            if (!(chord > .001f)) return false;

            // Least squares for both handle lengths, reprojecting the
            // survey samples each iteration to avoid assuming uniform t.
            const int samples = 16;
            var points = new float2[samples];
            var ts = new float[samples];
            for (int i = 1; i < samples; i++)
            {
                ts[i] = (float)i / samples;
                double d = from + (to - from) * ts[i];
                int k = Locate(x, d, true);
                var axis = chain.Axis(k);
                points[i] = MathUtils.Position(axis.xz, Parameter(axis, d - x[k], x[k+1] - x[k]));
            }
            for (int pass = 0; pass < 4; ++pass)
            {
                float xx = 0, yy = 0, xy = 0, ax = 0, ay = 0;
                for (int i = 1; i < samples; ++i)
                {
                    float t = ts[i], s = 1 - t;
                    var p = points[i] - start.xz - (end.xz - start.xz) * (t * t * (3 - 2 * t));
                    var one = d1 * (3 * t * s * s);
                    var two = -d2 * (3 * t * t * s);
                    xx += math.dot(one, one);
                    yy += math.dot(two, two);
                    xy += math.dot(one, two);
                    ax += math.dot(p, one);
                    ay += math.dot(p, two);
                }
                float det = xx * yy - xy * xy;
                float left = det > 1e-6f ? (ax * yy - ay * xy) / det : chord / 3;
                float right = det > 1e-6f ? (ay * xx - ax * xy) / det : chord / 3;
                if (!(left > 0 && right > 0 && left < length && right < length))
                {
                    if (!bestFit) return false;
                    left = right = chord / 3;
                }
                c.b.xz = start.xz + d1 * left;
                c.c.xz = end.xz - d2 * right;
                if (bestFit)
                {
                    // Carry the grade of the original road into the fitted span.
                    var t1 = MathUtils.Tangent(a, u);
                    var t2 = MathUtils.Tangent(b, v);
                    c.b.y = start.y + left * t1.y / math.max(.0001f, math.length(t1.xz));
                    c.c.y = end.y - right * t2.y / math.max(.0001f, math.length(t2.xz));
                }
                float error = 0;
                for (int i = 1; i < samples; i++)
                    error = math.max(error, MathUtils.Distance(c.xz, points[i], out ts[i]));
                if (error < .012f || pass == 3 && error <= NativeFit.PositionTolerance) return true;
            }
            return bestFit;
        }
    }
}
