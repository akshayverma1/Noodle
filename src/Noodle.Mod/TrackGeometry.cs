using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using RoadData = Game.Prefabs.RoadData;
using TrackData = Game.Prefabs.TrackData;
using PathNode = Game.Pathfind.PathNode;
using Game.Tools;
using Unity.Entities;
using Piece = Noodle.Mod.HighwayLanes.Piece;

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

        internal static bool Read(EntityManager em, Entity edge, List<Piece> collect, IReadOnlyList<Piece> expected)
        {
            if (!em.Exists(edge) || !em.HasComponent<Edge>(edge) || em.HasComponent<Deleted>(edge) ||
                em.HasComponent<Temp>(edge) || !em.HasBuffer<SubLane>(edge)) return false;
            int count = 0;
            var children = em.GetBuffer<SubLane>(edge, true);
            for (int j = 0; j < children.Length; ++j)
            {
                var sub = children[j];
                var lane = sub.m_SubLane;
                if (!em.HasComponent<TrackLane>(lane) || !em.HasComponent<EdgeLane>(lane) ||
                    em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                if (!em.HasComponent<Curve>(lane) || em.HasComponent<Deleted>(lane) ||
                    em.HasComponent<Temp>(lane) || (em.GetComponentData<TrackLane>(lane).m_Flags &
                    (TrackLaneFlags.Station | TrackLaneFlags.Switch | TrackLaneFlags.LevelCrossing)) != 0) return false;
                var curve = em.GetComponentData<Curve>(lane).m_Bezier;
                var delta = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                bool Record(Piece p)
                {
                    if (expected != null && (count >= expected.Count || expected[count].Entity != lane ||
                        !p.Curve.Equals(expected[count].Curve) || !p.Delta.Equals(expected[count].Delta))) return false;
                    collect?.Add(p);
                    ++count;
                    return true;
                }
                if (!Record(new Piece(curve, delta, lane))) return false;
                if ((em.GetComponentData<TrackLane>(lane).m_Flags & TrackLaneFlags.Twoway) != 0 &&
                    !Record(new Piece(MathUtils.Invert(curve), delta.yx, lane))) return false;
            }
            return count != 0 && (expected == null || count == expected.Count);
        }

        // Track node lanes can be single-direction or shared in both
        // directions. Verify actual path nodes, including a two-way track
        // whose edge happens to be stored the other way round.
        internal static bool Through(EntityManager em, Entity a, Entity node, Entity b, bool forwardOnly = false)
        {
            if (!em.HasBuffer<SubLane>(node)) return false;
            var paths = new Dictionary<PathNode, List<PathNode>>();
            void Link(PathNode from, PathNode to)
            {
                if (!paths.TryGetValue(from, out var next)) paths.Add(from, next = new List<PathNode>());
                next.Add(to);
            }
            var links = em.GetBuffer<SubLane>(node, true);
            for (int j = 0; j < links.Length; ++j)
            {
                var sub = links[j];
                var e = sub.m_SubLane;
                if (!em.HasComponent<TrackLane>(e) || !em.HasComponent<Lane>(e) ||
                    em.HasComponent<Deleted>(e)) continue;
                var path = em.GetComponentData<Lane>(e);
                Link(path.m_StartNode, path.m_EndNode);
                if ((em.GetComponentData<TrackLane>(e).m_Flags & TrackLaneFlags.Twoway) != 0)
                    Link(path.m_EndNode, path.m_StartNode);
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
                var children = em.GetBuffer<SubLane>(road, true);
                for (int j = 0; j < children.Length; ++j)
                {
                    var sub = children[j];
                    var e = sub.m_SubLane;
                    if (!em.HasComponent<TrackLane>(e) || !em.HasComponent<Lane>(e) ||
                        !em.HasComponent<EdgeLane>(e) || em.HasComponent<MasterLane>(e) ||
                        em.HasComponent<SecondaryLane>(e) || em.HasComponent<Deleted>(e)) continue;
                    var d = em.GetComponentData<EdgeLane>(e).m_EdgeDelta;
                    var path = em.GetComponentData<Lane>(e);
                    bool two = (em.GetComponentData<TrackLane>(e).m_Flags & TrackLaneFlags.Twoway) != 0;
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
            // At a switch, check each branch in its own direction. The
            // other direction continues on the main line or the other arm.
            if (incoming[0].Count + (forwardOnly ? 0 : incoming[1].Count) == 0) return false;
            var pending = new Stack<PathNode>();
            var seen = new HashSet<PathNode>();
            for (int i = 0; i < (forwardOnly ? 1 : 2); ++i)
            {
                var targets = outgoing[1 - i];
                if (incoming[i].Count != targets.Count) return false;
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
                    if (!seen.Overlaps(targets)) return false;
                    targets.ExceptWith(seen);
                }
                if (targets.Count != 0) return false;
            }
            return true;
        }
    }
}
