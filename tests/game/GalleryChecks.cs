// Smoke only. Check the roads the game actually created before photographing them.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private readonly List<Bezier4x3> parallelRuns = new List<Bezier4x3>();

        // Sample the two actual roads, including any sections divided by
        // the game. The ramp and the through road must meet shoulder to shoulder.
        private void GalleryCheckGaps(int shot)
        {
            if (parallelRuns.Count != (shot == 1 ? 8 : 2)) throw new Exception("Missing parallel run.");
            using var list = roads.ToEntityArray(Allocator.Temp);
            float worst = 0;
            foreach (var run in parallelRuns)
            foreach (float t in new[] { .25f, .50f, .75f })
            {
                var at = MathUtils.Position(run, t).xz;
                float first = float.MaxValue, second = float.MaxValue;
                float widthA = 0, widthB = 0;
                foreach (var id in list)
                {
                    var axis = EntityManager.GetComponentData<Curve>(id).m_Bezier.xz;
                    float distance = MathUtils.Distance(axis, at, out float u);
                    if (distance >= second || distance > 16) continue;
                    // At a quarter of the 48 m run the next ramp section is
                    // 12 m along the road, as close as the highway is across
                    // it. Count only projections across the parallel run.
                    float2 delta = MathUtils.Position(axis, u) - at;
                    if (math.abs(math.dot(delta, math.normalizesafe(run.d.xz - run.a.xz))) > .1f) continue;
                    var prefab = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                    float width = EntityManager.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth;
                    if (distance < first)
                    {
                        second = first;
                        widthB = widthA;
                        first = distance;
                        widthA = width;
                    }
                    else { second = distance; widthB = width; }
                }
                if (shot == 6) Mod.Log.Info($"Ramp at {at}: road widths {widthA}/{widthB}, centre distances {first:F4}/{second:F4}");
                worst = math.max(worst, math.max(first, math.abs(second - (widthA + widthB) * .5f)));
            }
            Mod.Log.Info($"Gallery {shot} checked {parallelRuns.Count} parallel runs, max shoulder error {worst:F4} m");
            if (worst > .025f) throw new Exception("The parallel shoulders did not meet.");
        }

        // The two one-lane ramps share pavement inside the junction. Beyond
        // that mouth, measure to the nearest point on the other ramp. Checking
        // only the end positions misses a brief overlap on the eastern merge.
        private static float GalleryRampClearance(HighwaySection a, HighwaySection b, float2 junction)
        {
            float gap = float.MaxValue;
            for (int k = 0; k <= 96; ++k)
            {
                var p = MathUtils.Position(a.Axis, k / 96f).xz;
                if (math.distancesq(junction, p) < 32 * 32) continue;
                float distance = MathUtils.Distance(b.Axis.xz, p, out _);
                gap = math.min(gap, distance - .5f * (a.Width + b.Width));
            }
            if (gap == float.MaxValue) throw new Exception("Ramp too short to check outside the junction.");
            return gap;
        }

        private void GalleryCheckForks(int shot)
        {
            // Use the staged extent only to isolate this site. Junctions may
            // move when the game joins several off-centre road mouths.
            var centre = sites[shot].xz;
            float2 extent = new float2(0);
            foreach (var course in courses)
            {
                extent = math.max(extent, math.abs(course.m_StartPosition.m_Position.xz - centre));
                extent = math.max(extent, math.abs(course.m_EndPosition.m_Position.xz - centre));
            }
            var seen = new HashSet<Entity>();
            int splits2 = 0, merges2 = 0, splits4 = 0, merges4 = 0, divided = 0, onRamps = 0;
            void Check(Entity node)
            {
                if (!seen.Add(node)) return;
                int degree = HighwaySection.Degree(EntityManager, node);
                if (degree < 3) return;
                var offset = EntityManager.GetComponentData<Node>(node).m_Position.xz - centre;
                if (math.any(math.abs(offset) > extent + 12f)) return;
                string label = $"Gallery {shot} junction {node.Index} at {offset}";
                if (degree != 3) throw new InvalidOperationException($"{label} has {degree} arms.");

                // Count physical driving lanes relative to the junction,
                // independently of the order and storage direction of its edges.
                var arms = new (int In, int Out)[3];
                var edges = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                HighwaySection firstRamp = null;
                Entity ramp = Entity.Null, centreSection = Entity.Null;
                for (int i = 0; i < arms.Length; ++i)
                {
                    var edge = edges[i].m_Edge;
                    var road = HighwaySection.Read(EntityManager, edge);
                    if (road == null || (road.Ends.m_Start == node) == (road.Ends.m_End == node))
                        throw new InvalidOperationException($"{label} has an invalid road arm {edge.Index}.");
                    arms[i] = road.Ends.m_Start == node
                        ? (road.Backward, road.Forward) : (road.Forward, road.Backward);
                    if (shot == 6)
                    {
                        if (arms[i] == (1, 0)) ramp = edge;
                        if (arms[i] == (2, 2)) centreSection = edge;
                    }
                    if (shot != 1 || road.Forward + road.Backward != 1) continue;
                    if (firstRamp == null) { firstRamp = road; continue; }
                    float2 junction = centre + offset;
                    float gap = math.min(GalleryRampClearance(firstRamp, road, junction),
                        GalleryRampClearance(road, firstRamp, junction));
                    Mod.Log.Info($"{label} ramp clearance outside 32 m: {gap:F2} m");
                    if (gap < -.025f) throw new InvalidOperationException($"{label} has overlapping ramp shoulders.");
                }
                Array.Sort(arms);
                string counts = $"lanes (in, out) {arms[0]} {arms[1]} {arms[2]}";
                if (shot == 5 && arms[0] == (0, 2) && arms[1] == (2, 0) && arms[2] == (2, 2)) ++divided;
                else if (shot == 6 && arms[0] == (1, 0) && arms[1] == (1, 2) && arms[2] == (2, 2))
                {
                    // Both on-ramps feed the outside lane of the central two-way highway.
                    if (!RouteProbe.Check(EntityManager, ramp, centreSection, out var report,
                        requiredPair: left ? "A1->B1" : "A1->B2", both: true,
                        corridor: new List<Entity> { ramp, node, centreSection }))
                        throw new InvalidOperationException($"{label} has no outside-lane merge. {report}");
                    Mod.Log.Info($"{label} on-ramp {report}");
                    ++onRamps;
                }
                else if (shot == 1 && arms[0] == (0, 1) && arms[1] == (0, 1) && arms[2] == (2, 0)) ++splits2;
                else if (shot == 1 && arms[0] == (0, 2) && arms[1] == (1, 0) && arms[2] == (1, 0)) ++merges2;
                else if (shot == 1 && arms[0] == (0, 2) && arms[1] == (0, 2) && arms[2] == (4, 0)) ++splits4;
                else if (shot == 1 && arms[0] == (0, 4) && arms[1] == (2, 0) && arms[2] == (2, 0)) ++merges4;
                else throw new InvalidOperationException($"{label} has unexpected {counts}.");
                Mod.Log.Info($"{label} {counts}");
            }

            using (var list = roads.ToEntityArray(Allocator.Temp))
            foreach (var id in list)
            {
                var edge = EntityManager.GetComponentData<Edge>(id);
                Check(edge.m_Start);
                Check(edge.m_End);
            }
            int expectedTurbine = shot == 1 ? 4 : 0;
            string summary = $"Gallery {shot} forks: 2-lane splits/merges {splits2}/{merges2}, " +
                $"4-lane splits/merges {splits4}/{merges4}, two-way divisions {divided}, on-ramps {onRamps}";
            if (splits2 != expectedTurbine || merges2 != expectedTurbine ||
                splits4 != expectedTurbine || merges4 != expectedTurbine ||
                onRamps != (shot == 6 ? 2 : 0) || divided != (shot == 5 ? 2 : 0))
                throw new InvalidOperationException("Unexpected junction count. " + summary);
            Mod.Log.Info("PASS " + summary);
        }
    }
}
