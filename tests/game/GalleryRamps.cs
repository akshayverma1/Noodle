// Smoke only. Two opposite right-side merges onto a four-lane, two-way highway.
using System;
using Game.Net;
using Game.Tools;
using Noodle.Core;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private void GalleryRamps()
        {
            var path = GalleryPath(6, 0);
            var axis = math.normalize(path[path.Length - 1] - path[0]);
            var right = new float3(axis.z, 0, -axis.x);
            var wide = GalleryFourLaneHighway();
            var through = tool.Highways.Variant(wide.Prefab, 1, 2)
                ?? throw new InvalidOperationException("Missing 1+2 highway for the two merges.");
            var ramp = tool.Highways.Stock(1);
            float3 At(float s, float offset = 0) => sites[6] + s * axis + offset * right;
            LanePose Pose(float3 p, float3 d) => new LanePose(p.x, -p.z, p.y, d.x, -d.z);
            const float joint = 32;
            GalleryAdd(wide.Prefab, NetUtils.StraightCurve(At(-joint), At(joint)));
            foreach (int sign in new[] { -1, 1 })
            {
                // Work in the incoming driver's frame at each end. The other
                // direction keeps both lanes straight across this junction.
                var node = At(sign * joint);
                var outward = axis * sign;
                float3 Approach(float distance, float shift) => At(sign * distance, -sign * shift);
                void Mouth(bool reverse)
                {
                    var course = courses[courses.Count - 1];
                    if (!reverse) course.m_EndPosition.m_Position = node;
                    else course.m_StartPosition.m_Position = node;
                    course.m_StartPosition.m_Flags |= CoursePosFlags.DisableMerge;
                    course.m_EndPosition.m_Flags |= CoursePosFlags.DisableMerge;
                    courses[courses.Count - 1] = course;
                }
                float shift = (float)through.ShiftFrom(wide, wide.Width, wide.Reverse, through.Reverse, true);
                float3 a = Approach(joint, shift), b = Approach(158, shift), c = Approach(340, shift);
                GalleryAdd(through.Prefab, through.Reverse ? NetUtils.StraightCurve(a, b) : NetUtils.StraightCurve(b, a));
                Mouth(through.Reverse);
                GalleryAdd(through.Prefab, through.Reverse ? NetUtils.StraightCurve(b, c) : NetUtils.StraightCurve(c, b));
                double lane = ParallelFork.OutsideLane(wide.DrivingOffsets, true);
                double near = ParallelFork.ConnectorOffset(lane, ramp.DrivingOffsets, true);
                double far = ParallelFork.BranchOffset(wide.Width, through.Width, ramp.Width, 0, true, shift);
                const float taper = 120, run = 48, reach = 108;
                // Fit both connectors away from the highway, then reverse
                // every piece for traffic coming from the curved end.
                if (!ParallelFork.TryCreate(ForkSolver.Offset(Pose(node, outward), -near),
                    near - far, taper, run, 0, 0, out var fork, 0, clearJunction: true))
                    throw new InvalidOperationException("Could not fit parallel ramp.");
                for (int j = 0; j < fork.Segments.Count; ++j)
                {
                    GalleryAdd(ramp.Prefab, RoadPlan.Cubic(fork.Segments[j], true));
                    if (j == 0) Mouth(false);
                }
                parallelRuns.Add(courses[courses.Count - 1].m_Curve);
                var lead = fork.Path.At(fork.Path.Length);
                const float angle = 72 * math.PI / 180;
                var exit = Pose(Approach(joint + taper + run + reach, (float)far + reach * math.tan(angle / 2)),
                    sign * (axis * math.cos(angle) - right * math.sin(angle)));
                if (!ConnectSolver.TrySolve(lead, exit, out var bend, transition: .28) ||
                    !NativeFit.TryFit(bend, out var fit))
                    throw new InvalidOperationException("Could not fit ramp turn.");
                foreach (var section in fit.Segments) GalleryAdd(ramp.Prefab, RoadPlan.Cubic(section, true));
                var end = new float3((float)exit.X, (float)exit.Z, -(float)exit.Y);
                var beyond = end + 48 * new float3((float)exit.Tx, 0, -(float)exit.Ty);
                GalleryAdd(ramp.Prefab, NetUtils.StraightCurve(beyond, end));
            }
        }
    }
}
