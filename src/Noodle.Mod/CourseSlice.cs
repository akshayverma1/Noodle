using Colossal.Mathematics;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A bridge portal can divide one horizontal cubic into two or more roads.
    // Determine the exact interval by its endpoints, then independently check
    // both horizontal controls. A crossing or a nearby road is not a match.
    internal static class CourseSlice
    {
        // At a balanced fork the physical mouth follows the outside lane.
        // Cities can recenter it on the logical node and refit the tangent.
        // The adjoining course still has to meet the same interior endpoint.
        internal static bool Fork(Bezier4x3 path, Bezier4x3 piece, float startWidth, float endWidth) =>
            (startWidth > 0 || endWidth > 0) &&
            math.distance(path.a.xz, piece.a.xz) <= math.max(.025f, startWidth * .5f) &&
            math.distance(path.d.xz, piece.d.xz) <= math.max(.025f, endWidth * .5f);

        private static float Parameter(Bezier4x2 path, float2 p)
        {
            if (math.distancesq(p, path.a) < 1e-5f) return 0;
            if (math.distancesq(p, path.d) < 1e-5f) return 1;
            MathUtils.Distance(path, p, out float t);
            // Recenter before refining to retain precision near map edges.
            var local = new Bezier4x2(path.a - p, path.b - p, path.c - p, path.d - p);
            for (int i = 0; i < 4; ++i)
            {
                var tangent = MathUtils.Tangent(local, t);
                float speed2 = math.lengthsq(tangent);
                if (speed2 < 1e-8f) break;
                t = math.saturate(t - math.dot(MathUtils.Position(local, t), tangent) / speed2);
            }
            return t;
        }

        internal static bool Match(Bezier4x3 path, Bezier4x3 piece, out float2 interval, out Bezier4x3 expected)
        {
            interval = default;
            expected = default;
            var plane = path.xz;
            var a = piece.a.xz;
            var b = piece.d.xz;
            var bounds = MathUtils.Expand(MathUtils.Bounds(plane), .025f);
            if (math.any(math.min(a, b) < bounds.min) || math.any(math.max(a, b) > bounds.max)) return false;
            interval = new float2(Parameter(plane, a), Parameter(plane, b));
            if (!(interval.x < interval.y)) return false;
            expected = interval.x == 0 && interval.y == 1 ? path : MathUtils.Cut(path, interval);
            return math.distance(expected.a.xz, a) < .025f && math.distance(expected.d.xz, b) < .025f &&
                math.distance(expected.b.xz, piece.b.xz) < .05f && math.distance(expected.c.xz, piece.c.xz) < .05f;
        }
    }
}
