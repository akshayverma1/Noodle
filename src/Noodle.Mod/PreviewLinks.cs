using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using PathNode = Game.Pathfind.PathNode;
using Unity.Entities;
using Unity.Mathematics;
using Lane = Game.Net.Lane;

namespace Noodle.Mod
{
    // Check the game's actual temporary car lanes. Do not infer that a
    // connector routes correctly just because the road meshes touch.
    internal sealed class PreviewLinks
    {
        private struct Port
        {
            internal float Side;
            internal PathNode Id;
            internal Bezier4x3 Curve;
        }

        private readonly List<Port> from = new List<Port>(8), to = new List<Port>(8);
        private readonly List<(Lane Path, Entity Entity)> movements = new List<(Lane, Entity)>(16);
        private readonly HashSet<PathNode> reachable = new HashSet<PathNode>();
        private EntityManager em;
        internal int Unsafe { get; private set; }
        internal int Alternatives { get; private set; }
        internal bool NeedsUnsafe { get; private set; }
        private bool safeOnly;

        private bool Usable(Entity e)
        {
            if (!em.HasComponent<CarLane>(e) || !em.HasComponent<Lane>(e) ||
                em.HasComponent<Deleted>(e) || em.HasComponent<MasterLane>(e) || em.HasComponent<SecondaryLane>(e))
                return false;
            var car = em.GetComponentData<CarLane>(e);
            if ((car.m_Flags & (CarLaneFlags.SideConnection | CarLaneFlags.Twoway | CarLaneFlags.PublicOnly |
                CarLaneFlags.Forbidden | CarLaneFlags.Runway)) != 0 || car.m_AccessRestriction != Entity.Null)
                return false;
            if (!em.HasComponent<Game.Prefabs.PrefabRef>(e)) return false;
            Entity prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab;
            if (!em.HasComponent<Game.Prefabs.CarLaneData>(prefab)) return false;
            var data = em.GetComponentData<Game.Prefabs.CarLaneData>(prefab);
            return (data.m_RoadTypes & RoadTypes.Car) != 0 &&
                (data.m_RestrictedCarTypes & Game.Vehicles.CarTypes.PersonalCar) == 0;
        }

        private static int Compare(Port a, Port b) => a.Side.CompareTo(b.Side);

        private bool ReadPorts(Entity edge, Entity node, bool incoming, List<Port> ports)
        {
            ports.Clear();
            if (!em.HasBuffer<SubLane>(edge)) return false;
            var ends = em.GetComponentData<Edge>(edge);
            bool start = ends.m_Start == node;
            if (!start && ends.m_End != node) return false;
            var axis = em.GetComponentData<Curve>(edge).m_Bezier;
            float2 right = MathUtils.Right((start == incoming ? -1 : 1) *
                (start ? axis.b.xz - axis.a.xz : axis.d.xz - axis.c.xz));
            foreach (var sub in em.GetBuffer<SubLane>(edge, true))
            {
                var e = sub.m_SubLane;
                if (!em.HasComponent<EdgeLane>(e) || !Usable(e)) continue;
                var delta = em.GetComponentData<EdgeLane>(e).m_EdgeDelta;
                if ((incoming ? delta.y : delta.x) != (start ? 0 : 1)) continue;
                var lane = em.GetComponentData<Lane>(e);
                var path = em.GetComponentData<Curve>(e).m_Bezier;
                ports.Add(new Port { Id = incoming ? lane.m_EndNode : lane.m_StartNode, Curve = path,
                    Side = math.dot(right, (incoming ? path.d.xz : path.a.xz) - (start ? axis.a.xz : axis.d.xz)) });
            }
            ports.Sort(Compare);
            return ports.Count > 0 && ports.Count <= 32;
        }

        private void ReadJunction(Entity node)
        {
            movements.Clear();
            if (!em.HasBuffer<SubLane>(node)) return;
            foreach (var sub in em.GetBuffer<SubLane>(node, true))
            {
                var lane = sub.m_SubLane;
                if (!em.HasComponent<NodeLane>(lane) || !Usable(lane)) continue;
                if ((em.GetComponentData<NodeLane>(lane).m_Flags &
                    (NodeLaneFlags.StartBicycleOnly | NodeLaneFlags.EndBicycleOnly)) != 0) continue;
                if ((em.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Unsafe) != 0)
                {
                    ++Unsafe;
                    if (safeOnly) continue;
                }
                movements.Add((em.GetComponentData<Lane>(lane), lane));
            }
        }

