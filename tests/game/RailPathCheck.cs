// Optional RoadCheck test. Locate the isolated double-track exercises in
// the reloaded map using their horizontal lengths, never saved entity IDs.
using System;
using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using PrefabRef = Game.Prefabs.PrefabRef;
using TrackData = Game.Prefabs.TrackData;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;

namespace Noodle.Mod
{
    internal static class RailPathCheck
    {
        internal static void Verify(World world, bool expectFitted)
        {
            var em = world.EntityManager;
            var queue = world.GetExistingSystemManaged<PathfindQueueSystem>();
            var graph = queue.GetDataContainer(out var writer);
            writer.Complete();
            if (!graph.IsCreated) throw new InvalidOperationException("No routing graph for tracks.");
            var grades = new List<List<Entity>>();
            var crossings = new List<List<Entity>>();
            var fitted = new List<List<Entity>>();
            using (var query = em.CreateEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>()))
            using (var edges = query.ToEntityArray(Allocator.Temp))
            foreach (var e in edges)
            {
                if (!Train(em, e)) continue;
                var ends = em.GetComponentData<Edge>(e);
                void Survey(Entity start)
                {
                    if (!End(em, start)) return;
                    var chain = TrackRun(em, e, start, out var span);
                    if (chain == null) return;
                    // Only accept the positive direction, once per complete run.
                    // Slide can lengthen either end beyond the original spacing.
                    if (chain.Count == 1 && math.distance(span, new float2(68, 0)) < .05f)
                        crossings.Add(chain);
                    else if (math.distance(span, new float2(0, 672)) < .05f)
                        grades.Add(chain);
                    else if (math.distance(span, new float2(280, 0)) < .05f)
                        fitted.Add(chain);
                }
                Survey(ends.m_Start);
                Survey(ends.m_End);
            }
            float X(List<Entity> chain) => em.GetComponentData<Curve>(chain[0]).m_Bezier.a.x;
            grades.Sort((a, b) => X(a).CompareTo(X(b)));
            crossings.Sort((a, b) => X(a).CompareTo(X(b)));
            if (grades.Count != 2 || crossings.Count != 2 || grades[0].Count != 13 || grades[1].Count != 17 ||
                math.abs(X(grades[1]) - X(grades[0]) - 96) > .05f ||
                math.abs(X(crossings[1]) - X(crossings[0]) - 96) > .05f)
                throw new InvalidOperationException($"Expected two rail grades and two crossings, found {grades.Count} and {crossings.Count}.");
            int passed = 0;
            void CheckRun(string name, List<Entity> chain)
            {
                for (int direction = 0; direction < 2; ++direction)
                {
                    bool entryForward = chain.Count == 1 ? direction == 0 :
                        em.GetComponentData<Edge>(chain[0]).m_End == chain[1];
                    bool exitForward = chain.Count == 1 ? direction == 0 :
                        em.GetComponentData<Edge>(chain[chain.Count - 1]).m_Start == chain[chain.Count - 2];
                    string way = direction == 0 ? "A to B" : "B to A";
                    string report = "No train lanes in the routing graph.";
                    if (PathProbe.TrackTarget(em, graph, chain[0], entryForward, true, out var a) &&
                        PathProbe.TrackTarget(em, graph, chain[chain.Count - 1], exitForward, false, out var b) &&
                        PathProbe.Query(em, graph, a, b, chain, out report, request: PathProbe.TrackSearch()))
                    {
                        ++passed;
                        CheckMod.Log.Info($"PASS train {name} {way} {report}");
                    }
                    else CheckMod.Log.Warn($"Train {name} {way} {report}");
                    chain.Reverse();
                }
            }
            CheckRun("grade", grades[0]);
            CheckRun("tunnel", grades[1]);
            CheckRun("under bridge", crossings[0]);
            CheckRun("over tunnel", crossings[1]);
            if (passed != 8) throw new InvalidOperationException($"Only {passed} of 8 train paths were usable.");
            CheckMod.Log.Info("PASS 8 train paths on 4 saved alignments");
            if (!expectFitted && fitted.Count == 0) return; // Earlier test copies contain only the four grades.
            if (fitted.Count != 2) throw new InvalidOperationException($"Expected the fitted track and its copy, found {fitted.Count}.");
            // CopySmoke selects the track from B to A and copies to the
            // left. With +X as the original heading, the copy has lower Z.
            // Only these diagnostic names depend on which run came first.
            float Z(List<Entity> chain) => em.GetComponentData<Curve>(chain[0]).m_Bezier.a.z;
            fitted.Sort((a, b) => Z(b).CompareTo(Z(a)));
            CheckRun("fitted track", fitted[0]);
            CheckRun("parallel track", fitted[1]);
            if (passed != 12) throw new InvalidOperationException($"Only {passed} of 12 train paths were usable.");
            CheckMod.Log.Info("PASS 12 train paths on 6 saved alignments");
        }

        private static bool End(EntityManager em, Entity node) =>
            em.HasBuffer<ConnectedEdge>(node) && em.GetBuffer<ConnectedEdge>(node, true).Length == 1;

        private static bool Train(EntityManager em, Entity e)
        {
            if (!em.HasComponent<PrefabRef>(e) || !em.HasComponent<Edge>(e) || !em.HasComponent<Curve>(e)
                || em.HasComponent<Deleted>(e) || em.HasComponent<Temp>(e) || em.HasComponent<Road>(e)) return false;
            var prefab = em.GetComponentData<PrefabRef>(e).m_Prefab;
            return em.HasComponent<TrackData>(prefab) &&
                em.GetComponentData<TrackData>(prefab).m_TrackType == TrackTypes.Train;
        }

        private static List<Entity> TrackRun(EntityManager em, Entity edge, Entity node, out float2 span)
        {
            span = default;
            var start = em.GetComponentData<Node>(node).m_Position.xz;
            var chain = new List<Entity> { edge };
            while (true)
            {
                var ends = em.GetComponentData<Edge>(edge);
                if (ends.m_Start != node && ends.m_End != node) return null;
                node = ends.m_Start == node ? ends.m_End : ends.m_Start;
                if (!em.HasBuffer<ConnectedEdge>(node)) return null;
                var links = em.GetBuffer<ConnectedEdge>(node, true);
                if (links.Length == 1)
                {
                    span = em.GetComponentData<Node>(node).m_Position.xz - start;
                    return chain;
                }
                if (links.Length != 2) return null;
                edge = links[0].m_Edge == edge ? links[1].m_Edge : links[0].m_Edge;
                if (!Train(em, edge) || chain.Contains(edge)) return null;
                chain.Add(node);
                chain.Add(edge);
            }
        }
    }
}
