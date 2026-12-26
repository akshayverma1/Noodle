using System;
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
            HighwayCatalog.Entry road, out RoadPlan plan, bool anarchy = false)
        {
            plan = null;
            var path = draft.Path;
            if (path == null) return draft.Message;
            if (road == null || !HighwayCatalog.Available(em, road.Prefab, road.Rail))
                return "Choose an unlocked road or track to draw.";
            if (!draft.Current(em)) return "A snapped end has changed. Pick it again.";
            if (draft.First.Attached && draft.First.Road.Track != road.Track ||
                draft.Last.Attached && draft.Last.Road.Track != road.Track)
                return "Match the track type at both ends, or move the point away to draw separately.";
            if (!draft.First.Allows(true, draft.Reverse) || !draft.Last.Allows(false, draft.Reverse))
                return "Traffic runs the other way here. Reverse the direction or choose another end.";
            if (road.Rail && road.Back == 0 && (draft.First.Attached && draft.First.Allows(true, !draft.Reverse) ||
                draft.Last.Attached && draft.Last.Allows(false, !draft.Reverse)))
                return "Choose a two-way track to match the end you picked.";
            if (road.Back > 0 && (!draft.First.Allows(true, !draft.Reverse) || !draft.Last.Allows(false, !draft.Reverse)))
                return road.Rail ? "Choose a one-way track to match the end you picked." :
                    "The snapped road only carries traffic one way. Choose a one-way road.";

            var start = draft.Reverse ? draft.Last : draft.First;
            var finish = draft.Reverse ? draft.First : draft.Last;
            var drawing = new DrawPlan
            {
                Closed = draft.Closed,
                Start = start.Junction ? default : start,
                End = finish.Junction ? default : finish
            };
            double minSpan = Math.Min(20, Math.Max(5, road.Width * .625));
            if (!NativeFit.TryFit(path, out var fit, minSpan) && !NativeFit.TryFit(path, out fit, 3))
                return "The curve misses a point. Widen the tightest bend.";
            if (draft.Intersections && !road.Rail)
            {
                string issue = drawing.Intersect(em, terrain, draft, road, minSpan, ref fit);
                if (issue != null) return issue;
                path = draft.Path;
            }
            var data = terrain.GetHeightData(true);
            var range = em.GetComponentData<PlaceableNetData>(road.Prefab).m_ElevationRange;
            foreach (var pose in path.Points)
            {
                if (Math.Abs(pose.Curvature) * road.Width * .5 >= 1)
                    return "The inside edge folds over. Move the points farther apart.";
                var p = new float3((float)pose.X, (float)pose.Z, -(float)pose.Y);
                float y = p.y - TerrainUtils.SampleHeight(ref data, p);
                if (!anarchy && (y < range.min - .05f || y > range.max + .05f))
                    return $"Keep the route between {range.min:F0} and {range.max:F0} m from the ground.";
            }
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
            string problem = ElevationProfile.Check(em, terrain, plan, out plan.Separation, anarchy);
            if (problem != null) { plan = null; return problem; }
            return road.Rail ? "Checking track…" : "Checking road…";
        }
    }
}
