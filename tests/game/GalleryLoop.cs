// Smoke only. An elevated stub and a real lane gain, on the same side of
// the crossing as the bend. Leave the entire ramp to Connect's Curve mode.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private float3 GalleryA => GalleryPoint(7, 356, 286, 10);
        private float3 GalleryB => GalleryPoint(7, 457, 368);

        private void GalleryLoop()
        {
            float3 P(float x, float y, float h = 0) => GalleryPoint(7, x, y, h);
            void Line(int lanes, float3 a, float3 b) => GalleryAdd(lanes, NetUtils.StraightCurve(a, b));
            // Hold the median edge across the lane gain. The two narrow
            // lanes share their world positions with lanes 1 and 2 on B.
            var gain = GalleryB;
            var narrow = tool.Highways.Stock(2);
            var wide = tool.Highways.Stock(3);
            float delta = (float)ParallelFork.ThroughOffset(wide.Width, narrow.Width, true);
            var shift = new float3(0, 0, delta);
            int[] x = { -190, 40, 256, 457, 650, 840, 1040, 1190 };
            for (int i = 1; i < x.Length; ++i)
            {
                bool before = i > 3;
                var offset = before ? shift : float3.zero;
                Line(before ? 2 : 3, P(x[i], 368) + offset, P(x[i-1], 368) + offset);
                if (i == 4)
                {
                    var course = courses[courses.Count - 1];
                    course.m_EndPosition.m_Position = gain;
                    courses[courses.Count - 1] = course;
                }
                Line(2, P(x[i-1], 400), P(x[i], 400));
            }

            // Leave room for both highways between the bridge piers.
            Line(1, P(356, 602, 10), P(356, 442, 10));
            Line(1, P(356, 442, 10), GalleryA);
            Line(1, P(-225, 134, 10), P(-24, 134, 10));
            Line(1, P(-24, 134, 10), P(176, 134, 10));
            LanePose Pose(float3 p, double u, double v) => new LanePose(p.x, -p.z, p.y, u, v);
            if (!ConnectSolver.TrySolve(Pose(P(176, 134, 10), 1, 0), Pose(P(336, 294, 10), 0, 1),
                out var turn) || !NativeFit.TryFit(turn, out var fit))
                throw new InvalidOperationException("Could not curve the other deck.");
            foreach (var part in fit.Segments) GalleryAdd(1, RoadPlan.Cubic(part, false));
            Line(1, P(336, 294, 10), P(336, 442, 10));
            Line(1, P(336, 442, 10), P(336, 602, 10));
            for (int y = -110; y < 590; y += 110)
                Line(2, P(y + 459, y, 10), P(y + 569, y + 110, 10));
        }

        private void DrawGalleryLoop()
        {
            tool.Command("road-" + tool.Highways.Standard[0]);
            var a = GalleryA;
            var b = GalleryB;
            if (!HighwayLanes.TryPick(EntityManager, AtEnd(a, false), a, out var from, out string why, true, left))
                throw new Exception("Could not pick the upper deck: " + why);
            if (!HighwayLanes.TryPick(EntityManager, AtEnd(b, true), b + new float3(0,0,4),
                    out var join, out why, false, left) || join.Transition == null)
                throw new Exception("Could not pick the new lane: " + why);
            if (join.NearestLane != 3 || math.abs(join.Transition.Correction(true)) > .01)
                throw new Exception("The surface lane gain is misaligned.");
            tool.Session.Pick(from);
            var hover = tool.Session.Candidate(join);
            if (hover.Loop || hover.Path == null) throw new Exception("No Curve on hover: " + hover.Error);
            tool.Session.Pick(join);
            if (tool.Session.Loop || tool.Session.LaneB != 3 || tool.Session.Path == null)
                throw new Exception("Expected an automatic return to lane 3: " + tool.Session.Error);
            Mod.Log.Info($"PASS Curve on hover and pick, lane {join.NearestLane}, correction {join.Transition.Correction(true)}");
        }

        private void CheckGalleryHighway()
        {
            // Check the actual westbound driving lanes on both sides of
            // the joint, including the far side of the next shared node.
            var pieces = new List<HighwayLanes.Piece>();
            int lanes = 0;
            float worst = 0;
            using var list = roads.ToEntityArray(Allocator.Temp);
            foreach (var id in list)
            {
                var axis = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                if (axis.a.x <= axis.d.x || math.abs(axis.a.z - GalleryB.z) > 3 ||
                    math.abs(axis.d.z - GalleryB.z) > 3 || math.abs(axis.a.x - GalleryB.x) > 390) continue;
                pieces.Clear();
                if (!HighwayLanes.ReadLanes(EntityManager, id, pieces, null)) continue;
                foreach (var lane in pieces)
                {
                    ++lanes;
                    for (int j = 0; j <= 10; j++)
                    {
                        float z = MathUtils.Position(lane.Curve, .1f * j).z - GalleryB.z;
                        worst = math.max(worst, math.min(math.abs(z + 4), math.min(math.abs(z), math.abs(z - 4))));
                    }
                }
            }
            Mod.Log.Info($"Westbound lane alignment over {lanes} pieces, max offset {worst:F4} m");
            if (lanes < 12 || worst > .05f) throw new Exception("Westbound through lanes are misaligned.");
        }
    }
}