        private uint Follow(uint mask)
        {
            reachable.Clear();
            for (int i = 0; i < from.Count; ++i)
                if ((mask & (1u << i)) != 0) reachable.Add(from[i].Id);
            bool changed;
            do
            {
                changed = false;
                foreach (var movement in movements)
                    if (reachable.Contains(movement.Path.m_StartNode)) changed |= reachable.Add(movement.Path.m_EndNode);
            } while (changed);
            uint output = 0;
            for (int i = 0; i < to.Count; ++i)
                if (reachable.Contains(to[i].Id)) output |= 1u << i;
            return output;
        }

        // Carry the game's turn curve to the overlay. Trimmed road lanes can
        // stop many metres short of a node. Do not draw a guessed straight
        // extension over that gap or highlight a neighbouring through lane.
        private void ShowTurn(JoinPoint join, int lane, uint sources, uint targets)
        {
            join.Guides.Add(join.Outgoing ? from[lane].Curve : to[lane].Curve);
            for (int i = 0; i < from.Count; ++i)
            {
                if ((sources & (1u << i)) == 0) continue;
                foreach (var movement in movements)
                {
                    if (!movement.Path.m_StartNode.Equals(from[i].Id)) continue;
                    for (int j = 0; j < to.Count; ++j)
                    {
                        if ((targets & (1u << j)) == 0 || !movement.Path.m_EndNode.Equals(to[j].Id) ||
                            !em.HasComponent<Curve>(movement.Entity)) continue;
                        join.Guides.Add(em.GetComponentData<Curve>(movement.Entity).m_Bezier);
                        return;
                    }
                }
            }
        }

        // A two-lane left exit can join the two rightmost lanes at B.
        // Preserve left-to-right order through the whole group. The outer
        // lane at A and the outer lane at B need not be the same car path.
        private void ShowGroup(JoinPoint join, int first, int count)
        {
            for (int i = 0; i < count; ++i)
            {
                uint road = 1u << (first + i), ramp = 1u << i;
                ShowTurn(join, first + i, join.Outgoing ? road : ramp, join.Outgoing ? ramp : road);
            }
        }

        // An existing taper can add lanes after an exit or remove lanes
        // before an entrance. Traffic can fan out or merge on either side.
        // Require every incoming and outgoing lane to stay connected.
        private bool TaperLanes()
        {
            uint reached = 0;
            for (int i = 0; i < from.Count; ++i)
            {
                uint targets = Follow(1u << i);
                if (targets == 0) return false;
                reached |= targets;
            }
            return to.Count > 0 && reached == (uint.MaxValue >> (32 - to.Count));
        }

        private bool Through(JoinPoint p)
        {
            if (!p.Interior && !p.Existing) return true;
            var taper = p.Source.Transition;
            if (taper?.ReturnChanges == true)
            {
                int entering = p.Outgoing ? taper.ReturnThrough : p.Source.Opposite;
                int leaving = p.Outgoing ? p.Source.Opposite : taper.ReturnThrough;
                if (!ReadPorts(p.Leaving, p.Junction, true, from) || !ReadPorts(p.Entering, p.Junction, false, to) ||
                    from.Count != entering || to.Count != leaving || !TaperLanes()) return false;
            }
            else if (!SameLanes(p.Leaving, p.Junction, p.Entering, p.Source.Opposite)) return false;
            if (!ReadPorts(p.Entering, p.Junction, true, from) || !ReadPorts(p.Leaving, p.Junction, false, to) ||
                from.Count != p.EntryCount || to.Count != p.ExitCount) return false;
            if (taper?.Shared == true && from.Count != to.Count) return TaperLanes();
            if (p.After != null || p.Existing)
            {
                // Match from the unaltered edge, even when two or more lanes
                // split off. A path into an arbitrary lane is insufficient.
                int common = Math.Min(from.Count, to.Count);
                int src = p.RightSide ? 0 : from.Count - common;
                int dst = p.RightSide ? 0 : to.Count - common;
                for (int i = 0; i < common; ++i)
                    if ((Follow(1u << (src + i)) & (1u << (dst + i))) == 0) return false;
                if (!p.Outgoing)
                    for (int i = 0; i < from.Count; ++i)
                        if (Follow(1u << i) == 0) return false;
                if (p.Outgoing || from.Count >= to.Count)
                    return Follow(uint.MaxValue) == (uint.MaxValue >> (32 - to.Count));
                return true;
            }
            for (int i = 0; i < from.Count; ++i)
                if ((Follow(1u << i) & (1u << i)) == 0) return false;
            return true;
        }

