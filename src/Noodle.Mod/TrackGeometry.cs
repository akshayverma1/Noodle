using System.Collections.Generic;
using Game.Common;
using Game.Net;
using RoadData = Game.Prefabs.RoadData;
using TrackData = Game.Prefabs.TrackData;
using PathNode = Game.Pathfind.PathNode;
using Unity.Entities;

namespace Noodle.Mod
{
    // Read the actual track lanes and directions. Never treat a tram
    // upgrade on a road as an independent piece of track.
    internal static class TrackGeometry
    {
        internal static bool Supported(TrackTypes type) =>
            type == TrackTypes.Train || type == TrackTypes.Subway || type == TrackTypes.Tram;

        internal static TrackTypes Kind(EntityManager em, Entity prefab) =>
            em.HasComponent<TrackData>(prefab) && !em.HasComponent<RoadData>(prefab)
                ? em.GetComponentData<TrackData>(prefab).m_TrackType : TrackTypes.None;

        // Track node lanes can be single-direction or shared in both
        // directions. Verify actual path nodes, including a two-way track
        // whose edge happens to be stored the other way round.
        internal static bool Through(EntityManager em, Entity a, Entity node, Entity b, bool forwardOnly = false) =>
            JunctionRoutes.Through(em, a, node, b, JunctionRoutes.Kind.Track, forwardOnly);

        // A branch only takes some of the tracks. Count the independent
        // routes into that branch even when a complete pairing is impossible.
        internal static int Routes(EntityManager em, Entity a, Entity node, Entity b)
        {
            JunctionRoutes.Through(em, a, node, b, JunctionRoutes.Kind.Track, true, out _, out int count);
            return count;
        }

        // A two-track approach can feed one running line and a branch.
        // Check both directions independently without requiring a bijection
        // between the entire approach and each individual arm.
        internal static bool Reaches(EntityManager em, Entity a, Entity node, Entity b, bool both) =>
            Routes(em, a, node, b) > 0 && (!both || Routes(em, b, node, a) > 0);

        // The game may omit lane links in an overlapping preview. Anarchy
        // permits an unverified route only on a new, physically joined copy.
        // Removing a connection from an existing route remains a blocker.
        internal static bool CheckJoin(bool verified, bool newCopy, bool anarchy, int section, out string issue)
        {
            issue = null;
            if (verified) return true;
            if (!newCopy)
            {
                issue = "This edit would interrupt an existing track connection.";
                return false;
            }
            issue = $"Noodle couldn’t verify every track connection between copied sections {section} and {section + 1}.";
            if (!anarchy) issue += " Check the spacing and track directions.";
            return anarchy;
        }
    }

    internal static class Pathway
    {
        internal static bool IsCycleLane(EntityManager em, Entity prefab) =>
            em.HasComponent<Game.Prefabs.CarLaneData>(prefab) &&
            (em.GetComponentData<Game.Prefabs.CarLaneData>(prefab).m_RoadTypes & RoadTypes.Bicycle) != 0;

        internal static bool IsEdge(EntityManager em, Entity edge) =>
            em.HasComponent<Game.Prefabs.PrefabRef>(edge) &&
            em.HasComponent<Game.Prefabs.PathwayData>(em.GetComponentData<Game.Prefabs.PrefabRef>(edge).m_Prefab);

        [System.Flags]
        internal enum Modes { None = 0, Walk = 1, Cycle = 2 }

        internal static Modes Routes(EntityManager em, Entity a, Entity node, Entity b, bool forwardOnly, out Modes common)
        {
            bool walk = JunctionRoutes.Through(em, a, node, b, JunctionRoutes.Kind.Walk, forwardOnly, out bool canWalk);
            bool cycle = JunctionRoutes.Through(em, a, node, b, JunctionRoutes.Kind.Cycle, forwardOnly, out bool canCycle);
            common = (canWalk ? Modes.Walk : 0) | (canCycle ? Modes.Cycle : 0);
            return (walk ? Modes.Walk : 0) | (cycle ? Modes.Cycle : 0);
        }

        internal static bool Through(EntityManager em, Entity a, Entity node, Entity b, bool forwardOnly = false)
        {
            var connected = Routes(em, a, node, b, forwardOnly, out var common);
            return common != Modes.None && connected == common;
        }
    }

    internal static class JunctionRoutes
    {
        internal enum Kind { Track, Walk, Cycle }

        // Find a distinct reachable exit for each incoming track. Greedy
        // removal of every reachable target loses valid crossover pairings.
        internal static bool CanPair<T>(Dictionary<T, HashSet<T>> options) => PairCount(options) == options.Count;

        internal static int PairCount<T>(Dictionary<T, HashSet<T>> options)
        {
            var assigned = new Dictionary<T, T>();
            var visited = new HashSet<T>();
            bool Match(T from)
            {
                foreach (var target in options[from])
                {
                    if (!visited.Add(target)) continue;
                    if (assigned.TryGetValue(target, out var other) && !Match(other)) continue;
                    assigned[target] = from;
                    return true;
                }
                return false;
            }
            foreach (var start in options.Keys)
            {
                visited.Clear();
                Match(start);
            }
            return assigned.Count;
        }

        internal static bool Through(EntityManager em, Entity a, Entity node, Entity b, Kind kind, bool forwardOnly) =>
            Through(em, a, node, b, kind, forwardOnly, out _);

