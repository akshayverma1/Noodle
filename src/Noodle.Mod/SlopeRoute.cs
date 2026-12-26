using System.Collections.Generic;
using Game.Net;
using Unity.Entities;

namespace Noodle.Mod
{
    // Adapted from Network Tools, PathSelectionToolSystem.PathFinding.cs
    // (Luca Rager, MIT, see NOTICE.txt). Breadth first in either direction.
    // Keep the frontier while A is active so moving over another segment
    // doesn't start the same search over again on every pointer update.
    internal sealed class SlopeRoute
    {
        private readonly Entity start;
        private readonly Queue<Entity> pending = new Queue<Entity>();
        private readonly Dictionary<Entity, (Entity Parent, Entity Edge, int Depth)> path =
            new Dictionary<Entity, (Entity, Entity, int)>();

        internal SlopeRoute(Entity start)
        {
            this.start = start;
            path.Add(start, default);
            pending.Enqueue(start);
        }

        private bool Reach(EntityManager em, Entity end, Entity alternative = default)
        {
            while (!path.ContainsKey(end) && !path.ContainsKey(alternative))
            {
                if (pending.Count == 0) return false;
                var current = pending.Dequeue();
                if (HighwaySection.Degree(em, current) < 1) continue;
                var connected = em.GetBuffer<ConnectedEdge>(current, true);
                int depth = path[current].Depth + 1;
                for (int i = 0; i < connected.Length; ++i)
                {
                    var id = connected[i].m_Edge;
                    if (!em.HasComponent<Edge>(id)) continue;
                    var edge = em.GetComponentData<Edge>(id);
                    var next = edge.m_Start == current ? edge.m_End : edge.m_Start;
                    if (next == Entity.Null || path.ContainsKey(next) || !HighwaySection.HeightEdge(em, id)) continue;
                    path.Add(next, (current, id, depth));
                    pending.Enqueue(next);
                }
            }
            return true;
        }

        // Once per A, complete the same search used to find B. Reuse the
        // parent links for every hover and subsequent change of endpoint.
        internal IEnumerable<Entity> Targets(EntityManager em)
        {
            Reach(em, Entity.Null);
            return path.Keys;
        }

        // A node hit takes the shortest path. An edge hit includes that
        // particular edge, including on grids where two routes can tie.
        internal Entity Across(EntityManager em, Edge edge, Entity nearest)
        {
            var a = edge.m_Start;
            var b = edge.m_End;
            if (!Reach(em, a, b)) return Entity.Null;
            if (!path.TryGetValue(a, out var left)) return a;
            if (!path.TryGetValue(b, out var right)) return b;
            return left.Depth == right.Depth ? nearest : left.Depth < right.Depth ? b : a;
        }

        internal RoadRun Between(EntityManager em, HighwayPick end)
        {
            var at = end.Node;
            if (at == start || !Reach(em, at)) return null;
            var run = new RoadRun();
            bool follow = end.FollowEdge;
            while (at != start)
            {
                if (!path.TryGetValue(at, out var step)) return null;
                var road = follow ? end.First : HighwaySection.ReadHeight(em, step.Edge);
                if (road == null || (road.Ends.m_Start != at && road.Ends.m_End != at)) return null;
                bool reverse = road.Ends.m_Start == at;
                var previous = reverse ? road.Ends.m_End : road.Ends.m_Start;
                if (follow)
                {
                    if (!path.TryGetValue(previous, out var other) || other.Depth > step.Depth) return null;
                    follow = false;
                }
                else if (previous != step.Parent) return null;
                run.Sections.Add(road);
                run.Reverse.Add(reverse);
                at = previous;
            }
            run.Sections.Reverse();
            run.Reverse.Reverse();
            run.Degrees = new int[run.Count + 1];
            for (int i = 0; i <= run.Count; ++i)
            {
                int degree = HighwaySection.Degree(em, run.NodeAt(i));
                if (degree < 1) return null;
                run.Degrees[i] = degree;
            }
            return run;
        }
    }
}
