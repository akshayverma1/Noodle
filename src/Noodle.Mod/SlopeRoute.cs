using System.Collections.Generic;
using Game.Net;
using Unity.Entities;

namespace Noodle.Mod
{
    // Survey from the held end. The point under the pointer decides which
    // branch to follow. Hover and click share the same route tree.
    internal sealed class SlopeRoute
    {
        private readonly Entity start;
        private readonly HighwaySection family;
        private readonly WorkMode mode;
        private readonly SectionSearch paths;
        private readonly Entity excluded;

        internal SlopeRoute(HighwayPick first, WorkMode tool)
        {
            // A ramp may start partway along an edge. Its first partial
            // section is already known, so search forward from its far end.
            var ahead = tool == WorkMode.Split ? first.Second ?? first.First : null;
            start = ahead == null ? first.Node : first.Interior ?
                first.FromEnd ? ahead.Ends.m_End : ahead.Ends.m_Start : first.Other;
            excluded = ahead?.Id ?? Entity.Null;
            mode = tool;
            family = first.First;
            paths = new SectionSearch(start);
        }

        private bool Eligible(EntityManager em, Entity id)
        {
            if (id == excluded || !HighwaySection.HeightEdge(em, id)) return false;
            if (mode == WorkMode.Slope) return true;
            var prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(id).m_Prefab;
            if (mode == WorkMode.Parallel && !HighwayCatalog.Available(em, prefab, family.Rail)) return false;
            if (family.Path) return em.HasComponent<Game.Prefabs.PathwayData>(prefab);
            if (family.Rail) return !em.HasComponent<Road>(id) && TrackGeometry.Kind(em, prefab) == family.Track;
            return em.HasComponent<Road>(id);
        }

        private void Survey(EntityManager em)
        {
            while (paths.Next(out var current))
            {
                if (mode == WorkMode.Split && paths.TryGet(current, out var step) &&
                    step.Depth >= Noodle.Core.NativeFit.MaxSegments - 1) continue;
                if (HighwaySection.Degree(em, current) < 1) continue;
                foreach (var link in em.GetBuffer<ConnectedEdge>(current, true))
                {
                    var id = link.m_Edge;
                    if (!Eligible(em, id)) continue;
                    var edge = em.GetComponentData<Edge>(id);
                    var next = edge.m_Start == current ? edge.m_End : edge.m_Start;
                    var curve = em.GetComponentData<Curve>(id);
                    paths.Visit(current, id, next, curve.m_Length > 0 ? curve.m_Length :
                        Colossal.Mathematics.MathUtils.Length(curve.m_Bezier));
                }
            }
        }

        private bool Fits(int count) => mode == WorkMode.Slope ||
            count >= (mode == WorkMode.Parallel || mode == WorkMode.Split ? 1 : 2) && count <= Noodle.Core.NativeFit.MaxSegments;

        internal bool TooLong(Entity node) => mode != WorkMode.Slope &&
            paths.TryGet(node, out var step) && step.Depth > Noodle.Core.NativeFit.MaxSegments;

        internal bool FitsApproach(HighwayPick end)
        {
            if (!end.FollowEdge || !paths.TryGet(end.Node, out var final)) return false;
            var edge = end.First.Ends;
            var previous = edge.m_Start == end.Node ? edge.m_End : edge.m_Start;
            return paths.TryGet(previous, out var via) && via.Distance <= final.Distance && Fits(via.Depth + 1);
        }

        internal IEnumerable<Entity> Targets(EntityManager em)
        {
            Survey(em);
            foreach (var pair in paths.Paths)
                if (Fits(pair.Value.Depth)) yield return pair.Key;
        }

        // A direct edge hit specifies the final approach even when two
        // routes lead to that node. Never walk back over the previous edge.
        internal Entity Across(EntityManager em, Edge edge, Entity nearest)
        {
            Survey(em);
            var a = edge.m_Start;
            var b = edge.m_End;
            if (!paths.TryGet(a, out var left) || !paths.TryGet(b, out var right)) return Entity.Null;
            return left.Distance == right.Distance ? nearest : left.Distance < right.Distance ? b : a;
        }

        internal RoadRun Between(EntityManager em, HighwayPick end, bool fromB = false)
        {
            Survey(em);
            var at = end.Node;
            if (at == start || !paths.TryGet(at, out var final) ||
                (end.FollowEdge ? !FitsApproach(end) : !Fits(final.Depth))) return null;
            var run = new RoadRun();
            bool follow = end.FollowEdge;
            while (at != start)
            {
                if (!paths.TryGet(at, out var step)) return null;
                var id = follow ? end.First.Id : step.Edge;
                if (!Eligible(em, id)) return null;
                var road = HighwaySection.ReadHeight(em, id);
                if (road == null || (road.Ends.m_Start != at && road.Ends.m_End != at)) return null;
                bool reverse = road.Ends.m_Start == at;
                var previous = reverse ? road.Ends.m_End : road.Ends.m_Start;
                if (!follow && previous != step.Parent) return null;
                follow = false;
                run.Sections.Add(road);
                // Backtracking from A already gives us A-to-B order.
                run.Reverse.Add(reverse != fromB);
                at = previous;
            }
            if (!fromB)
            {
                run.Sections.Reverse();
                run.Reverse.Reverse();
            }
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