        internal static bool Through(EntityManager em, Entity a, Entity node, Entity b, Kind kind, bool forwardOnly,
            out bool common) => Through(em, a, node, b, kind, forwardOnly, out common, out _);

        internal static bool Through(EntityManager em, Entity a, Entity node, Entity b, Kind kind, bool forwardOnly,
            out bool common, out int trackPairs)
        {
            common = false;
            trackPairs = 0;
            if (!em.HasBuffer<SubLane>(node)) return false;
            bool Usable(Entity e, out bool two)
            {
                two = false;
                if (!em.HasComponent<Lane>(e) || em.HasComponent<Deleted>(e)) return false;
                if (kind == Kind.Walk)
                {
                    two = true;
                    return em.HasComponent<PedestrianLane>(e);
                }
                if (kind == Kind.Cycle)
                {
                    if (!em.HasComponent<CarLane>(e) || !em.HasComponent<Game.Prefabs.PrefabRef>(e)) return false;
                    var prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab;
                    two = (em.GetComponentData<CarLane>(e).m_Flags & CarLaneFlags.Twoway) != 0;
                    return Pathway.IsCycleLane(em, prefab);
                }
                if (!em.HasComponent<TrackLane>(e)) return false;
                two = (em.GetComponentData<TrackLane>(e).m_Flags & TrackLaneFlags.Twoway) != 0;
                return true;
            }
            var paths = new Dictionary<PathNode, List<PathNode>>();
            void Link(PathNode from, PathNode to)
            {
                if (!paths.TryGetValue(from, out var next)) paths.Add(from, next = new List<PathNode>());
                next.Add(to);
            }
            foreach (var sub in em.GetBuffer<SubLane>(node, true))
            {
                var e = sub.m_SubLane;
                if (!Usable(e, out bool two)) continue;
                var path = em.GetComponentData<Lane>(e);
                Link(path.m_StartNode, path.m_EndNode);
                if (two) Link(path.m_EndNode, path.m_StartNode);
                if (kind == Kind.Walk && !path.m_MiddleNode.Equals(default(PathNode)))
                {
                    // Pedestrian branches can meet halfway along a node lane.
                    Link(path.m_StartNode, path.m_MiddleNode);
                    Link(path.m_MiddleNode, path.m_StartNode);
                }
            }
            var incoming = new HashSet<PathNode>[2];
            var outgoing = new HashSet<PathNode>[2];
            for (int i = 0; i < 2; ++i)
            {
                var road = i == 0 ? a : b;
                if (!em.HasBuffer<SubLane>(road)) return false;
                incoming[i] = new HashSet<PathNode>();
                outgoing[i] = new HashSet<PathNode>();
                var ends = em.GetComponentData<Edge>(road);
                if (ends.m_Start != node && ends.m_End != node) return false;
                float at = ends.m_Start == node ? 0 : 1;
                foreach (var sub in em.GetBuffer<SubLane>(road, true))
                {
                    var e = sub.m_SubLane;
                    if (!Usable(e, out bool two) ||
                        !em.HasComponent<EdgeLane>(e) || em.HasComponent<MasterLane>(e) ||
                        em.HasComponent<SecondaryLane>(e) || em.HasComponent<Deleted>(e)) continue;
                    var d = em.GetComponentData<EdgeLane>(e).m_EdgeDelta;
                    var path = em.GetComponentData<Lane>(e);
                    if (d.x == at)
                    {
                        outgoing[i].Add(path.m_StartNode);
                        if (two) incoming[i].Add(path.m_StartNode);
                    }
                    if (d.y == at)
                    {
                        incoming[i].Add(path.m_EndNode);
                        if (two) outgoing[i].Add(path.m_EndNode);
                    }
                }
            }
            common = incoming[0].Count + outgoing[0].Count > 0 && incoming[1].Count + outgoing[1].Count > 0;
            // At a switch, check each branch in its own direction. The
            // other direction continues on the main line or the other arm.
            if (incoming[0].Count + (forwardOnly ? 0 : incoming[1].Count) == 0) return false;
            var pending = new Stack<PathNode>();
            var seen = new HashSet<PathNode>();
            for (int i = 0; i < (forwardOnly ? 1 : 2); ++i)
            {
                var targets = outgoing[1 - i];
                if (kind == Kind.Cycle && incoming[i].Count == 0 && targets.Count == 0) continue;
                var options = kind == Kind.Track ? new Dictionary<PathNode, HashSet<PathNode>>() : null;
                bool reaches = false;
                foreach (var start in incoming[i])
                {
                    seen.Clear();
                    pending.Push(start);
                    while (pending.Count > 0)
                    {
                        var p = pending.Pop();
                        if (!seen.Add(p) || !paths.TryGetValue(p, out var next)) continue;
                        foreach (var q in next) pending.Push(q);
                    }
                    if (kind != Kind.Track)
                    {
                        // Multiple footways can converge on one path.
                        if (seen.Overlaps(targets)) { reaches = true; break; }
                        continue;
                    }
                    seen.IntersectWith(targets);
                    options.Add(start, new HashSet<PathNode>(seen));
                }
                if (kind == Kind.Track)
                {
                    trackPairs = PairCount(options);
                    if (trackPairs != incoming[i].Count || trackPairs != targets.Count) return false;
                }
                else if (!reaches) return false;
            }
            return true;
        }
    }
}