        private bool SameLanes(Entity entering, Entity node, Entity leaving, int count)
        {
            if (count == 0) return true;
            if (!ReadPorts(entering, node, true, from) || !ReadPorts(leaving, node, false, to) ||
                from.Count != count || to.Count != count) return false;
            for (int i = 0; i < count; ++i)
                if ((Follow(1u << i) & (1u << i)) == 0) return false;
            return true;
        }

        // With a complete lane drop or gain, verify the entire connector
        // group in order from left to right, including its inner lanes.
        private bool Group(int first, int target, int count)
        {
            for (int i = 0; i < count; ++i)
                if ((Follow(1u << (first + i)) & (1u << (target + i))) == 0) return false;
            return true;
        }

        // Courses for both sides are already ordered along each submitted
        // centreline. Traverse them in traffic direction, including portal cuts.
        private bool Chain(Entity[] roads, int first, int end, HighwayCatalog.Entry type)
        {
            if (type == null || first < 0 || end <= first) return false;
            for (int i = first + 1; i < end; ++i)
            {
                var node = em.GetComponentData<Edge>(roads[i]).m_Start;
                var a = roads[type.Reverse ? i : i - 1];
                var b = roads[type.Reverse ? i - 1 : i];
                if (type.Rail)
                {
                    if (!TrackGeometry.Through(em, a, node, b)) return false;
                    continue;
                }
                ReadJunction(node);
                if (!SameLanes(a, node, b, type.Lanes) || !SameLanes(b, node, a, type.Back)) return false;
            }
            return true;
        }

        internal string Check(EntityManager manager, RoadPlan plan, PreviewGeometry geometry, HighwayCatalog catalog)
        {
            em = manager;
            safeOnly = NeedsUnsafe = false;
            string Test()
            {
                Unsafe = Alternatives = 0;
                if (plan.BuildType?.Rail == true && (plan.Drawing != null || plan.Start != null))
                    return CheckTracks(plan, geometry);
                if (plan.Drawing != null) return CheckDraw(plan, geometry);
                if (plan.Design != null) return CheckNetwork(plan, geometry, catalog);
                var type = plan.BuildType ?? catalog.Find(plan.Prefab);
                return type == null ? "Choose an available road." : CheckRamp(plan, geometry.Roads, type);
            }
            string problem = Test();
            if (problem != null && plan.Design?.Mode == WorkMode.Split && plan.Design.TangentRamp &&
                plan.Design.Pick?.OutsideOnBend is bool outside && plan.Design.Right != outside)
                return "The main road crosses this ramp. Try the " + (outside ? "right" : "left") + " side or turn off Tangent.";
            if (problem == null && Unsafe > 0)
            {
                // A junction may contain unrelated U-turns and crossovers.
                // Report separately whether a required route depends on one.
                int all = Unsafe, shared = Alternatives;
                safeOnly = true;
                NeedsUnsafe = Test() != null;
                Unsafe = all;
                Alternatives = shared;
            }
            return problem;
        }

