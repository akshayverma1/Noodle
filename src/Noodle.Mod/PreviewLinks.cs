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
        private int unsafeCount;
        private Entity lastUnsafe;
        internal Entity FlaggedJunction { get; private set; }
        internal bool NeedsUnsafe => FlaggedJunction != Entity.Null;
        internal string TrackWarning { get; private set; }
        private bool safeOnly;

        private bool Usable(Entity e, bool transit = false)
        {
            if (!em.HasComponent<CarLane>(e) || !em.HasComponent<Lane>(e) ||
                em.HasComponent<Deleted>(e) || em.HasComponent<MasterLane>(e) || em.HasComponent<SecondaryLane>(e))
                return false;
            var car = em.GetComponentData<CarLane>(e);
            if (!transit && (car.m_Flags & CarLaneFlags.PublicOnly) != 0) return false;
            if ((car.m_Flags & (CarLaneFlags.SideConnection | CarLaneFlags.Twoway |
                CarLaneFlags.Forbidden | CarLaneFlags.Runway)) != 0 || car.m_AccessRestriction != Entity.Null)
                return false;
            if (!em.HasComponent<Game.Prefabs.PrefabRef>(e)) return false;
            Entity prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab;
            if (!em.HasComponent<Game.Prefabs.CarLaneData>(prefab)) return false;
            var data = em.GetComponentData<Game.Prefabs.CarLaneData>(prefab);
            return transit ? (data.m_RoadTypes & RoadTypes.Car) != 0 &&
                (data.m_RestrictedCarTypes & Game.Vehicles.CarTypes.PublicTransport) == 0 :
                HighwayLanes.AllowsPersonalCars(data);
        }

        private static int Compare(Port a, Port b) => a.Side.CompareTo(b.Side);

        private bool ReadPorts(Entity edge, Entity node, bool incoming, List<Port> ports, bool transit = false)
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
                if (!em.HasComponent<EdgeLane>(e) || !Usable(e, transit)) continue;
                var delta = em.GetComponentData<EdgeLane>(e).m_EdgeDelta;
                if ((incoming ? delta.y : delta.x) != (start ? 0 : 1)) continue;
                var lane = em.GetComponentData<Lane>(e);
                var path = em.GetComponentData<Curve>(e).m_Bezier;
                ports.Add(new Port { Id = incoming ? lane.m_EndNode : lane.m_StartNode, Curve = path,
                    Side = math.dot(right, (incoming ? path.d.xz : path.a.xz) - (start ? axis.a.xz : axis.d.xz)) });
            }
            ports.Sort(Compare);
            return ports.Count > 0 && ports.Count <= DesignValue.MaxLanes;
        }

        private bool ReadJunction(Entity node, bool transit = false)
        {
            movements.Clear();
            if (!em.HasBuffer<SubLane>(node)) return false;
            bool track = false;
            foreach (var sub in em.GetBuffer<SubLane>(node, true))
            {
                var lane = sub.m_SubLane;
                track |= em.HasComponent<TrackLane>(lane);
                if (!em.HasComponent<NodeLane>(lane) || !Usable(lane, transit)) continue;
                if ((em.GetComponentData<NodeLane>(lane).m_Flags &
                    (NodeLaneFlags.StartBicycleOnly | NodeLaneFlags.EndBicycleOnly)) != 0) continue;
                if ((em.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Unsafe) != 0)
                {
                    ++unsafeCount;
                    lastUnsafe = node;
                    if (safeOnly) continue;
                }
                movements.Add((em.GetComponentData<Lane>(lane), lane));
            }
            return track;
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

        // Vehicles can continue through a lane change even if the game
        // assigns turns to different lane numbers on either side.
        private bool Pass(Entity entering, Entity node, Entity leaving, int required = 1, bool transit = false) =>
            required == 0 || ReadPorts(entering, node, true, from, transit) &&
                ReadPorts(leaving, node, false, to, transit) && Follow(uint.MaxValue) != 0;

        private bool Through(JoinPoint p)
        {
            if (!p.Interior && !p.Existing) return true;
            if (!Pass(p.Entering, p.Junction, p.Leaving)) return false;
            return p.Source.Opposite == 0 || p.Source.Transition?.ReturnThrough == 0 ||
                Pass(p.Leaving, p.Junction, p.Entering);
        }

        // With a complete lane drop or gain, verify the entire connector
        // group in order from left to right, including its inner lanes.
        private bool Group(int first, int target, int count)
        {
            for (int i = 0; i < count; ++i)
                if ((Follow(1u << (first + i)) & (1u << (target + i))) == 0) return false;
            return true;
        }

        private Entity NodeAt(Entity edge, bool end)
        {
            var data = em.GetComponentData<Edge>(edge);
            return end ? data.m_End : data.m_Start;
        }

        // A continuous road needs a route in each direction that carries lanes.
        private bool RoadJoin(Entity a, Entity node, Entity b, int forward, int back)
        {
            ReadJunction(node);
            return Pass(a, node, b, forward) && Pass(b, node, a, back);
        }

        // Courses for both sides are already ordered along each submitted
        // centreline. Traverse them in traffic direction, including portal cuts.
        private bool Chain(Entity[] roads, int first, int end, HighwayCatalog.Entry type)
        {
            if (type == null || first < 0 || end <= first) return false;
            for (int i = first + 1; i < end; ++i)
            {
                var node = NodeAt(roads[i], false);
                var a = roads[type.Reverse ? i : i - 1];
                var b = roads[type.Reverse ? i - 1 : i];
                if (type.Path ? !Pathway.Through(em, a, node, b) : type.Rail ? !TrackGeometry.Through(em, a, node, b) :
                    !RoadJoin(a, node, b, type.Lanes, type.Back)) return false;
            }
            return true;
        }

        internal string Check(EntityManager manager, RoadPlan plan, PreviewGeometry geometry, HighwayCatalog catalog)
        {
            em = manager;
            safeOnly = false;
            FlaggedJunction = Entity.Null;
            TrackWarning = null;
            string Test()
            {
                unsafeCount = 0;
                lastUnsafe = Entity.Null;
                if (plan.Start?.AtJunction == true && !KeepsJunction(plan.Start) ||
                    plan.End?.AtJunction == true && !KeepsJunction(plan.End))
                    return "The new connection would interrupt an existing route at the junction.";
                if (plan.Drawing != null || plan.BuildType?.Road == false && plan.Start != null)
                    return CheckPath(plan, geometry);
                if (plan.Design != null) return CheckNetwork(plan, geometry);
                var type = plan.BuildType ?? catalog.Find(plan.Prefab);
                return type == null ? "Choose an available road." : CheckRamp(plan, geometry.Roads, type);
            }
            string problem = Test();
            if (problem != null && plan.Design?.Mode == WorkMode.Split && plan.Design.TangentRamp &&
                plan.Design.Pick?.OutsideOnBend is bool outside && plan.Design.Right != outside)
                return "The main road crosses this ramp. Try the " + (outside ? "right" : "left") + " side or turn off Tangent.";
            if (problem == null && unsafeCount > 0)
            {
                // A junction may contain unrelated U-turns and crossovers.
                // Report separately whether a required route depends on one.
                safeOnly = true;
                if (Test() != null) FlaggedJunction = lastUnsafe;
            }
            return problem;
        }

        private bool KeepsPaths(Entity a, Entity node, Entity b, Entity nextA, Entity nextNode, Entity nextB)
        {
            var before = Pathway.Routes(em, a, node, b, true, out _);
            if (before == Pathway.Modes.None) return true;
            var after = Pathway.Routes(em, nextA, nextNode, nextB, true, out _);
            return (before & after) == before;
        }

        // Existing intersections can have more than two approaches. Check
        // the actual directed movements, without requiring turns that never
        // existed or dropping cycle or tram routes shared with another mode.
        private bool KeepsJunction(JoinPoint join)
        {
            if (!join.Complete || join.Arms.Count < 2) return false;
            var required = new List<(Entity From, Entity To)>();
            int previous = unsafeCount;
            var oldUnsafeNode = lastUnsafe;
            bool track = ReadJunction(join.Node);
            unsafeCount = previous;
            lastUnsafe = oldUnsafeNode;
            foreach (var a in join.Arms)
            foreach (var b in join.Arms)
            {
                if (a.Key == b.Key) continue;
                if ((Pathway.IsEdge(em, a.Key) || Pathway.IsEdge(em, b.Key)) &&
                    !KeepsPaths(a.Key, join.Node, b.Key, a.Value, join.Junction, b.Value)) return false;
                if (track && TrackGeometry.Through(em, a.Key, join.Node, b.Key, true) &&
                    !TrackGeometry.Through(em, a.Value, join.Junction, b.Value, true)) return false;
                if (em.HasComponent<Road>(a.Key) && em.HasComponent<Road>(b.Key) && Pass(a.Key, join.Node, b.Key))
                    required.Add((a.Value, b.Value));
            }
            if (required.Count == 0) return true;
            ReadJunction(join.Junction);
            foreach (var pair in required)
                if (!Pass(pair.From, join.Junction, pair.To)) return false;
            return true;
        }

        private string CheckIntersection(JoinPoint join, RoadPlan plan, PreviewGeometry geometry)
        {
            var node = join.Junction;
            if (!join.Complete || !join.AtJunction && (join.Entering == Entity.Null || join.Leaving == Entity.Null))
                return "The new branch did not join the selected section.";
            bool path = plan.BuildType.Path;
            bool rail = plan.BuildType.Rail;
            if (!path && !rail) ReadJunction(node);
            if (join.AtJunction ? plan.Drawing != null && !KeepsJunction(join) :
                path ? !Pathway.Through(em, join.Entering, node, join.Leaving) :
                rail ? !TrackGeometry.Through(em, join.Entering, node, join.Leaving) : !Through(join))
                return "The intersection would interrupt an existing route.";

            bool Turn(Entity incoming, Entity outgoing) => path ? Pathway.Through(em, incoming, node, outgoing, forwardOnly: true) :
                rail ? TrackGeometry.Through(em, incoming, node, outgoing, forwardOnly: true) : Pass(incoming, node, outgoing);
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
                if (join.AtJunction)
                {
                    foreach (var arm in join.Arms.Values)
                    {
                        into |= Turn(arm, id);
                        outOf |= Turn(id, arm);
                    }
                }
                else
                {
                    into |= Turn(join.Entering, id) || Turn(join.Leaving, id);
                    outOf |= Turn(id, join.Entering) || Turn(id, join.Leaving);
                }
            }
            var routes = plan.Courses;
            bool terminal = plan.Drawing == null || !plan.Drawing.Closed &&
                (routes[0].m_StartPosition.m_Entity == join.Anchor ||
                 routes[routes.Length - 1].m_EndPosition.m_Entity == join.Anchor);
            if (arms != (terminal ? 1 : 2)) return "The new section missed its junction. Move the nearest point.";
            var type = plan.BuildType;
            if ((!into && (type.Back > 0 || (type.Reverse ? ends : starts))) ||
                (!outOf && (type.Back > 0 || (type.Reverse ? starts : ends))))
            {
                if (rail && plan.Drawing == null)
                {
                    // This is a physical branch and the existing routes passed
                    // the checks above. Missing turns on the new branch are
                    // useful feedback, not a reason to veto the game's preview.
                    string end = join.Outgoing ? "A" : "B";
                    string advice = join.CanFlip ? $" Try Flip {end}." : " Check the approach angle.";
                    TrackWarning ??= $"Some trains may be unable to turn at {end}." + advice;
                    return null;
                }
                return rail ? "Trains cannot make this turn. Try a shallower angle." :
                    path ? "The path cannot join here. Check the path types and travel direction." :
                    "Traffic cannot turn at this intersection. Change the angle or direction.";
            }
            return null;
        }

        // Draw and rail Connect use the same endpoint order, even on a reversed prefab.
        private string CheckPath(RoadPlan plan, PreviewGeometry geometry)
        {
            var type = plan.BuildType;
            var roads = geometry.Roads;
            var drawing = plan.Drawing;
            if (!Chain(roads, 0, geometry.Count, type))
                return type?.Path == true ? "The path breaks along this bend. Try a wider turn." :
                    type?.Rail == true ? "The tracks don’t meet along this bend. Try a wider turn." :
                    "Traffic cannot travel the full length of the new road.";
            if (drawing != null)
            {
                foreach (var join in drawing.Junctions)
                {
                    var issue = CheckIntersection(join, plan, geometry);
                    if (issue != null) return issue;
                }
            }
            var first = roads[0];
            var last = roads[geometry.Count - 1];
            if (drawing?.Closed == true)
            {
                var node = NodeAt(first, false);
                if (type.Path)
                    return node == NodeAt(last, true) && Pathway.Through(em, last, node, first) ? null :
                        "The path does not close at the first point. Move the nearest bend.";
                if (type.Rail)
                    return node == NodeAt(last, true) && TrackGeometry.Through(em, last, node, first) ? null :
                        "The tracks don’t meet at the first point. Move the nearest bend.";
                if (!RoadJoin(type.Reverse ? first : last, node, type.Reverse ? last : first, type.Lanes, type.Back))
                    return "The lanes do not meet at the first point. Move the nearest bend.";
            }
            string connectionError = null;
            bool Connected(bool atA)
            {
                var point = drawing == null ? default : atA ? drawing.Start : drawing.End;
                if (drawing != null && !point.Attached) return true;
                if (drawing == null)
                {
                    var join = atA ? plan.Start : plan.End;
                    if (join.AtJunction || join.Interior)
                    {
                        connectionError = CheckIntersection(join, plan, geometry);
                        return connectionError == null;
                    }
                }
                var existing = drawing == null ? (atA ? plan.Start.Entering : plan.End.Leaving) :
                    (atA ? drawing.Approach : drawing.Departure);
                if (existing == Entity.Null) return false;
                bool atStart = atA != type.Reverse;
                var drawn = atStart ? first : last;
                var node = NodeAt(drawn, !atStart);
                if (drawing != null && !JoinPoint.EndsAt(em, node, point.Node)) return false;
                if (type.Path) return Pathway.Through(em, existing, node, drawn);
                if (type.Rail) return TrackGeometry.Through(em, existing, node, drawn);
                return RoadJoin(atA ? existing : drawn, node, atA ? drawn : existing, 1, type.Back);
            }
            if (Connected(true) && Connected(false)) return null;
            if (connectionError != null) return connectionError;
            if (type.Path) return "The paths don’t connect. Check the path type at each end.";
            return type.Rail ? "The tracks don’t connect. Check the direction and number of tracks at each end." :
                "The snapped lanes don’t connect. Check the direction and road type.";
        }

        // A relocation can cross a lane drop, junction or a road
        // with turning restrictions. Compare existing directed connections
        // with the preview instead of requiring equal lane counts.
        private string CheckRelocation(RoadPlan plan, PreviewGeometry geometry, bool transit = false)
        {
            if (geometry.Count != plan.Courses.Length) return "This edit would change the number of sections.";
            var move = plan.Move;
            Entity Original(int index, Entity node)
            {
                var id = plan.OriginalAt(index);
                if (id != Entity.Null || move == null) return id;
                // A newly inserted grip has two new sections, and undo
                // combines those sections. Compare the original approach
                // at each surviving outer junction in both directions.
                for (int i = 0; i < move.Removed; i++)
                {
                    var old = move.Run.Sections[move.Cut + i];
                    if (old.Ends.m_Start == node || old.Ends.m_End == node) return old.Id;
                }
                return Entity.Null;
            }
            if (move?.Added == 2)
            {
                var problem = CheckNewGrip(move, geometry.Roads, transit);
                if (problem != null) return problem;
            }
            var junctions = new Dictionary<Entity, (Entity Preview, List<int> Arms)>();
            bool Attach(Entity original, Entity preview, int index)
            {
                if (original == Entity.Null) return move?.Added == 2;
                if (Original(index, original) == Entity.Null) return false;
                if (!junctions.TryGetValue(original, out var junction))
                    junctions.Add(original, junction = (preview, new List<int>()));
                if (junction.Preview != preview) return false;
                junction.Arms.Add(index);
                return true;
            }
            for (int i = 0; i < geometry.Count; ++i)
            {
                var course = plan.Courses[i];
                var temp = em.GetComponentData<Edge>(geometry.Roads[i]);
                if (!Attach(course.m_StartPosition.m_Entity, temp.m_Start, i) ||
                    !Attach(course.m_EndPosition.m_Entity, temp.m_End, i))
                    return "Two sections would come apart at the junction.";
            }

            var required = new List<(int From, int To)>();
            foreach (var pair in junctions)
            {
                var junction = pair.Value;
                if (junction.Arms.Count < 2) continue;
                required.Clear();
                int previous = unsafeCount;
                bool track = ReadJunction(pair.Key, transit);
                int oldUnsafe = unsafeCount - previous;
                unsafeCount = previous;
                foreach (var i in junction.Arms)
                foreach (var j in junction.Arms)
                {
                    if (i == j) continue;
                    var from = Original(i, pair.Key);
                    var to = Original(j, pair.Key);
                    if (transit && (!em.HasComponent<Road>(from) || !em.HasComponent<Road>(to))) continue;
                    if (Pathway.IsEdge(em, from) || Pathway.IsEdge(em, to))
                    {
                        if (!KeepsPaths(from, pair.Key, to, geometry.Roads[i], junction.Preview, geometry.Roads[j]))
                            return "This edit would disconnect an existing walking or cycling route.";
                        continue;
                    }
                    if (em.HasComponent<Road>(from) && em.HasComponent<Road>(to) && Pass(from, pair.Key, to, transit: transit))
                        required.Add((i, j));
                    // A boulevard may carry road traffic and tram movements
                    // simultaneously. A four-track switch may send just one
                    // pair to this arm. Preserve the routes it actually had.
                    if (!transit && track)
                    {
                        int count = TrackGeometry.Routes(em, from, pair.Key, to);
                        if (count > 0 && TrackGeometry.Routes(em, geometry.Roads[i], junction.Preview, geometry.Roads[j]) < count)
                            return "This edit would disconnect an existing track at the junction. Try a gentler curve or grade.";
                    }
                }
                ReadJunction(junction.Preview, transit);
                // Untouched turn flags are common even on stock lane
                // transitions. Only report additional unsafe turns here.
                unsafeCount = Math.Max(previous, unsafeCount - oldUnsafe);
                foreach (var movement in required)
                    if (!Pass(geometry.Roads[movement.From], junction.Preview, geometry.Roads[movement.To], transit: transit))
                        return transit ? "This move would disconnect a public transport route at a junction." :
                            move != null ? "This move would disconnect an existing route at a junction. Shorten the drag." :
                            plan.Design.Mode == WorkMode.Slope ?
                            "The slope would disconnect an existing route at a junction. Try a gentler grade." :
                            "This bend would disconnect an existing route at a junction. Try less smoothing or a smaller bend.";
            }
            return null;
        }

        private string CheckNewGrip(MoveEdit edit, Entity[] roads, bool transit)
        {
            var i = edit.Cut;
            var a = roads[i];
            var b = roads[i + 1];
            var host = edit.Run.Sections[i];
            if (edit.Target.Reverse[i]) (a, b) = (b, a);
            var node = NodeAt(a, true);
            if (node != NodeAt(b, false)) return "The two sections would come apart at the new node.";
            if (transit && (host.Path || host.Rail)) return null;
            if (host.Path) return Pathway.Through(em, a, node, b) ? null : "The path would break at the new node.";
            if (host.Rail) return TrackGeometry.Through(em, a, node, b) ? null : "The track would break at the new node.";
            int forward = ReadPorts(host.Id, host.Ends.m_End, true, from, transit) ? 1 : 0;
            int backward = ReadPorts(host.Id, host.Ends.m_Start, true, from, transit) ? 1 : 0;
            ReadJunction(node, transit);
            if (!Pass(a, node, b, forward, transit) || !Pass(b, node, a, backward, transit))
                return transit ? "Public transport can’t cross the new node." : "Traffic can’t cross the new node.";
            if (transit) return null;
            if (em.HasBuffer<SubLane>(host.Id))
                foreach (var sub in em.GetBuffer<SubLane>(host.Id, true))
                {
                    var lane = sub.m_SubLane;
                    if (!em.HasComponent<TrackLane>(lane) || em.HasComponent<Deleted>(lane)) continue;
                    if (!TrackGeometry.Through(em, a, node, b)) return "The new node would disconnect a tram route.";
                    break;
                }
            return null;
        }

        private string CheckNetwork(RoadPlan plan, PreviewGeometry geometry)
        {
            var design = plan.Design;
            var pick = design.Pick;
            var roads = geometry.Roads;
            if (design.Mode == WorkMode.Merge) return CheckMerge(plan, geometry);
            // A bus-only turn cannot substitute for an existing car turn,
            // and a road with no personal car lanes can still carry buses.
            if (design.Mode == WorkMode.Move)
                return CheckRelocation(plan, geometry) ?? CheckRelocation(plan, geometry, transit: true);
            if (design.Mode == WorkMode.Slope || design.Mode == WorkMode.Smooth) return CheckRelocation(plan, geometry);
            if (design.Chain != null)
            {
                int offset = 0;
                var error = CheckRun(design.Chain);
                if (error != null) return error;
                return offset == geometry.Count ? null : SectionCount(offset);

                string SectionCount(int expected) =>
                    $"Expected {expected} sections. Cities II produced {geometry.Count}. Check the highlighted stretch.";

                string CheckRun(RoadRun run)
                {
                    bool copy = design.CopyBeside;
                    int expectedSections = copy ? design.CopyReverse.Length : run.Count;
                    bool Back(int i) => copy ? design.CopyReverse[i] : run.Reverse[i];
                    if (geometry.Count < offset + expectedSections) return SectionCount(offset + expectedSections);
                    Entity previous = Entity.Null;
                    int prior = -1;
                    for (int i = 0; i < expectedSections; ++i)
                    {
                        // The game can subdivide a copied bridge. The pieces
                        // of a backwards course are in reverse travel order.
                        int end = copy ? i + 1 == expectedSections ? geometry.Count : geometry.First(i + 1) : offset + 1;
                        for (int j = offset; j < end; j++)
                        {
                            var current = roads[Back(i) ? end - 1 - (j - offset) : j];
                            if (prior >= 0)
                            {
                                var problem = CheckPair(previous, prior, current, i, j);
                                if (problem != null) return problem;
                            }
                            previous = current;
                            prior = i;
                        }
                        offset = end;
                    }
                    return null;

                    string CheckPair(Entity before, int a, Entity after, int b, int section)
                    {
                        var join = NodeAt(before, !Back(a));
                        if (join == Entity.Null || join != NodeAt(after, Back(b)))
                            return "Two sections would come apart. Reduce the bend.";
                        if (run.Sections[0].Path)
                            return Pathway.Through(em, before, join, after) ? null :
                                "The two path sections would no longer connect.";
                        if (run.Sections[0].Rail)
                        {
                            // Geometry already matched both edges and their
                            // anchors. Only their temporary lane links may be
                            // uncertain, never the physical join itself.
                            bool fresh = copy && plan.CopySources != null && plan.Originals == null;
                            if (!TrackGeometry.CheckJoin(TrackGeometry.Through(em, before, join, after),
                                fresh, design.Anarchy, section, out var issue)) return issue;
                            TrackWarning ??= issue;
                            return null;
                        }
                        int forward = run.Forward, backward = run.Backward;
                        if (copy)
                        {
                            // Test directions present on both approach mouths.
                            // A tram stop or lane change can break the usual
                            // assumption of equal car counts along a run.
                            var x = plan.CopySources[a];
                            var y = plan.CopySources[b];
                            var exit = NodeAt(x, !Back(a));
                            var entry = NodeAt(y, Back(b));
                            forward = ReadPorts(x, exit, true, from) && ReadPorts(y, entry, false, to) ? 1 : 0;
                            backward = ReadPorts(y, entry, true, from) && ReadPorts(x, exit, false, to) ? 1 : 0;
                        }
                        return RoadJoin(before, join, after, forward, backward) ? null :
                            "Traffic cannot follow this curve. Reduce the bend.";
                    }
                }
            }
            var parent = design.FirstPart > 0 ? roads[0] : plan.ParentPreview;
            if (parent == Entity.Null) return "Waiting for the junction.";
            var node = NodeAt(parent, !design.ParentReversed);
            int first = geometry.First(design.FirstPart), second = geometry.First(design.SecondPart);
            var through = plan.BuildType;
            var branch = plan.SecondType;
            if (!Chain(roads, first, second, through) || !Chain(roads, second, geometry.Count, branch))
                return "The new lanes do not join. Adjust the straight run.";
            var outgoing = roads[through.Reverse != design.Entry ? second - 1 : first];
            if (pick.SharedRamp && (!ElevationProfile.SameStructure(em, pick.First.Id, parent) ||
                !ElevationProfile.SameStructure(em, pick.Second.Id, outgoing)))
                return "The game would change the structure of the through road at this ramp.";
            bool divide = design.Mode == WorkMode.Divide;
            var side = roads[branch.Reverse != (divide || design.Entry) ? geometry.Count - 1 : second];
            if (pick.First.Path)
            {
                bool inward = divide || design.Entry;
                return Pathway.Through(em, parent, node, outgoing, forwardOnly: divide && through.Back == 0) &&
                    Pathway.Through(em, inward ? side : parent, node, inward ? parent : side, forwardOnly: branch.Back == 0) ?
                    null : "A path misses the fork. Adjust the gap or taper.";
            }
            if (pick.First.Rail)
            {
                if (!TrackGeometry.Through(em, parent, node, outgoing, forwardOnly: divide))
                    return "This branch would cut off the main track. Give the tracks more room to separate.";
                bool inward = divide || design.Entry;
                return TrackGeometry.Through(em, inward ? side : parent, node, inward ? parent : side, forwardOnly: true)
                    ? null : "The branch misses the main track. Adjust the gap or taper.";
            }
            ReadJunction(node);
            if (divide)
            {
                if (!Pass(parent, node, outgoing, pick.Out) || !Pass(side, node, parent, pick.In))
                    return "One carriageway would lose its connection. Adjust the separation.";
                return null;
            }
            // The branch and both through directions must work. Additional
            // turns or shared lanes are the game's lane assignment choice.
            if (design.Entry)
            {
                if (!Pass(parent, node, outgoing, pick.In)) return "The on-ramp would cut off traffic going the other way.";
                if (!Pass(outgoing, node, parent)) return "The main road would stop at the merge.";
                if (!Pass(side, node, parent)) return "Traffic cannot merge onto the main road. Adjust the taper or gap.";
            }
            else
            {
                if (!Pass(outgoing, node, parent, pick.In)) return "The off-ramp would cut off traffic going the other way.";
                if (!Pass(parent, node, outgoing)) return "The main road would stop at the exit.";
                if (!Pass(parent, node, side)) return "Traffic cannot take the exit. Adjust the taper or gap.";
            }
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
            var a = NodeAt(fromRoad, design.Inlet.FromEnd);
            var b = NodeAt(toRoad, design.Outlet.FromEnd);
            var stem = roads[both.Reverse ? geometry.Count - 1 : last];
            var junction = NodeAt(stem, both.Reverse);
            if (both.Path)
                return Pathway.Through(em, fromRoad, a, roads[input.Reverse ? mid - 1 : 0]) &&
                    Pathway.Through(em, roads[output.Reverse ? mid : last - 1], b, toRoad) &&
                    Pathway.Through(em, roads[input.Reverse ? 0 : mid - 1], junction, stem, forwardOnly: input.Back == 0) &&
                    Pathway.Through(em, stem, junction, roads[output.Reverse ? last - 1 : mid], forwardOnly: output.Back == 0) ?
                    null : "A path misses the merge. Adjust the length or direction.";
            if (both.Rail)
            {
                if (!TrackGeometry.Through(em, fromRoad, a, roads[input.Reverse ? mid - 1 : 0]) ||
                    !TrackGeometry.Through(em, roads[output.Reverse ? mid : last - 1], b, toRoad))
                    return "A track misses its approach. Adjust the direction of the merge.";
                return TrackGeometry.Through(em, roads[input.Reverse ? 0 : mid - 1], junction, stem, forwardOnly: true) &&
                    TrackGeometry.Through(em, stem, junction, roads[output.Reverse ? last - 1 : mid], forwardOnly: true)
                    ? null : "The tracks don’t join here. Lengthen the merge.";
            }
            ReadJunction(a);
            if (!Pass(fromRoad, a, roads[input.Reverse ? mid - 1 : 0], input.Lanes))
                return "The first road misses a lane. Adjust the merge direction.";
            ReadJunction(b);
            if (!Pass(roads[output.Reverse ? mid : last - 1], b, toRoad, output.Lanes))
                return "The returning road misses a lane. Adjust the merge direction.";
            ReadJunction(junction);
            if (!Pass(roads[input.Reverse ? 0 : mid - 1], junction, stem, both.Lanes) ||
                !Pass(stem, junction, roads[output.Reverse ? last - 1 : mid], both.Back))
                return "The two-way road would lose a lane. Lengthen the merge or change roads.";
            return null;
        }

        private string CheckRamp(RoadPlan plan, Entity[] roads, HighwayCatalog.Entry type)
        {
            var a = plan.Start;
            var b = plan.End;
            int count = plan.NativeCount;
            Entity Part(int index) => roads[type.Reverse ? count - 1 - index : index];
            // A node click picks the junction as a whole. Keep the set of
            // connector lanes reachable from any arm for the next seam.
            uint JunctionMask(JoinPoint join, Entity connector, bool into, uint selectedLanes)
            {
                uint result = 0;
                foreach (var arm in join.Arms.Values)
                    if (ReadPorts(into ? arm : connector, join.Junction, true, from) &&
                        ReadPorts(into ? connector : arm, join.Junction, false, to))
                        result |= Follow(selectedLanes);
                return result;
            }
            ReadJunction(a.Junction);
            if (!Through(a)) return "Through traffic would stop at A. Move the exit.";
            if (!a.AtJunction && (!ReadPorts(a.Entering, a.Junction, true, from) || !ReadPorts(Part(0), a.Junction, false, to) ||
                from.Count != a.Source.Count || to.Count != type.Lanes)) return "Check the lanes entering the ramp.";
            bool drop = (a.After != null || a.Existing) && from.Count - a.ExitCount == to.Count;
            int first = a.RightSide ? a.ExitCount : 0;
            if (drop && !Group(first, 0, to.Count))
                return "An exit lane misses the connector. Adjust the split at A.";
            uint selected = drop ? (uint.MaxValue >> (32 - to.Count)) << first : 1u << (a.Lane - 1);
            uint mask = a.AtJunction ? JunctionMask(a, Part(0), true, uint.MaxValue) : Follow(selected);
            if (a.AtJunction && mask == 0) return "No traffic can enter the connection from junction A.";
            if (mask == 0) return $"A{a.Lane} does not feed this ramp. Change the lane.";
            if (!safeOnly && !a.AtJunction)
            {
                a.Guides.Clear();
                if (drop) ShowGroup(a, first, to.Count);
                else ShowTurn(a, a.Lane - 1, selected, mask);
            }
            // Carry the reachable lanes across each seam in travel order.
            // Part(i) has the same physical junction for both directions.
            bool Cross(int i, bool returning)
            {
                var node = NodeAt(Part(i), type.Reverse);
                ReadJunction(node);
                int lanes = returning ? type.Back : type.Lanes;
                return ReadPorts(Part(returning ? i : i - 1), node, true, from) &&
                    ReadPorts(Part(returning ? i - 1 : i), node, false, to) &&
                    from.Count == lanes && to.Count == lanes && (mask = Follow(mask)) != 0;
            }
            for (int i = 1; i < count; ++i)
                if (!Cross(i, false)) return "The new lanes do not join. Change the curve.";
            ReadJunction(b.Junction);
            if (!Through(b)) return "Through traffic would stop at B. Move the entrance.";
            if (!b.AtJunction && (!ReadPorts(Part(count - 1), b.Junction, true, from) || !ReadPorts(b.Leaving, b.Junction, false, to) ||
                from.Count != type.Lanes || to.Count != b.ExitCount)) return "Check the lanes leaving the connector.";
            bool gain = (b.After != null || b.Existing) && b.ExitCount - b.EntryCount == type.Lanes;
            first = b.RightSide ? b.EntryCount : 0;
            if (gain && !Group(0, first, type.Lanes))
                return "A connector lane misses its lane at B. Adjust the merge.";
            uint reachingB = mask;
            mask = b.AtJunction ? JunctionMask(b, Part(count - 1), false, reachingB) : Follow(reachingB);
            if (b.AtJunction && mask == 0) return "No traffic can leave the connection at junction B.";
            int target = b.ReceivingLane;
            uint receiving = gain ? (uint.MaxValue >> (32 - type.Lanes)) << first : 1u << (target - 1);
            if (!b.AtJunction && (mask & receiving) == 0) return $"No direct link to lane {target} at B. Change the lane.";
            if (!safeOnly && !b.AtJunction)
            {
                b.Guides.Clear();
                if (gain) ShowGroup(b, first, type.Lanes);
                else ShowTurn(b, target - 1, reachingB, receiving);
            }
            if (type.Back > 0)
            {
                // Also verify the return movement of a two-way connection.
                Entity Other(JoinPoint join) => join.Source.Opposite > 0 ?
                    (join.Outgoing ? join.Entering : join.Leaving) : (join.Outgoing ? join.Leaving : join.Entering);
                if (b.AtJunction ? (mask = JunctionMask(b, Part(count - 1), true, uint.MaxValue)) == 0 :
                    !ReadPorts(Other(b), b.Junction, true, from) || !ReadPorts(Part(count - 1), b.Junction, false, to) ||
                    to.Count != type.Back || (mask = Follow(uint.MaxValue)) == 0) return "No return movement from B.";
                for (int i = count - 1; i > 0; --i)
                    if (!Cross(i, true)) return "The return lanes don’t connect.";
                ReadJunction(a.Junction);
                if (a.AtJunction ? JunctionMask(a, Part(0), false, mask) == 0 :
                    !ReadPorts(Part(0), a.Junction, true, from) || !ReadPorts(Other(a), a.Junction, false, to) ||
                    from.Count != type.Back || Follow(mask) == 0) return "No return movement into A.";
            }
            return null;
        }
    }
}
