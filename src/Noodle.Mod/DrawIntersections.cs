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
        internal bool SkippedCrossing;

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
            HighwayCatalog.Entry road, double minSpan, bool snap, ref NativeFit fit)
        {
            var path = draft.Path;
            var first = draft.First;
            var last = draft.Last;
            var cuts = new List<(double at, double height, double radius)>();
            string Add(HighwaySection host, float t, double at, bool extension = false)
            {
                var position = MathUtils.Position(host.Axis, t);
                var node = t == 0 ? host.Ends.m_Start : t == 1 ? host.Ends.m_End : Entity.Null;
                if (node != Entity.Null) position = em.GetComponentData<Node>(node).m_Position;
                foreach (var cut in anchors)
                {
                    // A shared node can be reported by each incident edge.
                    if (Math.Abs(cut.Key - at) < .075) return null;
                    if (cut.Value.Source.Edge == host.Id || cut.Value.Source.Transition?.Narrow.Id == host.Id)
                        return "The route meets the same road section twice. Build one crossing at a time.";
                }

                HighwayLanes lanes;
                bool outgoing = true;
                if (node != Entity.Null)
                {
                    int degree = HighwaySection.Degree(em, node);
                    if (!host.Rail && !host.Path && degree == 2 &&
                        HighwayLanes.TrySnapTransition(em, node, position, true, false, out lanes))
                    {
                        host = lanes.Transition.Wide;
                        t = host.Ends.m_End == node ? 1 : 0;
                    }
                    else
                    {
                        outgoing = (t == 1 ? host.Forward : host.Backward) > 0;
                        if (!HighwayLanes.AtNode(host, node, position, degree, outgoing, out lanes, extension))
                            return "Choose a junction or move the point farther along the section.";
                    }
                }
                else if (host.Path || host.Rail) lanes = HighwayLanes.BranchPoint(host, t);
                else if (!HighwayLanes.TryFromCurves(host.Id, position, false, false, host.Snapshot,
                    out lanes, out _)) return "Choose an ordinary road section for the intersection.";

                var join = new JoinPoint { Source = lanes, Centre = host.Axis, Node = node, Prefab = host.Type, T = t, Outgoing = outgoing };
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
            for (int i = 1; i < draft.Count - 1; ++i)
            {
                var point = draft[i];
                if (!point.Attached) continue;
                if (!road.Matches(point.Road)) return "Match the network at the joined point or drag it away.";
                string issue = Add(point.Road, point.Station ?? (point.AtEnd ? 1 : 0),
                    path.EndStation(i - 1), point.Extension);
                if (issue != null) return issue;
            }
            if (last.Junction)
            {
                string issue = Add(last.Road, last.Station.Value, path.Length);
                if (issue != null) return issue;
            }

            // A switch is intentional. Crossing an unrelated track on the
            // way to it must never create an extra switch.
            if (road.Rail || !draft.Intersections) return FitContacts(out fit);
            var crossings = new List<(HighwaySection host, float t, double at)>();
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
                        if (!(road.Path ? Pathway.IsEdge(em, id) : em.HasComponent<Road>(id)) || !em.HasComponent<Curve>(id) ||
                            em.HasComponent<Temp>(id) || em.HasComponent<Deleted>(id)) continue;
                        var axis = em.GetComponentData<Curve>(id).m_Bezier;
                        if (!DrawPoint.CrossesAtGrade(c, axis, out float2 hit, out var skipped,
                            Ground ? path : null, part.Start, part.End))
                        {
                            if (skipped && first.Road?.Id != id && last.Road?.Id != id) SkippedCrossing = true;
                            continue;
                        }
                        var p = MathUtils.Position(c, hit.x);
                        var q = MathUtils.Position(axis, hit.y);
                        if (part.Start == 0 && math.distance(c.a.xz, p.xz) < .05f && first.Attached ||
                            part.End == path.Length && math.distance(c.d.xz, p.xz) < .05f && last.Attached) continue;
                        var host = HighwaySection.Read(em, id, road.Path);
                        if (host == null) continue;
                        float t = math.distance(q.xz, axis.a.xz) < .05f ? 0 : math.distance(q.xz, axis.d.xz) < .05f ? 1 : hit.y;
                        double at = DrawPoint.Project(path, q, part.Start + (part.End - part.Start) * hit.x,
                            part.Start, part.End);
                        // Reuse the exact station at a selected point, including
                        // sharp corners where each side has its own direction.
                        if (at - part.Start < .05) at = part.Start;
                        else if (part.End - at < .05) at = part.End;
                        crossings.Add((host, t, at));
                    }
                }
            }
            foreach (var crossing in crossings)
            {
                var (host, t, at) = crossing;
                bool end = t > .5f;
                if (snap && t > 0 && t < 1 && DrawPoint.NearNode(host.Axis, MathUtils.Position(host.Axis, t), end))
                {
                    var node = end ? host.Ends.m_End : host.Ends.m_Start;
                    if (HighwaySection.Degree(em, node) == 2 &&
                        DrawPoint.TryCrossingNode(path, em.GetComponentData<Node>(node).m_Position, at, minSpan, out var station) &&
                        Clear(at, station))
                    {
                        t = end ? 1 : 0;
                        at = station;
                    }
                }
                string issue = Add(host, t, at);
                if (issue != null) return issue;
            }
            return cuts.Count == 0 ? null : FitContacts(out fit);

            bool Clear(double original, double station)
            {
                // Do not trade a short host section for one between two
                // crossings. A subdivision seam can report the same hit twice.
                foreach (var other in crossings)
                    if (Math.Abs(other.at - original) >= .075 && Math.Abs(other.at - station) < minSpan) return false;
                foreach (var cut in anchors)
                    if (Math.Abs(cut.Key - station) < minSpan && Math.Abs(cut.Key - station) >= .075) return false;
                return true;
            }

            string FitContacts(out NativeFit result)
            {
                cuts.Sort((a, b) => a.at.CompareTo(b.at));
                return draft.FitJunctions(cuts, minSpan, out result) ? null :
                    "Couldn’t fit the curve through the crossing. Move a point or turn off Create intersections.";
            }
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
