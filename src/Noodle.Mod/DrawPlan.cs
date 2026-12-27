using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // All checking after submission uses the frozen plan in travel order,
    // never a mutable cursor draft. Each end may be an open road or terrain.
    internal sealed partial class DrawPlan
    {
        internal DrawPoint Start, End;
        internal bool Closed;
        internal Entity Approach, Departure;

        internal bool MatchParent(EntityManager em, Entity road, Entity original)
        {
            if (original == Entity.Null) return false;
            bool first = Start.Road?.Id == original;
            var saved = first ? Start.Road : End.Road;
            if (saved?.Id != original || (first ? Approach : Departure) != Entity.Null ||
                em.GetComponentData<PrefabRef>(road).m_Prefab != saved.Type ||
                !JoinPoint.Same(em.GetComponentData<Curve>(road).m_Bezier, saved.Axis)) return false;
            var ends = em.GetComponentData<Edge>(road);
            if (!JoinPoint.EndsAt(em, ends.m_Start, saved.Ends.m_Start) ||
                !JoinPoint.EndsAt(em, ends.m_End, saved.Ends.m_End)) return false;
            if (first) Approach = road;
            else Departure = road;
            return true;
        }

        internal static string Prepare(EntityManager em, TerrainSystem terrain, DrawSession draft,
            HighwayCatalog.Entry road, out RoadPlan plan)
        {
            plan = null;
            var path = draft.Path;
            if (path == null) return draft.Message;
            if (road == null || !HighwayCatalog.Available(em, road.Prefab, road.Rail))
                return "Choose an unlocked road, track or path to draw.";
            if (!draft.Current(em)) return "A snapped end has changed. Pick it again.";
            if (draft.First.Attached && !road.Matches(draft.First.Road) ||
                draft.Last.Attached && !road.Matches(draft.Last.Road))
                return "Match the network type at both ends, or move the point away to draw separately.";
            if (!draft.First.Allows(true, draft.Reverse) || !draft.Last.Allows(false, draft.Reverse))
                return "Traffic runs the other way here. Reverse the direction or choose another end.";
            if (road.Rail && road.Back == 0 && (draft.First.Extension && draft.First.Allows(true, !draft.Reverse) ||
                draft.Last.Extension && draft.Last.Allows(false, !draft.Reverse)))
                return "Choose a two-way track to match the end you picked.";
            if (road.Back > 0 && (!draft.First.Allows(true, !draft.Reverse) || !draft.Last.Allows(false, !draft.Reverse)))
                return road.Path ? "Choose a one-way cycle path to match the end you picked." :
                    road.Rail ? "Choose a one-way track to match the end you picked." :
                    "The snapped road only carries traffic one way. Choose a one-way road.";

            var start = draft.Reverse ? draft.Last : draft.First;
            var finish = draft.Reverse ? draft.First : draft.Last;
            var drawing = new DrawPlan
            {
                Closed = draft.Closed,
                Start = start.Junction ? default : start,
                End = finish.Junction ? default : finish
            };
            double minSpan = NativeFit.PreferredSpan(road.Width);
            if (!NativeFit.TryFitWithFallback(path, out var fit, minSpan))
                return "The curve misses a point. Widen the tightest bend.";
            if (draft.Intersections && (!road.Rail || draft.First.Junction || draft.Last.Junction))
            {
                string issue = drawing.Intersect(em, terrain, draft, road, minSpan, ref fit);
                if (issue != null) return issue;
                path = draft.Path;
            }
            var data = terrain.GetHeightData(true);
            if (path.FoldsInsideEdge(road.Width))
                return "The inside edge folds over. Move the points farther apart.";
            bool flip = road.Reverse != draft.Reverse;
            var courses = RoadPlan.Fitted(em, ref data, road.Prefab, path, fit, flip);
            courses[0].m_StartPosition.m_Entity = flip ? draft.Last.Node : draft.First.Node;
            courses[courses.Length - 1].m_EndPosition.m_Entity = flip ? draft.First.Node : draft.Last.Node;
            if (draft.Closed)
            {
                // The game identifies a shared unanchored node by exact XYZ.
                // Keep both ends bit-identical through float conversion.
                ref var end = ref courses[courses.Length - 1];
                end.m_EndPosition.m_Position = end.m_Curve.d = courses[0].m_Curve.a;
            }
            drawing.Attach(em, ref data, road.Prefab, fit, flip, courses);
            plan = new RoadPlan(road.Prefab, courses, path) { BuildType = road, Drawing = drawing };
            return road.Path ? "Checking path…" : road.Rail ? "Checking track…" : "Checking road…";
        }
    }
}