        private string CheckTracks(RoadPlan plan, PreviewGeometry geometry)
        {
            var edges = geometry.Roads;
            var first = edges[0];
            var last = edges[geometry.Count - 1];
            var start = em.GetComponentData<Edge>(first).m_Start;
            var end = em.GetComponentData<Edge>(last).m_End;
            if (!Chain(edges, 0, geometry.Count, plan.BuildType))
                return "The tracks don’t meet along this bend. Try a wider turn.";
            if (plan.Drawing?.Closed == true)
                return start == end && TrackGeometry.Through(em, last, start, first) ? null :
                    "The tracks don’t meet at the first point. Move the nearest bend.";
            bool Connected(bool atA)
            {
                bool atStart = atA != plan.BuildType.Reverse;
                var node = atStart ? start : end;
                Entity existing;
                if (plan.Drawing != null)
                {
                    var point = atA ? plan.Drawing.Start : plan.Drawing.End;
                    if (!point.Attached) return true;
                    if (!JoinPoint.EndsAt(em, node, point.Node)) return false;
                    existing = atA ? plan.Drawing.Approach : plan.Drawing.Departure;
                }
                else existing = atA ? plan.Start.Entering : plan.End.Leaving;
                return existing != Entity.Null && TrackGeometry.Through(em, existing, node, atStart ? first : last);
            }
            return Connected(true) && Connected(false) ? null :
                "The tracks don’t connect. Check the direction and number of tracks at each end.";
        }

        private string CheckIntersection(JoinPoint join, RoadPlan plan, PreviewGeometry geometry)
        {
            var node = join.Junction;
            if (!join.Complete || join.Entering == Entity.Null || join.Leaving == Entity.Null)
                return "The intersection did not join both sections of the existing road.";
            ReadJunction(node);
            if (!Through(join)) return "The intersection would interrupt traffic on the existing road.";

            bool Turn(Entity incoming, Entity outgoing) =>
                ReadPorts(incoming, node, true, from) && ReadPorts(outgoing, node, false, to) && Follow(uint.MaxValue) != 0;
            bool into = false, outOf = false, starts = false, ends = false;
            int arms = 0;
            for (int i = 0; i < geometry.Count; ++i)
            {
                var id = geometry.Roads[i];
                var edge = em.GetComponentData<Edge>(id);
                if (edge.m_Start != node && edge.m_End != node) continue;
                ++arms;
                starts |= edge.m_Start == node;
                ends |= edge.m_End == node;
                into |= Turn(join.Entering, id) || Turn(join.Leaving, id);
                outOf |= Turn(id, join.Entering) || Turn(id, join.Leaving);
            }
            var routes = plan.Courses;
            bool terminal = !plan.Drawing.Closed &&
                (routes[0].m_StartPosition.m_Entity == join.Anchor ||
                 routes[routes.Length - 1].m_EndPosition.m_Entity == join.Anchor);
            if (arms != (terminal ? 1 : 2)) return "The new road missed its intersection. Move the nearest point.";
            var type = plan.BuildType;
            if ((!into && (type.Back > 0 || (type.Reverse ? ends : starts))) ||
                (!outOf && (type.Back > 0 || (type.Reverse ? starts : ends))))
                return "Traffic cannot turn at this intersection. Change the angle or direction.";
            return null;
        }

        private string CheckDraw(RoadPlan plan, PreviewGeometry geometry)
        {
            var type = plan.BuildType;
            var roads = geometry.Roads;
            if (!Chain(roads, 0, geometry.Count, type)) return "A lane does not continue through the new road.";
            foreach (var join in plan.Drawing.Junctions)
            {
                var issue = CheckIntersection(join, plan, geometry);
                if (issue != null) return issue;
            }
            if (plan.Drawing.Closed)
            {
                var node = em.GetComponentData<Edge>(roads[0]).m_Start;
                ReadJunction(node);
                var last = roads[geometry.Count - 1];
                var incoming = type.Reverse ? roads[0] : last;
                var outgoing = type.Reverse ? last : roads[0];
                if (!SameLanes(incoming, node, outgoing, type.Lanes) || !SameLanes(outgoing, node, incoming, type.Back))
                    return "The lanes do not meet at the first point. Move the nearest bend.";
            }
            bool Connected(bool first)
            {
                var point = first ? plan.Drawing.Start : plan.Drawing.End;
                if (!point.Attached) return true;
                var existing = first ? plan.Drawing.Approach : plan.Drawing.Departure;
                if (existing == Entity.Null) return false;
                var drawn = roads[first != type.Reverse ? 0 : geometry.Count - 1];
                var ends = em.GetComponentData<Edge>(drawn);
                var node = first != type.Reverse ? ends.m_Start : ends.m_End;
                if (!JoinPoint.EndsAt(em, node, point.Node)) return false;
                ReadJunction(node);
                bool Pass(Entity a, Entity b)
                {
                    if (!ReadPorts(a, node, true, from) || !ReadPorts(b, node, false, to)) return false;
                    if (from.Count == to.Count) return Group(0, 0, from.Count);
                    for (int i = 0; i < from.Count; ++i) if (Follow(1u << i) == 0) return false;
                    return Follow(uint.MaxValue) == (uint.MaxValue >> (32 - to.Count));
                }
                var a = first ? existing : drawn;
                var b = first ? drawn : existing;
                return Pass(a, b) && (type.Back == 0 || Pass(b, a));
            }
            if (!Connected(true) || !Connected(false))
                return "The snapped lanes don’t connect. Check the direction and road type.";
            return null;
        }

