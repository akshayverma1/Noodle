using Colossal.Mathematics;
using Noodle.Core;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal static class JunctionGrade
    {
        internal static float EndRadius(float width) => math.max(4f, width * .5f);

        internal static float2 Heading(Bezier4x3 c) => math.normalizesafe(c.b.xz - c.a.xz);

        // Both curves point out of the junction. Project the branch onto
        // the actual fitted road, so a downhill exit and the two sides of
        // a crest have the correct sign even on reversed one-way roads.
        internal static bool TryMatch(Bezier4x3 main, float mainWidth, Bezier4x3 branch, float branchWidth,
            out Bezier4x3 matched, out bool followNode)
        {
            matched = branch;
            followNode = false;
            float cosine = math.dot(Heading(main), Heading(branch));
            if (cosine <= math.cos(math.radians(45f))) return false;

            // The near edge of the ramp projects across the main road by
            // its half-width times cos(angle). The 20% allowance for the
            // game's junction cut comes from the in-game Spacing sweep.
            float clearance = 1.2f * (mainWidth * .5f + EndRadius(branchWidth) * cosine);
            float distance = MathUtils.Distance(main.xz, branch.d.xz, out float t);
            bool crowded = distance < clearance;
            if (!crowded && MathUtils.Distance(branch.xz, main.d.xz, out _) >= clearance) return false;

            float3 end = MathUtils.Position(main, t);
            float3 tangent = MathUtils.Tangent(main, t);
            var result = branch;
            result.b.y = branch.a.y + Rise(main.b - main.a, branch.b.xz - branch.a.xz);
            result.d.y = branch.a.y + (end.y - main.a.y);
            result.c.y = result.d.y + Rise(tangent, branch.c.xz - branch.d.xz);
            // A mismatch at the mouth alone needs no edit beyond the first node.
            followNode = crowded && math.max(math.abs(result.c.y - branch.c.y), math.abs(result.d.y - branch.d.y))
                > NativeFit.HeightTolerance;
            if (!followNode && math.abs(result.b.y - branch.b.y) <= NativeFit.HeightTolerance) return false;
            matched = result;
            return true;
        }

        internal static float Rise(float3 tangent, float2 offset) =>
            tangent.y * math.dot(tangent.xz, offset) / math.max(.000001f, math.lengthsq(tangent.xz));
    }
}
