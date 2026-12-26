using System;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Mod;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.AdapterTests
{
    internal static class TransitionTests
    {
        internal static void Run()
        {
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
            }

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
                        road.Edge != wide.Id || road.Reversed != reverse || road.Along ||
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
    }
}