        // A height-only edit can cross a lane drop, junction or a road
        // with turning restrictions. Compare existing directed connections
        // with the preview instead of requiring equal lane counts.
        private string CheckSlope(RoadPlan plan, PreviewGeometry geometry)
        {
            if (geometry.Count != plan.Courses.Length) return "The slope would change the number of sections.";
            var junctions = new Dictionary<Entity, (Entity Preview, List<int> Arms)>();
            bool Attach(Entity original, Entity preview, int index)
            {
                if (!junctions.TryGetValue(original, out var junction))
                    junctions.Add(original, junction = (preview, new List<int>()));
                if (junction.Preview != preview) return false;
                junction.Arms.Add(index);
                return true;
            }
            for (int i = 0; i < geometry.Count; ++i)
            {
                var real = em.GetComponentData<Edge>(plan.OriginalAt(i));
                var temp = em.GetComponentData<Edge>(geometry.Roads[i]);
                if (!Attach(real.m_Start, temp.m_Start, i) || !Attach(real.m_End, temp.m_End, i))
                    return "Two sections would come apart at the junction.";
            }

            bool Linked(Entity a, Entity node, Entity b)
            {
                if (!em.HasComponent<Road>(a) || !em.HasComponent<Road>(b))
                    return TrackGeometry.Through(em, a, node, b, true);
                return ReadPorts(a, node, true, from) && ReadPorts(b, node, false, to) && Follow(uint.MaxValue) != 0;
            }

            var required = new List<(int From, int To)>();
            foreach (var pair in junctions)
            {
                var junction = pair.Value;
                if (junction.Arms.Count < 2) continue;
                required.Clear();
                int previous = Unsafe;
                ReadJunction(pair.Key);
                int oldUnsafe = Unsafe - previous;
                Unsafe = previous;
                foreach (var i in junction.Arms)
                foreach (var j in junction.Arms)
                    if (i != j && Linked(plan.OriginalAt(i), pair.Key, plan.OriginalAt(j))) required.Add((i, j));
                ReadJunction(junction.Preview);
                // Untouched turn flags are common even on stock lane
                // transitions. Only report additional unsafe turns here.
                Unsafe = Math.Max(previous, Unsafe - oldUnsafe);
                foreach (var movement in required)
                    if (!Linked(geometry.Roads[movement.From], junction.Preview, geometry.Roads[movement.To]))
                        return "The slope would disconnect an existing route at a junction. Try a gentler grade.";
            }
            return null;
        }

