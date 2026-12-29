using System;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Noodle.Mod;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.AdapterTests
{
    internal static class TransitionTests
    {
        internal static void Run()
        {
            CheckRepeatedConnection();
            CheckRoundedJunction();
            CheckSmooth();
            var node = new Entity { Index = 101 };
            var origin = new float3(10, 4, 0);
            bool InRange(float x, float y, float r, float length = 80) =>
                HighwayLanes.InNodeRange(origin, origin + new float3(length, 0, 0), origin + new float3(x, y, 0),
                    origin + new float3(x, 0, 2), r);
            Program.Check(InRange(11, 0, 1) && InRange(-11, 0, 1) && InRange(17, 0, 20) &&
                !InRange(26, 0, 38) && !InRange(12, 0, 24, 32) && !InRange(0, 9, 30),
                "Connect should offer the node on both approaches, leave the middle free and respect elevation");
            HighwaySection Road(bool entering, int count, bool reverse, float shift = 0)
            {
                var end = new Entity { Index = entering ? 103 : 104 };
                var p = new float3(0, 2, shift);
                var f = new float3(entering ? -95 : 95, 2, shift);
                bool tail = entering != reverse;
                var road = new HighwaySection
                {
                    Id = new Entity { Index = entering ? 105 : 106 },
                    Axis = NetUtils.StraightCurve(tail ? f : p, tail ? p : f),
                    Ends = new Edge { m_Start = tail ? end : node, m_End = tail ? node : end },
                    Forward = reverse ? 0 : count, Backward = reverse ? count : 0, Width = 4 + 4 * count
                };
                for (int i = 0; i < count; i++)
                    road.Snapshot.Add(LaneTests.Line(entering ? -90 : 7, entering ? -7 : 90,
                        shift - (count - 1) * 2 + i * 4, reverse ? 1 : 0, reverse ? 0 : 1));
                return road;
            }

            foreach (bool reversedA in new[] { false, true })
            foreach (bool reversedB in new[] { false, true })
            {
                var a = Road(true, 3, reversedA);
                var b = Road(false, 3, reversedB);
                a.Type = new Entity { Index = 401 };
                b.Type = new Entity { Index = 402 };
                var hit = new float3(0, 2, -4);
                foreach (bool entry in new[] { false, true })
                foreach (bool swap in new[] { false, true })
                {
                    if (!HighwayPick.RampTransition(node, hit, swap ? b : a, swap ? a : b,
                        hit, entry, false, true, out var lanes) || !lanes.Transition.Continuous ||
                        lanes.Transition.Wide != (entry ? b : a) || lanes.Transition.Narrow != (entry ? a : b) ||
                        lanes.Transition.Exit == entry || lanes.NearestLane != 3)
                        throw new Exception("Mixed type ramp snap lost the shared outside lane");
                    if (!lanes.CanChangeLanes || lanes.Departure != b)
                        throw new Exception("Lane maths must edit the departure at a continuous node");
                }
                if (!HighwayPick.RampTransition(node, hit, a, Road(false, 2, reversedB),
                    hit, true, false, true, out var drop) || drop.Transition.Shared || !drop.Transition.Exit ||
                    drop.ChangedLanes != 1)
                    throw new Exception("Shared ramp fallback hid a dedicated lane drop");
                var off = new HighwayPick { First = a, Second = b, Node = node,
                    HoldFirst = true, FromEnd = !reversedA, Right = true };
                var on = off.AsRamp(true);
                Program.Check(on.First == b && on.Second == a && on.Node == node && on.Entry && on.Right &&
                    on.Out == 3 && on.In == 0 && on.Direction.x < -.999f && on.FromEnd == reversedB &&
                    on.Position.Equals(new float3(0, 2, 0)) && on.HoldLast && !on.HoldFirst,
                    "Switch to an entry at a road boundary without moving the pick");
                var again = on.AsRamp(false);
                Program.Check(again.First == a && again.Second == b && again.Node == node && !again.Entry &&
                    again.Out == 3 && again.Direction.x > .999f && again.HoldFirst && !again.HoldLast &&
                    !off.Entry && off.First == a, "Switch back to the original exit in both storage directions");

                foreach (bool left in new[] { false, true })
                {
                    void TwoWay(HighwaySection section, bool entering, bool reverse)
                    {
                        section.Forward = section.Backward = 2;
                        section.Width = 20;
                        section.Snapshot.Clear();
                        float from = entering ? -90 : 7, to = entering ? -7 : 90;
                        float start = reverse ? 1 : 0;
                        foreach (float z in new[] { 2f, 6f })
                        {
                            float offset = left ? z : -z;
                            section.Snapshot.Add(LaneTests.Line(from, to, offset, start, 1 - start));
                            section.Snapshot.Add(LaneTests.Line(to, from, -offset, 1 - start, start));
                        }
                    }
                    TwoWay(a, true, reversedA);
                    TwoWay(b, false, reversedB);
                    foreach (bool entry in new[] { false, true })
                    foreach (bool westbound in new[] { false, true })
                    foreach (bool swap in new[] { false, true })
                    {
                        var surface = new float3(0, 2, westbound != left ? 6 : -6);
                        if (!HighwayPick.RampTransition(node, new float3(0, 2, 0), swap ? b : a, swap ? a : b,
                            surface, entry, left, true, out var lanes) || !lanes.Transition.Continuous ||
                            lanes.Transition.Wide != (westbound != entry ? b : a) ||
                            lanes.NearestLane != (left ? 1 : 2))
                            throw new Exception("Mixed two-way ramp snapped to the wrong carriageway");
                    }
                }
            }
            Program.Check(true, "Mixed-prefab ramps use the selected carriageway in either traffic convention");

            int checks = 0;
            int alignments = 0;
            foreach (bool exit in new[] { true, false })
            foreach (bool reverse in new[] { false, true })
            foreach (bool other in new[] { false, true })
            foreach (bool left in new[] { false, true })
            foreach (int size in new[] { 1, 2 })
            {
                var wide = Road(exit, size + 2, reverse);
                var narrow = Road(!exit, 2, other);
                var centre = new float3(0, 2, 0);
                bool Pick(float x, float z, out HighwayLanes section) =>
                    HighwayLanes.TryTransition(node, centre, wide, narrow, new float3(x, 2, z),
                        exit, left, false, out section);
                foreach (float x in new[] { -14f, -7f, 0, 7f, 14f })
                foreach (float z in new[] { -4f, 0, 4f })
                {
                    int expected = z == 0 ? (left ? 1 : size + 2) : z > 0 ? 1 : size + 2;
                    if (!Pick(x, z, out var road) || road.NearestLane != expected || road.ChangedLanes != size ||
                        road.Edge != wide.Id || road.Reversed != reverse || road.Along || road.CanChangeLanes ||
                        road.Transition.Through != 2 || road.Transition.Node != node || road.Runway(expected, true) != 0)
                        throw new Exception("Unstable lane drop/gain");
                    var pose = road.Pose(expected);
                    if (pose.X != 0 || pose.Tx != 1 || Math.Abs(pose.Y - (expected == 1 ? -1 : 1) * (2 + 2*size)) > .001)
                        throw new Exception("The contact must be at the junction, not the trimmed lane end");
                    float axle = (float)-pose.Y;
                    float side = math.sign(axle);
                    foreach (float near in new[] { 0f, exit ? -3 : 3, exit ? -7 : 7 })
                    {
                        float3 grass = new float3(near, 2, axle + 5 * side);
                        if (Math.Abs(road.SnapDistance(grass, exit) - 5) > .001 ||
                            road.SnapDistance(grass + new float3(0, 0, 4 * side), exit) <= HighwayLanes.SnapMetres ||
                            !float.IsPositiveInfinity(road.SnapDistance(grass + new float3(0, 9, 0), exit)))
                            throw new Exception("Snapping from grass missed the taper or selected another level");
                    }
                    checks++;
                }
                if (Pick(40, 0, out _) || Pick(-40, 0, out _) || Pick(0, 28, out _) ||
                    HighwayLanes.TryTransition(node, centre, wide, narrow, centre, !exit, left, true, out _) ||
                    HighwayLanes.TryTransition(node, centre, wide, Road(!exit, size + 2, other), centre,
                        exit, left, true, out _)) throw new Exception("Snapped to an unrelated section");
                var same = Road(!exit, size + 2, other);
                foreach (float x in new[] { -12, 0, 12 })
                {
                    // At the other end of a 2 -> 3 (or 2 -> 4) taper there
                    // is no spare lane. Keep the selected side and the taper.
                    if (!HighwayLanes.TryTransition(node, centre, narrow, wide, new float3(x, 2, -4),
                        !exit, left, false, out var shared, allowShared: true) ||
                        !shared.Transition.Shared || shared.Transition.Continuous || shared.ChangedLanes != 0 ||
                        shared.Count != 2 || shared.Edge != narrow.Id || shared.Transition.Through != size + 2 ||
                        shared.Transition.Exit != !exit || shared.Transition.Correction(true) != 0 ||
                        shared.Transition.Correction(false) != 0 || shared.NearestLane != 2)
                        throw new Exception("Reversed lane gain/drop failed to snap as a shared turn");
                    if (!HighwayLanes.TryTransition(node, centre, wide, same, new float3(x, 2, -4),
                        exit, left, false, out var continuous, allowShared: true) ||
                        !continuous.Transition.Continuous || continuous.ChangedLanes != 0 ||
                        continuous.Transition.Correction(true) != 0 || continuous.Transition.Correction(false) != 0 ||
                        continuous.NearestLane != size + 2 || continuous.Runway(1, true) != 0 ||
                        continuous.Transition.Node != node)
                        throw new Exception("Ordinary node snapping changed through lanes or picked the wrong side");
                }
                narrow = Road(!exit, 2, other, 2);
                if (!Pick(0, 0, out var shifted) || shifted.NearestLane != size + 2)
                    throw new Exception("Missed the exposed lane when the opposite edge lined up");

                foreach (bool right in new[] { false, true })
                foreach (float offset in new[] { -4f, -2f, 0, 2f, 4f })
                foreach (bool held in new[] { false, true })
                {
                    narrow = Road(!exit, 2, other, offset);
                    if (!Pick(0, right ? -4 : 4, out var selected)) throw new Exception("Lost taper");
                    var t = selected.Transition;
                    float expectedZ = (right ? 2 : -2) * size;
                    float correction = t.Correction(right);
                    if (Math.Abs(correction - (offset - expectedZ)) > .001)
                        throw new Exception("Failed to account for existing lateral alignment");
                    bool end = narrow.Ends.m_End == node;
                    var far = end ? narrow.Axis.a : narrow.Axis.d;
                    var edit = t.Aligned(correction, held, far);
                    var c = edit.m_Curve;
                    if ((end ? edit.m_EndPosition : edit.m_StartPosition).m_Entity != node ||
                        !(end ? edit.m_EndPosition : edit.m_StartPosition).m_Position.Equals(centre) ||
                        (end ? edit.m_StartPosition : edit.m_EndPosition).m_Entity != t.Far ||
                        Math.Abs((end ? c.d : c.a).z - expectedZ) > .001 ||
                        Math.Abs((end ? c.c : c.b).z - expectedZ) > .001 ||
                        held && !(end ? edit.m_StartPosition : edit.m_EndPosition).m_Position.Equals(far) ||
                        Math.Abs((end ? c.a : c.d).z - expectedZ) > .001 ||
                        Math.Abs((end ? c.b : c.c).z - expectedZ) > .001)
                        throw new Exception("Taper alignment displaced the junction or adjacent section");
                    for (int i = 0; i < 2; ++i)
                        if (Math.Abs(-expectedZ + t.NarrowOffsets[i] - t.Offsets[i + (right ? 0 : size)]) > .001)
                            throw new Exception("Through lane jog");
                    ++alignments;
                }
            }
            Program.Check(checks == 480, "480 lane-change snaps across both sides of the node, reversed edges and trimmed lanes");
            Program.Check(checks * 3 == 1440, "1,440 approaches from grass near the road mouth, junction gap and visible lane end");
            Program.Check(alignments == 640, "640 offsets at centred and pre-aligned lane gains and losses, free and connected far ends");
        }

        private static void CheckRoundedJunction()
        {
            // Bulldozing the road beyond a return ramp leaves both arms
            // west of a rounded node. They no longer form a lane taper.
            var node = new Entity { Index = 71 };
            var centre = new float3(0, 2, 0);
            var main = new HighwaySection
            {
                Id = new Entity { Index = 72 }, Ends = new Edge { m_End = node }, Width = 24,
                Forward = 2, Backward = 2, Axis = NetUtils.StraightCurve(new float3(-80, 2, 0), centre)
            };
            foreach (float z in new[] { 2f, 6f })
            {
                main.Snapshot.Add(LaneTests.Line(-80, -9, z, 0, 1));
                main.Snapshot.Add(LaneTests.Line(-9, -80, -z, 1, 0));
            }
            foreach (bool reverse in new[] { false, true })
            foreach (bool first in new[] { false, true })
            {
                var ramp = new HighwaySection
                {
                    Id = new Entity { Index = 73 }, Ends = new Edge { m_Start = node }, Width = 8,
                    Forward = reverse ? 0 : 1, Backward = reverse ? 1 : 0,
                    Axis = new Bezier4x3(centre, new float3(-30, 2, 0), new float3(-50, 2, 22), new float3(-80, 2, 22))
                };
                ramp.Snapshot.Add(new HighwayLanes.Piece(reverse ? MathUtils.Invert(ramp.Axis) : ramp.Axis,
                    reverse ? new float2(1, 0) : new float2(0, 1)));
                Program.Check(!HighwayLanes.TryTransition(node, centre, main, ramp, centre, first, false, true,
                    out _, allowShared: true), "A two-way highway and one-way return do not form a lane taper");
                foreach (int degree in new[] { 2, 3 })
                {
                    Program.Check(HighwayLanes.AtNode(ramp, node, centre, degree, first, out var pick) &&
                        pick.JunctionNode == node && pick.Station == 0 && pick.Reversed == reverse &&
                        pick.AtJunction && !pick.OpenOneWay && !pick.CanChangeLanes,
                        "A one-way arm remains selectable as A or B before and after removing the third arm");
                }
                Program.Check(HighwayLanes.AtNode(main, node, centre, 2, first, out var road) && road.Station == 1 &&
                    road.Count == 2 && road.Opposite == 2, "Both directions can use the rounded highway end");
                float Distance(float x, float y = 0) => road.SnapDistance(centre + new float3(x, y, 0), first);
                Program.Check(Distance(11) == 0 && Distance(16) == 4 && Distance(21) > HighwayLanes.SnapMetres &&
                    Distance(-13) > HighwayLanes.SnapMetres && float.IsPositiveInfinity(Distance(11, 9)),
                    "Snap includes the rounded surface and nearby grass without capturing the stretch or another level");

                // Cities can shift the junction between the two mouths.
                // The main highway still ends at z = 0. Its lanes are
                // trimmed by 9 m and are stored in neither driver's order.
                var shifted = centre + new float3(0, 0, 4);
                float sign = first ? 1 : -1;
                HighwayLanes Pick(float z)
                {
                    if (!HighwayLanes.TryRoundStub(node, shifted, reverse ? main : ramp, reverse ? ramp : main,
                        centre + new float3(1, 0, sign * z), first, out var pick))
                        throw new Exception("Missing return stub");
                    return pick;
                }
                road = Pick(6);
                Program.Check(road.Edge == main.Id && road.RoundStub && road.NearestLane == 1 &&
                    road.JunctionPosition.Equals(shifted), "Both arm orders pick the main highway and retain its actual node");
                LaneTests.RoundStubAuto(road, first);
                foreach (int lane in new[] { 1, 2 })
                {
                    var expected = centre + new float3(0, 0, sign * (10 - lane * 4));
                    var full = road.OpenMouth(main.Axis, lane, new[] { -6f, -2f }, out var contact);
                    var single = road.OpenMouth(main.Axis, lane, new[] { 0f }, out _);
                    Program.Check(math.distance(centre, full) < .001f && math.distance(expected, contact) < .001f &&
                        math.distance(single, expected) < .001f && Math.Abs(road.Pose(lane).Y + expected.z) < .001,
                        "The full highway stays centred and a single lane follows the selected grip");
                }
                var through = new HighwaySection { Ends = new Edge { m_Start = node }, Axis =
                    NetUtils.StraightCurve(centre, new float3(80, 2, 0)) };
                Program.Check(!HighwayLanes.TryRoundStub(node, centre, main, through, centre, first, out _),
                    "An ordinary through road is not a return stub");
            }
        }

        private static void CheckRepeatedConnection()
        {
            HighwayLanes Junction(bool start, float z)
            {
                var node = new Entity { Index = start ? 32 : 33 };
                var line = LaneTests.Line(start ? -100 : 0, start ? 0 : -100, z, 0, 1);
                var section = new HighwaySection { Id = new Entity { Index = start ? 34 : 35 },
                    Forward = 1, Width = 8, Axis = line.Curve };
                if (start) section.Ends.m_End = node;
                else section.Ends.m_Start = node;
                section.Snapshot.Add(line);
                if (!HighwayLanes.AtNode(section, node, start ? line.Curve.d : line.Curve.a, 3, start, out var pick))
                    throw new Exception("Cannot select one-way road arm");
                return pick;
            }
            foreach (bool anarchy in new[] { false, true })
            foreach (int sign in new[] { -1, 1 })
            {
                var session = new ConnectSession();
                session.SetAnarchy(anarchy);
                session.Pick(Junction(true, 0));
                session.Pick(Junction(false, sign * 120));
                var curve = session.Path;
                Program.Check(!session.Loop && curve != null && curve.At(curve.Length / 2).X > 15 &&
                    curve.At(0).Tx > .6 && curve.At(curve.Length).Tx < -.6,
                    "Curve follows opposite approaches at existing road junctions");
                var road = new HighwayCatalog.Entry { Lanes = 1 };
                session.Edit("reverseA");
                Program.Check(session.CanFlipCurve(true, road) && session.CanFlipCurve(false, road) &&
                    session.Path != null && session.Path.At(0).Tx < -.6 && session.Path.At(session.Path.Length).Tx < -.6,
                    "Flip A changes only the exit curve at a one-way junction");
                session.Edit("reverseA");
                session.Edit("straight");
                Program.Check(session.Path != null && Math.Abs(session.Path.Length - 120) < .01 &&
                    Math.Abs(session.Path.At(60).X) < .01, "Straight keeps the direct junction link");
                session.Edit("curve");
                session.Edit("set-angle:0");
                Program.Check(session.Path != null && session.Path.At(0).Tx > .9999 &&
                    session.Path.At(session.Path.Length).Tx < -.9999, "An explicit 0 degree turn stays tangent");
            }
        }

        private static void CheckSmooth()
        {
            var widths = new[] { -5f, -1f, 3f };
            Program.Check(RoadRun.GuideOffset(widths, LaneAlignment.Left) == -5 &&
                RoadRun.GuideOffset(widths, LaneAlignment.Center) == -1 &&
                RoadRun.GuideOffset(widths, LaneAlignment.Right) == 3, "Smooth follows the outer or center lane on an asymmetric road");
            CheckForkAlignment();
            var node = new Entity { Index = 201 };
            var middle = new float3(513, 48, -1265);
            HighwaySection Arm(int id, float x, float z, bool reverse = false)
            {
                var far = new Entity { Index = id + 100 };
                var point = middle + new float3(x, 2, z);
                return new HighwaySection
                {
                    Id = new Entity { Index = id }, Type = new Entity { Index = id + 200 },
                    Ends = new Edge { m_Start = reverse ? far : node, m_End = reverse ? node : far },
                    Axis = NetUtils.StraightCurve(reverse ? point : middle, reverse ? middle : point)
                };
            }
            var west = Arm(1, -80, 0, true);
            var east = Arm(2, 80, 7, true);
            var north = Arm(3, -5, 64);
            var south = Arm(4, 0, -56);
            var search = new SectionSearch(west.Ends.m_Start);
            var fork = Arm(5, 80, -7);
            search.Visit(west.Ends.m_Start, west.Id, node, 80);
            search.Visit(west.Ends.m_Start, north.Id, east.Ends.m_Start, 500);
            foreach (var arm in new[] { east, north, south, fork })
                search.Visit(node, arm.Id, arm.Ends.m_Start == node ? arm.Ends.m_End : arm.Ends.m_Start, 80);
            bool Found(Entity target, Entity id) => search.TryGet(target, out var p) &&
                p.Parent == node && p.Depth == 2 && p.Edge == id && p.Distance == 160;
            Program.Check(Found(east.Ends.m_Start, east.Id) && Found(north.Ends.m_End, north.Id) &&
                Found(south.Ends.m_End, south.Id) && Found(fork.Ends.m_End, fork.Id),
                "All arms at a fork remain reachable. The shorter route beats a long single section.");
            int count = 0;
            while (search.Next(out _)) ++count;
            Program.Check(count == 6, "Only the best route is queued for each target");
            var delta = new float3(-7, 1.5f, 4);
            var shift = RoadRun.TranslateEnds(north.Axis, delta, default);
            var both = RoadRun.TranslateEnds(east.Axis, delta, -delta);
            Program.Check(shift.a.Equals(middle + delta) && shift.b.Equals(north.Axis.b + delta) &&
                shift.c.Equals(north.Axis.c) && shift.d.Equals(north.Axis.d) &&
                both.a.Equals(east.Axis.a + delta) && both.b.Equals(east.Axis.b + delta) &&
                both.c.Equals(east.Axis.c - delta) && both.d.Equals(east.Axis.d - delta),
                "Each side street keeps its tangent and its fixed end, including a link with two moved ends");

            foreach (int side in new[] { -1, 1 })
            {
                var median = new RoadRun.Median();
                void Lane(float x, LaneFlags flags = 0) => median.Include(new NetCompositionLane
                    { m_Flags = LaneFlags.Road | flags, m_Position = new float3(x * side, 0, 0) });
                Lane(-4, LaneFlags.Invert);
                Lane(-8, LaneFlags.Invert);
                Lane(-2, LaneFlags.Master);
                Lane(-2, LaneFlags.Parking);
                Lane(-2, LaneFlags.BicyclesOnly);
                if (median.Offset(default, false).HasValue) throw new Exception("False median on one-way road");
                Lane(4);
                Lane(0, LaneFlags.PublicOnly | LaneFlags.Track);
                if (median.Offset(default, false) != -2 * side || median.Offset(default, true) != 2 * side)
                    throw new Exception("Active transit lane missing from the median");
                var platform = new NetCompositionData { m_MiddleOffset = -1.5f * side,
                    m_State = CompositionState.HasBackwardRoadLanes | CompositionState.HasForwardRoadLanes |
                        CompositionState.SeparatedCarriageways };
                if (median.Offset(platform, false) != -1.5f * side || median.Offset(platform, true) != 1.5f * side)
                    throw new Exception("Asymmetric platform median offset was ignored");
            }
            Program.Check(true, "Smooth uses the active platform or lane median in both traffic conventions");
            var bend = new Bezier4x3(middle - new float3(80, 3, 0), middle - new float3(32, 1, 0),
                middle + new float3(49, 0, 13), middle + new float3(72, 5, 60));
            foreach (bool reverse in new[] { false, true })
            foreach (float offset in new[] { -2f, 2f })
            {
                var curve = reverse ? MathUtils.Invert(bend) : bend;
                var first = MathUtils.Cut(curve, new float2(0, .5f));
                var last = MathUtils.Cut(curve, new float2(.5f, 1));
                var axes = new[] { RoadPlan.OffsetAxis(first, -offset), RoadPlan.OffsetAxis(last, offset) };
                var offsets = new[] { offset, -offset };
                if (math.distance(axes[0].d, axes[1].a) < 3.99f) throw new Exception("Expected offset mouths");
                var road = new HighwaySection { Width = 16 };
                var wider = new HighwaySection { Width = 24 };
                if (RoadRun.KeepCopyOffset(road, road, 2, axes[0], axes[1]) ||
                    !RoadRun.KeepCopyOffset(road, wider, 2, axes[0], axes[1]) ||
                    !RoadRun.KeepCopyOffset(road, road, 3, axes[0], axes[1]))
                    throw new Exception("Parallel confused a bend with a lane change or junction");
                RoadRun.CenterMedians(axes, offsets);
                if (math.distance(axes[0].a, curve.a) > .001f || math.distance(axes[1].d, curve.d) > .001f ||
                    !axes[0].d.Equals(axes[1].a) || math.distance(axes[0].d, first.d) > .001f)
                    throw new Exception("Midpoint lost across an asymmetric lane change");
                var aligned = new[] { RoadPlan.OffsetAxis(axes[0], -offset), RoadPlan.OffsetAxis(axes[1], offset) };
                var before = aligned[0];
                var after = aligned[1];
                var a = math.normalizesafe(before.d.xz - before.c.xz);
                var b = math.normalizesafe(after.b.xz - after.a.xz);
                if (math.dot(a, b) < .99999f || math.distance(before.d.xz + MathUtils.Right(a) * offset,
                    after.a.xz - MathUtils.Right(b) * offset) > .001f)
                    throw new Exception("The median or its tangent moved when restoring the road axes");
            }
            Program.Check(true, "Smooth fits one continuous median across offset mouths in both directions");
        }

        private static void CheckForkAlignment()
        {
            var exits = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.HashSet<int>>
            {
                [0] = new System.Collections.Generic.HashSet<int> { 4, 5 },
                [1] = new System.Collections.Generic.HashSet<int> { 4 },
                [2] = new System.Collections.Generic.HashSet<int>(),
                [3] = new System.Collections.Generic.HashSet<int>()
            };
            Program.Check(JunctionRoutes.PairCount(exits) == 2 && !JunctionRoutes.CanPair(exits),
                "A branch can take two of four tracks without terminating the other two");
            exits[0].Remove(5);
            Program.Check(JunctionRoutes.PairCount(exits) == 1, "Detect the loss of one branch track");

            var centre = new float3(135, 18, 240);
            var forward = math.normalize(new float2(4, 3));
            var normal = MathUtils.Right(forward);
            float3 Point(float along, float side)
            {
                var p = forward * along + normal * side;
                return centre + new float3(p.x, 0, p.y);
            }
            var id = new Entity { Index = 59 };
            foreach (bool rail in new[] { false, true })
            foreach (bool first in new[] { false, true })
            foreach (bool inverted in new[] { false, true })
            foreach (int sign in new[] { -1, 1 })
            {
                var lanes = rail ? new[] { -7.5f, -2.5f, 2.5f, 7.5f } : new[] { -3.5f, 0f, 3.5f };
                var branch = rail ? new[] { -2.5f, 2.5f } : new[] { -1.75f, 1.75f };
                var other = rail ? branch : new[] { 0f };
                var trunk = NetUtils.StraightCurve(Point(-90, 0), centre);
                var pick = new Bezier4x3(centre, Point(20, 0), Point(60, sign * 8), Point(105, sign * 18));
                var side = new Bezier4x3(centre, Point(21, 0), Point(53, -sign * 7), Point(95, -sign * 16));
                if (!first)
                {
                    trunk = MathUtils.Invert(trunk);
                    pick = MathUtils.Invert(pick);
                    side = MathUtils.Invert(side);
                }
                if (!RoadRun.Fork.TryMatch(id, first, trunk, pick, side, lanes, branch, other, out var fork, oneWay: !rail))
                    throw new Exception("Did not recognize a tangential split or merge");
                if (fork.Dedicated == rail) throw new Exception("Wrong fork treatment for roads or tracks");
                if (!rail)
                {
                    Bezier4x3 Arm(float shift, float angle)
                    {
                        var arm = NetUtils.StraightCurve(Point(0, shift),
                            Point(80, shift + 80 * math.tan(math.radians(angle))));
                        return first ? arm : MathUtils.Invert(arm);
                    }
                    foreach (float angle in new[] { 0f, 2f, 5f, 8f, -2f })
                    {
                        var upper = Arm(sign * 1.75f, sign * angle);
                        var lower = Arm(-sign * 3.5f, -sign * 2f);
                        bool clean = angle >= 0 && angle <= 5;
                        if (!RoadRun.Fork.TryMatch(id, first, trunk, upper, lower, lanes, branch, other,
                                out var split, true) || split.Aligned != clean ||
                            !RoadRun.Fork.TryMatch(id, first, trunk, lower, upper, lanes, other, branch,
                                out var merge, true) || merge.Aligned != clean || fork.Aligned)
                            throw new Exception("Smooth misclassified a divided highway at " + angle);
                    }
                }
                if (!rail && (!RoadRun.Fork.TryMatch(id, first, trunk, pick, side, lanes, branch, branch,
                    out var shared, oneWay: true) || shared.Dedicated))
                    throw new Exception("A shared lane was assigned to two dedicated branches");
                float expected = (first ? sign : -sign) * (rail ? 5 : 1.75f);
                if (math.abs(fork.SelectedShift - expected) > .001f) throw new Exception("Wrong branch lane group");
                var shifts = new float[4];
                var joins = new RoadRun.Fork[4];
                joins[2] = fork;
                RoadRun.FollowForks(shifts, joins, first ? 2 : 1);
                for (int i = 0; i < shifts.Length; ++i)
                    if (math.abs(shifts[i] - ((i < 2) == first ? expected : 0)) > .001f)
                        throw new Exception("Moved a lane change upstream");
                // Rotate the fitted tangent. A branch that was merely
                // translated would now kink where it leaves the switch.
                var turn = math.normalize(forward + .25f * normal);
                var guide = NetUtils.StraightCurve(centre - new float3(50 * turn.x, 0, 50 * turn.y), centre);
                if (!first) guide = MathUtils.Invert(guide);
                var fitted = RoadPlan.OffsetAxis(guide, -expected);
                if (inverted) side = MathUtils.Invert(side);
                bool start = first != inverted;
                var aligned = fork.AlignSide(fitted, side, start);
                var outward = math.normalizesafe(start ? aligned.b.xz - aligned.a.xz : aligned.c.xz - aligned.d.xz);
                if (math.dot(outward, turn) < .99999f ||
                    !(start ? aligned.d.Equals(side.d) && aligned.c.Equals(side.c) :
                        aligned.a.Equals(side.a) && aligned.b.Equals(side.b)))
                    throw new Exception("Rotated the wrong end of the branch");
                var origin = fork.Mouth(fitted).xz;
                var right = MathUtils.Right(first ? turn : -turn);
                void CheckTracks(float2 mouth, float[] group, bool high)
                {
                    int at = high ? lanes.Length - group.Length : 0;
                    for (int i = 0; i < group.Length; ++i)
                        if (math.distance(origin + right * lanes[at + i], mouth + right * group[i]) > .001f)
                            throw new Exception("Physical track or lane moved off its continuation");
                }
                CheckTracks(centre.xz, branch, expected > 0);
                CheckTracks(start ? aligned.a.xz : aligned.d.xz, other, expected < 0);
                if (rail) continue;
                // A custom ramp overlaps the selected road and leaves at
                // an angle. Move and turn the junction with the main road.
                var ramp = new Bezier4x3(Point(0, -sign), Point(21, -sign * 5), Point(53, -sign * 7), Point(95, -sign * 16));
                if (!start) ramp = MathUtils.Invert(ramp);
                var newMouth = Point(5, 3);
                var newAxis = NetUtils.StraightCurve(newMouth, newMouth + new float3(80 * turn.x, 0, 80 * turn.y));
                var moved = fork.FollowRoad(pick, first ? newAxis : MathUtils.Invert(newAxis), ramp, start);
                var expectedMouth = newMouth.xz - sign * MathUtils.Right(turn);
                var expectedHandle = expectedMouth + 21 * turn - sign * 4 * MathUtils.Right(turn);
                if (math.distance(start ? moved.a.xz : moved.d.xz, expectedMouth) > .001f ||
                    math.distance(start ? moved.b.xz : moved.c.xz, expectedHandle) > .001f ||
                    !(start ? moved.c.Equals(ramp.c) && moved.d.Equals(ramp.d) : moved.a.Equals(ramp.a) && moved.b.Equals(ramp.b)))
                    throw new Exception("Smooth changed a ramp's overlap, angle or far controls");
            }
            Program.Check(true, "Smooth preserves split tracks and merging lanes in both directions and storage orders");
        }
    }
}
