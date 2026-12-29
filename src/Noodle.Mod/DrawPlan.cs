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
        internal bool Closed, Ground;
        internal Entity Approach, Departure;

        internal bool MatchParent(EntityManager em, Entity road, Entity original)
        {
            if (original == Entity.Null) return false;
            bool first = Start.Road?.Id == original;
            var saved = first ? Start.Road : End.Road;
            if (saved?.Id != original || (first ? Approach : Departure) != Entity.Null ||
                em.GetComponentData<PrefabRef>(road).m_Prefab != saved.Type ||
                !JoinPoint.SameHorizontal(em.GetComponentData<Curve>(road).m_Bezier, saved.Axis)) return false;
            var ends = em.GetComponentData<Edge>(road);
            if (!JoinPoint.EndsAt(em, ends.m_Start, saved.Ends.m_Start) ||
                !JoinPoint.EndsAt(em, ends.m_End, saved.Ends.m_End)) return false;
            if (first) Approach = road;
            else Departure = road;
            return true;
        }

        internal static string Prepare(EntityManager em, TerrainSystem terrain, DrawSession draft,
            HighwayCatalog.Entry road, out RoadPlan plan, bool snap = true)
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

            // Orient suggests a direction. Players can build a dead end and
            // reverse the road later, just as they can with the native tool.
            var start = draft.Reverse ? draft.Last : draft.First;
            var finish = draft.Reverse ? draft.First : draft.Last;
            var drawing = new DrawPlan
            {
                Closed = draft.Closed,
                Ground = draft.GroundDrawing,
                Start = start.Junction ? default : start,
                End = finish.Junction ? default : finish
            };
            double minSpan = NativeFit.PreferredSpan(road.Width);
            if (!draft.FitDrawing(minSpan, out var fit))
                return "The curve misses a point. Widen the tightest bend.";
            if (draft.HasInternalContact || draft.Intersections && (!road.Rail || draft.First.Junction || draft.Last.Junction))
            {
                string issue = drawing.Intersect(em, terrain, draft, road, minSpan, snap, ref fit);
                if (issue != null) return issue;
                path = draft.Path;
            }
            var data = terrain.GetHeightData(true);
            bool flip = road.Reverse != draft.Reverse;
            var courses = RoadPlan.Fitted(em, ref data, road.Prefab, path, fit, flip, drawing.Ground);
            if (draft.QuayLeft.HasValue)
            {
                // A shared node would apply a height hint to both sides.
                // Put the raised side on the edge, in storage direction.
                bool left = draft.QuayLeft.Value != flip;
                for (int i = 0; i < courses.Length; ++i)
                {
                    ref var wall = ref courses[i];
                    float height = math.max(wall.m_StartPosition.m_Elevation.x, wall.m_EndPosition.m_Elevation.x);
                    if (height <= 0) continue;
                    wall.m_Elevation = left ? new float2(height, 0) : new float2(0, height);
                    wall.m_StartPosition.m_Elevation = wall.m_EndPosition.m_Elevation = default;
                }
            }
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
