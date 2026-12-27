// Smoke only. Two shared junctions frame the wooded island in shot 05.
using System;
using System.Collections.Generic;
using Game.Prefabs;
using Game.Tools;
using Noodle.Core;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private HighwayCatalog.Entry GalleryFourLaneHighway()
        {
            var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
            foreach (var road in tool.Highways.Entries)
                if (prefabs.GetPrefabName(road.Prefab) == "Highway Twoway - 4 lanes")
                    return road;
            throw new InvalidOperationException("No stock four-lane two-way highway.");
        }

        private void GalleryDivide()
        {
            var both = GalleryFourLaneHighway();
            var one = tool.Highways.Stock(2);
            if (one == null) throw new InvalidOperationException("Missing stock highway for Divide.");

            // Work in Noodle's east/south plane, following the study's heading.
            const double taper = 150, run = 70, stem = 140, spread = 63;
            var axis = GalleryPath(5, 0);
            var d = math.normalize(axis[axis.Length - 1] - axis[0]);
            var centre = sites[5];
            LanePose At(double s) => new LanePose(centre.x + s * d.x, -centre.z - s * d.z, centre.y, d.x, -d.z);
            float3 Node(LanePose p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
            var split = At(-taper - run / 2);
            double Mean(float[] offsets) => (offsets[0] + offsets[1]) * .5;
            double forward = Mean(both.DrivingOffsets) - Mean(one.DrivingOffsets);
            double backward = Mean(one.DrivingOffsets) - Mean(both.BackwardOffsets);

            // Divide separates the two lane groups with level tapers. Each arm
            // finishes on a straight, ready to be picked at its open end by Merge.
            ParallelFork Divide(double offset)
            {
                if (!ParallelFork.TryCreate(ForkSolver.Offset(split, offset), Math.Sign(offset) * spread - offset,
                    taper, run, 0, null, out var fork, 5, clearJunction: true) || fork.Path.FoldsInsideEdge(one.Width))
                    throw new InvalidOperationException("Could not fit the Divide taper.");
                return fork;
            }
            var outgoing = Divide(forward);
            var incoming = Divide(backward);
            LanePose End(ParallelFork fork) => fork.Path.At(fork.Path.Length);
            if (!ConnectSolver.TrySolve(At(-taper - run / 2 - stem), split, out var entry, straight: true) ||
                !MergeSolver.TryCreate(End(outgoing), End(incoming), forward, backward,
                    taper, stem, 0, 0, 0, null, out var merge, clearJunction: true))
                throw new InvalidOperationException("Could not connect the Divide and Merge highways.");

            IReadOnlyList<NativeSegment> Fit(ConnectPath path, HighwayCatalog.Entry road)
            {
                if (path.FoldsInsideEdge(road.Width) ||
                    !NativeFit.TryFitWithFallback(path, out var fit, NativeFit.PreferredSpan(road.Width)))
                    throw new InvalidOperationException("Could not fit the gallery highway to native curves.");
                return fit.Segments;
            }

            // Keep the physical cubics on the actual lane groups while assigning
            // one common logical node to all three mouths at each end.
            void Add(HighwayCatalog.Entry road, IReadOnlyList<NativeSegment> pieces, bool returning,
                float3 junction, bool atStart)
            {
                bool reverse = road.Reverse != returning;
                for (int i = 0; i < pieces.Count; i++)
                {
                    var part = pieces[reverse ? pieces.Count - 1 - i : i];
                    GalleryAdd(road.Prefab, RoadPlan.Cubic(part, reverse));
                    var course = courses[courses.Count - 1];
                    if (i != 0) course.m_StartPosition.m_Flags &= ~CoursePosFlags.IsFirst;
                    else if (atStart != reverse) course.m_StartPosition.m_Position = junction;
                    if (i != pieces.Count - 1) course.m_EndPosition.m_Flags &= ~CoursePosFlags.IsLast;
                    else if (atStart == reverse) course.m_EndPosition.m_Position = junction;
                    courses[courses.Count - 1] = course;
                }
            }
            Add(both, Fit(entry, both), false, Node(split), false);
            Add(one, outgoing.Segments, false, Node(split), true);
            Add(one, incoming.Segments, true, Node(split), true);
            Add(one, Fit(merge.Approach, one), false, Node(merge.Junction), false);
            Add(one, Fit(merge.Return, one), true, Node(merge.Junction), false);
            Add(both, Fit(merge.Stem, both), false, Node(merge.Junction), true);
        }
    }
}