        private string CheckNetwork(RoadPlan plan, PreviewGeometry geometry, HighwayCatalog catalog)
        {
            var design = plan.Design;
            var pick = design.Pick;
            var roads = geometry.Roads;
            if (design.Mode == WorkMode.Merge) return CheckMerge(plan, geometry);
            if (design.Mode == WorkMode.Slope) return CheckSlope(plan, geometry);
            if (design.Chain != null)
            {
                int offset = 0;
                if (plan.Moves == null)
                {
                    var error = CheckRun(design.Chain, null);
                    if (error != null) return error;
                }
                else foreach (var edit in plan.Moves)
                {
                    var error = CheckRun(edit.Run, edit.Target);
                    if (error != null) return error;
                }
                return offset == geometry.Count ? null : "This edit would add road sections. Choose a shorter stretch.";

                string CheckRun(RoadRun run, MoveFrame goal)
                {
                    bool copy = design.CopyBeside;
                    int expectedSections = copy ? design.CopyReverse.Length : goal?.Count ?? run.Count;
                    bool Back(int i) => copy ? design.CopyReverse[i] : goal?.Reverse[i] ?? run.Reverse[i];
                    bool flip = copy && design.FlipCopy;
                    if (geometry.Count < offset + expectedSections) return "This edit would add road sections. Choose a shorter stretch.";
                    for (int i = 1; i < expectedSections; ++i)
                    {
                        var ends = em.GetComponentData<Edge>(roads[offset + i - 1]);
                        var join = Back(i - 1) ? ends.m_Start : ends.m_End;
                        var after = em.GetComponentData<Edge>(roads[offset + i]);
                        if (join != (Back(i) ? after.m_End : after.m_Start))
                            return "Two sections would come apart. Reduce the bend.";
                        if (run.Sections[0].Rail)
                        {
                            if (!TrackGeometry.Through(em, roads[offset + i - 1], join, roads[offset + i]))
                                return "A track would end here. Try a gentler grade.";
                            continue;
                        }
                        ReadJunction(join);
                        if (!SameLanes(roads[offset + i - 1], join, roads[offset + i], flip ? run.Backward : run.Forward) ||
                            !SameLanes(roads[offset + i], join, roads[offset + i - 1], flip ? run.Forward : run.Backward))
                            return "A lane would end inside the curve. Reduce the bend.";
                    }
                    offset += expectedSections;
                    return null;
                }
            }
            var parent = design.FirstPart > 0 ? roads[0] : plan.ParentPreview;
            if (parent == Entity.Null) return "Waiting for the junction.";
            var parentEnds = em.GetComponentData<Edge>(parent);
            var node = design.ParentReversed ? parentEnds.m_Start : parentEnds.m_End;
            int first = geometry.First(design.FirstPart), second = geometry.First(design.SecondPart);
            var through = plan.BuildType;
            var branch = plan.SecondType;
            if (!Chain(roads, first, second, through) || !Chain(roads, second, geometry.Count, branch))
                return "The new lanes do not join. Adjust the straight run.";
            var outgoing = roads[through.Reverse != design.Entry ? second - 1 : first];
            bool divide = design.Mode == WorkMode.Divide;
            var side = roads[branch.Reverse != (divide || design.Entry) ? geometry.Count - 1 : second];
            if (pick.First.Rail)
            {
                if (!TrackGeometry.Through(em, parent, node, outgoing, forwardOnly: divide))
                    return "The main track would end at this switch. Give the tracks more room to separate.";
                bool inward = divide || design.Entry;
                return TrackGeometry.Through(em, inward ? side : parent, node, inward ? parent : side, forwardOnly: true)
                    ? null : "The branch misses the switch. Adjust the gap or taper.";
            }
            ReadJunction(node);
            if (divide)
            {
                if (!SameLanes(parent, node, outgoing, pick.Out) || !SameLanes(side, node, parent, pick.In))
                    return "One carriageway would lose its connection. Adjust the separation.";
                return null;
            }
            int count = design.SplitLanes, common = design.CommonCount, lanes = design.ThroughCount;
            int outer = design.Right ? common - count : 0;
            int inner = design.Right ? 0 : common - lanes;
            bool exclusive = design.LaneAction != 0;
            uint turn = (uint.MaxValue >> (32 - count)) << outer;
            if (design.Entry)
            {
                if (!SameLanes(parent, node, outgoing, pick.In))
                    return "The on-ramp would interrupt traffic going the other way.";
                if (!ReadPorts(outgoing, node, true, from) || from.Count != lanes ||
                    !ReadPorts(parent, node, false, to) || to.Count != common || !Group(0, inner, lanes))
                    return "The main road lanes would shift. Adjust the ramp side or gap.";
                if (exclusive && (Follow(uint.MaxValue) & turn) != 0)
                    return "A through lane would feed a dedicated ramp lane. Adjust the taper or road.";
                if (!ReadPorts(side, node, true, from) || from.Count != count || !Group(0, outer, count) ||
                    exclusive && (Follow(uint.MaxValue) & ~turn) != 0)
                    return "The on-ramp misses the outside lanes. Change the taper or gap.";
                return null;
            }
            if (!SameLanes(outgoing, node, parent, pick.In))
                return "The off-ramp would interrupt traffic going the other way. Change the main road.";
            if (!ReadPorts(parent, node, true, from) || from.Count != common ||
                !ReadPorts(outgoing, node, false, to) || to.Count != lanes)
                return "The main road needs a different lane count.";
            if (!Group(inner, 0, lanes)) return "A through lane would end here. Adjust the gap.";
            if (exclusive && Follow(turn) != 0) return "An exit lane would continue through. Adjust the taper or road.";
            if (!ReadPorts(side, node, false, to) || to.Count != count || !Group(outer, 0, count))
                return "An outside lane misses the ramp. Adjust the taper or gap.";
            if (exclusive && Follow(~turn) != 0) return "A through lane would also feed the ramp. Adjust the taper or road.";
            return null;
        }

