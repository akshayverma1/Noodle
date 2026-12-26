using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A crossing is an explicit split in the submitted road. Both halves
    // reference the same point on the original edge (or the same existing
    // node). The game's network tool owns the intersection and its lanes.
    internal sealed partial class DrawPlan
    {
        internal readonly List<JoinPoint> Junctions = new List<JoinPoint>();

        internal void BeginCheck()
        {
            Approach = Departure = Entity.Null;
            foreach (var join in Junctions) join.BeginCheck();
        }

        internal bool MatchNode(EntityManager em, Entity entity, Temp temp)
        {
            foreach (var join in Junctions)
                if (join.MatchNode(em, entity, temp)) return true;
            return false;
        }

        internal bool MatchSide(EntityManager em, Entity entity, Temp temp)
        {
            foreach (var join in Junctions)
                if (join.MatchParent(em, entity, temp)) return true;
            return false;
        }

        // Keeping the full snapshot guards both snapped and automatically
        // discovered junctions against another tool changing either road.
        private readonly List<HighwaySection> parents = new List<HighwaySection>();

        internal bool Current(EntityManager em)
        {
            if (!Start.Current(em) || !End.Current(em)) return false;
            foreach (var parent in parents) if (!parent.Current(em)) return false;
            foreach (var join in Junctions) if (!join.Source.IsCurrent(em)) return false;
            return true;
        }

        private readonly Dictionary<double, JoinPoint> anchors = new Dictionary<double, JoinPoint>();

        private string Intersect(EntityManager em, TerrainSystem terrain, DrawSession draft,
            HighwayCatalog.Entry road, double minSpan, ref NativeFit fit)
        {
            var path = draft.Path;
            var first = draft.First;
            var last = draft.Last;
            var cuts = new List<(double at, double height, double radius)>();
            string Add(HighwaySection host, float t, double at)
            {
                var position = MathUtils.Position(host.Axis, t);
                foreach (var cut in anchors)
                {
                    if (math.distance(cut.Value.Position, position) <= .075f && Math.Abs(cut.Key - at) < .075) return null;
                    if (Math.Abs(cut.Key - at) < 3) return "Two intersections are too close together. Move a point.";
                    if (cut.Value.Source.Edge == host.Id || cut.Value.Source.Transition?.Narrow.Id == host.Id)
                        return "The route meets the same road section twice. Build one crossing at a time.";
                }

                var node = Entity.Null;
                HighwayLanes lanes;
                if (t == 0 || t == 1)
                {
                    node = t == 0 ? host.Ends.m_Start : host.Ends.m_End;
                    if (HighwaySection.Degree(em, node) != 2 ||
                        !HighwayLanes.TrySnapTransition(em, node, position, true, false, out lanes) ||
                        !lanes.Transition.Continuous)
                        return "Move the intersection away from the junction or lane change.";
                    host = lanes.Transition.Wide;
                    t = host.Ends.m_End == node ? 1 : 0;
                }
                else if (!HighwayLanes.TryFromCurves(host.Id, position, false, false, host.Snapshot,
                    out lanes, out _)) return "Choose an ordinary road section for the intersection.";

                var join = new JoinPoint { Source = lanes, Centre = host.Axis, Node = node, Prefab = host.Type, T = t, Outgoing = true };
                parents.Add(host);
                Junctions.Add(join);
                anchors.Add(at, join);
                cuts.Add((at, join.Position.y, Math.Max(8, (road.Width + host.Width) * .5 + 1)));
                return null;
            }

            if (first.Junction)
            {
                string issue = Add(first.Road, first.Station.Value, 0);
                if (issue != null) return issue;
            }
            if (last.Junction)
            {
                string issue = Add(last.Road, last.Station.Value, path.Length);
                if (issue != null) return issue;
            }

            var tree = terrain.World.GetExistingSystemManaged<Game.Net.SearchSystem>().GetNetSearchTree(true, out var writer);
            writer.Complete();
            using (var nearby = new NativeList<Entity>(Allocator.Temp))
            {
                foreach (var part in fit.Segments)
                {
                    var c = RoadPlan.Cubic(part, false);
                    nearby.Clear();
                    var query = new ElevationProfile.Nearby { Box = MathUtils.Expand(MathUtils.Bounds(c.xz), 1), Roads = nearby };
                    tree.Iterate(ref query);
                    foreach (var id in nearby)
                    {
                        if (!em.HasComponent<Road>(id) || !em.HasComponent<Curve>(id) ||
                            em.HasComponent<Temp>(id) || em.HasComponent<Deleted>(id) ||
                            em.HasComponent<Elevation>(id) || PreviewGeometry.Tunnel(em, id)) continue;
                        var axis = em.GetComponentData<Curve>(id).m_Bezier;
                        if (!DrawPoint.CrossesAtGrade(c, axis, out float2 hit)) continue;
                        var p = MathUtils.Position(c, hit.x);
                        var q = MathUtils.Position(axis, hit.y);
                        if (part.Start == 0 && math.distance(c.a.xz, p.xz) < .05f && first.Attached ||
                            part.End == path.Length && math.distance(c.d.xz, p.xz) < .05f && last.Attached) continue;
                        var host = HighwaySection.Read(em, id);
                        if (host == null) continue;
                        float t = math.distance(q.xz, axis.a.xz) < .05f ? 0 : math.distance(q.xz, axis.d.xz) < .05f ? 1 : hit.y;
                        // The Bézier parameter is not a distance. Project
                        // onto the original curve in placement order.
                        double at = part.Start + (part.End - part.Start) * hit.x;
                        for (int j = 0; j < 4; ++j)
                        {
                            var pose = path.At(at);
                            double shift = (q.x - pose.X) * pose.Tx + (-q.z - pose.Y) * pose.Ty;
                            at = Math.Min(part.End, Math.Max(part.Start, at + shift));
                        }
                        if (at < .05) at = 0;
                        else if (path.Length - at < .05) at = path.Length;
                        string issue = Add(host, t, at);
                        if (issue != null) return issue;
                    }
                }
            }
            if (cuts.Count == 0) return null;
            cuts.Sort((a, b) => a.at.CompareTo(b.at));
            return draft.FitJunctions(cuts, minSpan, out fit) ? null :
                "Give the intersection more room. Move a nearby point or ease the bend.";
        }

        // Both ends of a split refer to the same confirmed contact. Snap
        // the float-sized fitting residual without changing either tangent.
        private void Attach(EntityManager em, ref TerrainHeightData terrain, Entity type,
            NativeFit fit, bool reverse, NetCourse[] courses)
        {
            if (anchors.Count == 0) return;
            float limit = em.GetComponentData<NetGeometryData>(type).m_ElevationLimit;
            for (int i = 0; i < courses.Length; ++i)
            {
                var part = fit.Segments[reverse ? courses.Length - 1 - i : i];
                ref var course = ref courses[i];
                if (anchors.TryGetValue(reverse ? part.End : part.Start, out var from))
                {
                    course.m_Curve.b += from.Position - course.m_Curve.a;
                    course.m_Curve.a = from.Position;
                    from.Attach(ref course.m_StartPosition);
                }
                if (anchors.TryGetValue(reverse ? part.Start : part.End, out var to))
                {
                    course.m_Curve.c += to.Position - course.m_Curve.d;
                    course.m_Curve.d = to.Position;
                    to.Attach(ref course.m_EndPosition);
                }
                ElevationProfile.SetOffsets(ref terrain, ref course, limit);
            }
        }
    }
}
