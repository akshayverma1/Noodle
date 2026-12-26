// Evidence from a simulated vehicle, shared between the fresh-map and
// reload checks. This code is never shipped with the mod.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed class TrafficTrail
    {
        private readonly List<float3> points = new List<float3>();
        private readonly HashSet<Entity> queued = new HashSet<Entity>(), junctions = new HashSet<Entity>();

        internal TrafficTrail(float3 start) { points.Add(start); }

        internal void Record(EntityManager em, Entity driver, Entity lane, float3 point)
        {
            points.Add(point);
            if (em.HasBuffer<Game.Vehicles.CarNavigationLane>(driver))
                foreach (var next in em.GetBuffer<Game.Vehicles.CarNavigationLane>(driver, true))
                    queued.Add(next.m_Lane);
            if (em.HasComponent<NodeLane>(lane)) junctions.Add(lane);
        }

        // Find physical lanes at a cross section, including on edges where
        // the game generates two successive lane segments. Order is always
        // from the driver's left, independent of the map traffic side.
        internal static List<Entity> Lanes(EntityManager em, Entity road, Entity sample = default, bool reverse = false)
        {
            var axis = em.GetComponentData<Curve>(road).m_Bezier;
            float t = sample == Entity.Null ? (reverse ? .75f : .25f) :
                math.csum(em.GetComponentData<EdgeLane>(sample).m_EdgeDelta) * .5f;
            var centre = MathUtils.Position(axis, t);
            var right = MathUtils.Right(MathUtils.Tangent(axis.xz, t));
            var found = new List<(Entity lane, float side)>();
            foreach (var sub in em.GetBuffer<SubLane>(road, true))
            {
                var lane = sub.m_SubLane;
                if ((sub.m_PathMethods & PathMethod.Road) == 0 ||
                    !em.HasComponent<CarLane>(lane) || !em.HasComponent<EdgeLane>(lane) ||
                    em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane) ||
                    em.HasComponent<Deleted>(lane) || em.HasComponent<Temp>(lane)) continue;
                float2 d = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                if (reverse ? d.x < t || d.y >= t : d.x > t || d.y <= t) continue;
                var c = em.GetComponentData<Curve>(lane).m_Bezier;
                var pt = MathUtils.Position(c, (t - d.x) / (d.y - d.x));
                found.Add((lane, math.dot(pt.xz - centre.xz, reverse ? -right : right)));
            }
            found.Sort((a, b) => a.side.CompareTo(b.side));
            return found.ConvertAll(x => x.lane);
        }

        // A planned route alone is never evidence of a visit. Require the
        // car's navigation queue or an observed node lane to identify a
        // physical lane, AND the moving vehicle to pass its midpoint in
        // the right direction and at the right height. Ambiguity fails.
        internal Entity MeasuredLane(EntityManager em, List<Entity> chain, int step, bool reverse, out float at)
        {
            Entity found = Entity.Null;
            at = 0;
            foreach (var lane in Lanes(em, chain[step], reverse: reverse))
            {
                var route = em.GetComponentData<Lane>(lane);
                bool used = queued.Contains(lane);
                if (!used)
                    foreach (var node in junctions)
                    {
                        var via = em.GetComponentData<Lane>(node);
                        if (via.m_EndNode.Equals(route.m_StartNode) || via.m_StartNode.Equals(route.m_EndNode))
                        { used = true; break; }
                    }
                if (!used) continue;
                var curve = em.GetComponentData<Curve>(lane).m_Bezier;
                var middle = MathUtils.Position(curve, .5f);
                var tangent = MathUtils.Tangent(curve.xz, .5f);
                float distance = 0;
                for (int i = 1; i < points.Count; ++i)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    float from = math.dot(a.xz - middle.xz, tangent);
                    float to = math.dot(b.xz - middle.xz, tangent);
                    if (from <= 0 && to > 0)
                    {
                        float t = -from / (to - from);
                        var point = math.lerp(a, b, t);
                        if (math.distance(point.xz, middle.xz) <= 1.5f && math.abs(point.y - middle.y) <= 2)
                        {
                            if (found != Entity.Null) throw new InvalidOperationException("Ambiguous lane crossing");
                            found = lane;
                            at = distance + t * math.distance(a, b);
                            break;
                        }
                    }
                    distance += math.distance(a, b);
                }
            }
            if (found == Entity.Null)
                throw new InvalidOperationException($"Missing physical passage over edge {step / 2 + 1}");
            return found;
        }
    }
}