        private string CheckMerge(RoadPlan plan, PreviewGeometry geometry)
        {
            var design = plan.Design;
            var input = design.Incoming;
            var output = design.Returning;
            var both = design.First;
            var roads = geometry.Roads;
            int mid = geometry.First(design.SecondPart), last = geometry.First(design.StemPart);
            if (!Chain(roads, 0, mid, input) || !Chain(roads, mid, last, output) ||
                !Chain(roads, last, geometry.Count, both)) return "One arm is disconnected. Change the merge length.";
            var fromRoad = design.Pick == design.Inlet ? plan.ParentPreview : plan.OtherParentPreview;
            var toRoad = design.Pick == design.Inlet ? plan.OtherParentPreview : plan.ParentPreview;
            if (fromRoad == Entity.Null || toRoad == Entity.Null) return "Waiting for both road ends.";
            Entity NodeAt(Entity edge, bool end)
            {
                var data = em.GetComponentData<Edge>(edge);
                return end ? data.m_End : data.m_Start;
            }
            var a = NodeAt(fromRoad, design.Inlet.FromEnd);
            var b = NodeAt(toRoad, design.Outlet.FromEnd);
            var stem = roads[both.Reverse ? geometry.Count - 1 : last];
            var junction = NodeAt(stem, both.Reverse);
            if (both.Rail)
            {
                if (!TrackGeometry.Through(em, fromRoad, a, roads[input.Reverse ? mid - 1 : 0]) ||
                    !TrackGeometry.Through(em, roads[output.Reverse ? mid : last - 1], b, toRoad))
                    return "A track misses its approach. Adjust the direction of the merge.";
                return TrackGeometry.Through(em, roads[input.Reverse ? 0 : mid - 1], junction, stem, forwardOnly: true) &&
                    TrackGeometry.Through(em, stem, junction, roads[output.Reverse ? last - 1 : mid], forwardOnly: true)
                    ? null : "The tracks don’t join at the switch. Lengthen the merge.";
            }
            ReadJunction(a);
            if (!SameLanes(fromRoad, a, roads[input.Reverse ? mid - 1 : 0], input.Lanes))
                return "The first road misses a lane. Adjust the merge direction.";
            ReadJunction(b);
            if (!SameLanes(roads[output.Reverse ? mid : last - 1], b, toRoad, output.Lanes))
                return "The returning road misses a lane. Adjust the merge direction.";
            ReadJunction(junction);
            if (!SameLanes(roads[input.Reverse ? 0 : mid - 1], junction, stem, both.Lanes) ||
                !SameLanes(stem, junction, roads[output.Reverse ? last - 1 : mid], both.Back))
                return "The two-way road would lose a lane. Lengthen the merge or change roads.";
            return null;
        }

