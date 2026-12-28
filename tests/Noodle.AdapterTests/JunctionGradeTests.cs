using Colossal.Mathematics;
using Game.Net;
using Noodle.Mod;
using Unity.Mathematics;
using static Noodle.AdapterTests.Program;

namespace Noodle.AdapterTests
{
    internal static class JunctionGradeTests
    {
        internal static void Run()
        {
            var junction = new float3(170, 112, -65);
            Bezier4x3 Main(float length, float grade = .25f) =>
                NetUtils.StraightCurve(junction, junction + new float3(length, length * grade, 0));
            Bezier4x3 Branch(float length, float degrees, float offset = 0, float grade = 0)
            {
                math.sincos(math.radians(degrees), out float sin, out float cos);
                var mouth = junction - new float3(0, 0, offset);
                return NetUtils.StraightCurve(mouth, mouth + length * new float3(cos, grade, -sin));
            }
            bool Matches(Bezier4x3 branch, Bezier4x3 result, float grade)
            {
                bool Point(float3 p, float3 q) => p.xz.Equals(q.xz) &&
                    math.abs(q.y - (junction.y + grade * (p.x - junction.x))) < .01f;
                return Point(branch.a, result.a) && Point(branch.b, result.b) &&
                    Point(branch.c, result.c) && Point(branch.d, result.d);
            }

            // First continuous pavement in the in-game 25% grade sweep.
            // Length is horizontal distance to the first node, not 3D length.
            var main = Main(80);
            foreach (var (width, length, clear) in new[]
            {
                (12, 40, 18), (12, 60, 12), (12, 80, 9),
                (24, 40, 28), (24, 60, 19), (24, 80, 14)
            })
            {
                var crowded = Branch(length, clear - 1);
                Check(JunctionGrade.TryMatch(main, width, crowded, 8, out var result, out bool follow) &&
                    follow && Matches(crowded, result, .25f) &&
                    !JunctionGrade.TryMatch(main, width, Branch(length, clear), 8, out _, out _),
                    $"Slope on a {width} m road with a {length} m branch protects {clear - 1} degrees and leaves {clear} alone");
            }

            var inside = Branch(40, 12, 2);
            Check(JunctionGrade.TryMatch(main, 12, inside, 8, out var offset, out var move) &&
                move && Matches(inside, offset, .25f) &&
                !JunctionGrade.TryMatch(main, 12, Branch(40, 12, 6), 8, out _, out _),
                "Slope measures clearance from the actual offset branch mouth");

            var mouthOnly = offset;
            mouthOnly.b.y = junction.y;
            Check(JunctionGrade.TryMatch(main, 12, mouthOnly, 8, out var repaired, out bool extend) &&
                !extend && Matches(mouthOnly, repaired, .25f),
                "A crowded branch with only its mouth off grade needs no change beyond the first node");

            var left = Branch(40, -10);
            Check(JunctionGrade.TryMatch(Main(80, -.25f), 12, left, 8, out var downhill, out _) &&
                Matches(left, downhill, -.25f) &&
                !JunctionGrade.TryMatch(Main(80, -.25f), 12, downhill, 8, out _, out _),
                "A downhill fork follows the projected grade once and keeps its horizontal alignment");

            var climbing = Branch(40, 10, grade: .25f);
            Check(JunctionGrade.TryMatch(Main(80, 0), 12, climbing, 8, out var level, out _) &&
                Matches(climbing, level, 0) &&
                !JunctionGrade.TryMatch(Main(80, 0), 12, Branch(40, 10, grade: .001f), 8, out _, out _),
                "A level road protects a climbing branch and ignores a four-centimetre difference");

            // y = 8t². The through road is level at the junction but the
            // overlapping pavement climbs before the first ramp node.
            var eased = Main(80, .1f);
            eased.b.y = junction.y;
            eased.c.y = junction.y + 8f / 3;
            var flat = Branch(40, 10);
            float t = (flat.d.x - junction.x) / 80;
            Check(JunctionGrade.TryMatch(eased, 12, flat, 8, out var curved, out bool carry) && carry &&
                curved.b.y == junction.y && math.abs(curved.d.y - junction.y - 8 * t * t) < .01f &&
                math.abs(curved.d.y - curved.c.y - .2f * t * (flat.d.x - flat.c.x)) < .01f,
                "A branch follows the eased height and tangent past a stationary junction");

            var longBranch = Branch(80, 12);
            Check(JunctionGrade.TryMatch(Main(40), 12, longBranch, 8, out var near, out bool far) &&
                !far && near.b.xz.Equals(longBranch.b.xz) &&
                math.abs(near.b.y - junction.y - .25f * (near.b.x - junction.x)) < .01f,
                "A short through road needs a matched mouth without moving the distant branch node");

            var point = new Bezier4x3(junction, junction, junction, junction);
            Check(!JunctionGrade.TryMatch(main, 24, Branch(16, 60), 8, out _, out _) &&
                !JunctionGrade.TryMatch(main, 24, Branch(16, 90), 8, out _, out _) &&
                !JunctionGrade.TryMatch(main, 12, point, 8, out _, out _) &&
                !JunctionGrade.TryMatch(point, 12, left, 8, out _, out _),
                "Slope leaves ordinary intersections and missing tangents alone");
        }
    }
}