        private string CheckRamp(RoadPlan plan, Entity[] roads, HighwayCatalog.Entry type)
        {
            var a = plan.Start;
            var b = plan.End;
            int count = plan.NativeCount;
            Entity Part(int index) => roads[type.Reverse ? count - 1 - index : index];
            ReadJunction(a.Junction);
            if (!Through(a)) return "A would lose a through lane. Move the exit.";
            if (!ReadPorts(a.Entering, a.Junction, true, from) || !ReadPorts(Part(0), a.Junction, false, to) ||
                from.Count != a.Source.Count || to.Count != type.Lanes) return "Check the lanes entering the ramp.";
            bool drop = (a.After != null || a.Existing) && from.Count - a.ExitCount == to.Count;
            int first = a.RightSide ? a.ExitCount : 0;
            if (drop && !Group(first, 0, to.Count))
                return "An exit lane misses the connector. Adjust the split at A.";
            uint selected = drop ? (uint.MaxValue >> (32 - to.Count)) << first : 1u << (a.Lane - 1);
            uint mask = Follow(selected);
            if (mask == 0) return $"A{a.Lane} does not feed this ramp. Change the lane.";
            a.Guides.Clear();
            if (drop) ShowGroup(a, first, to.Count);
            else ShowTurn(a, a.Lane - 1, selected, mask);
            for (int i = 0; i < from.Count; ++i)
                if ((selected & (1u << i)) == 0 && (Follow(1u << i) & mask) != 0) ++Alternatives;
            for (int i = 1; i < count; ++i)
            {
                var ends = em.GetComponentData<Edge>(Part(i));
                var node = type.Reverse ? ends.m_End : ends.m_Start;
                ReadJunction(node);
                if (!ReadPorts(Part(i - 1), node, true, from) || !ReadPorts(Part(i), node, false, to) ||
                    from.Count != type.Lanes || to.Count != type.Lanes || !Group(0, 0, type.Lanes) ||
                    (mask = Follow(mask)) == 0)
                    return "The new lanes do not join. Change the curve.";
            }
            ReadJunction(b.Junction);
            if (!Through(b)) return "B would lose a through lane. Move the entrance.";
            if (!ReadPorts(Part(count - 1), b.Junction, true, from) || !ReadPorts(b.Leaving, b.Junction, false, to) ||
                from.Count != type.Lanes || to.Count != b.ExitCount) return "Check the lanes leaving the connector.";
            bool gain = (b.After != null || b.Existing) && b.ExitCount - b.EntryCount == type.Lanes;
            first = b.RightSide ? b.EntryCount : 0;
            if (gain && !Group(0, first, type.Lanes))
                return "A connector lane misses its lane at B. Adjust the merge.";
            uint reachingB = mask;
            mask = Follow(reachingB);
            int target = b.ReceivingLane;
            uint receiving = gain ? (uint.MaxValue >> (32 - type.Lanes)) << first : 1u << (target - 1);
            if ((mask & receiving) == 0) return $"No direct link to lane {target} at B. Change the lane.";
            b.Guides.Clear();
            if (gain) ShowGroup(b, first, type.Lanes);
            else ShowTurn(b, target - 1, reachingB, receiving);
            if ((mask & ~receiving) != 0) ++Alternatives;
            if (type.Back > 0)
            {
                // Also verify the return movement of a two-way connection.
                Entity Other(JoinPoint join) => join.Source.Opposite > 0 ?
                    (join.Outgoing ? join.Entering : join.Leaving) : (join.Outgoing ? join.Leaving : join.Entering);
                if (!ReadPorts(Other(b), b.Junction, true, from) || !ReadPorts(Part(count - 1), b.Junction, false, to) ||
                    to.Count != type.Back || (mask = Follow(uint.MaxValue)) == 0) return "No return movement from B.";
                for (int i = count - 1; i > 0; --i)
                {
                    var ends = em.GetComponentData<Edge>(Part(i));
                    var node = type.Reverse ? ends.m_End : ends.m_Start;
                    ReadJunction(node);
                    if (!ReadPorts(Part(i), node, true, from) || !ReadPorts(Part(i - 1), node, false, to) ||
                        from.Count != type.Back || to.Count != type.Back || (mask = Follow(mask)) == 0)
                        return "The return lanes don’t connect.";
                }
                ReadJunction(a.Junction);
                if (!ReadPorts(Part(0), a.Junction, true, from) || !ReadPorts(Other(a), a.Junction, false, to) ||
                    from.Count != type.Back || Follow(mask) == 0) return "No return movement into A.";
            }
            return null;
        }
    }
}
