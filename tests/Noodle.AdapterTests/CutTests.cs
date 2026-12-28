using System;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Mod;
using Unity.Entities;
using Unity.Mathematics;
using static Noodle.AdapterTests.Program;

namespace Noodle.AdapterTests
{
    internal static class CutTests
    {
        internal static void Run()
        {
            var ends = new Edge { m_Start = new Entity { Index = 1 }, m_End = new Entity { Index = 2 } };
            int tests = 0, rounded = 0;
            var arc = new Bezier4x3(new float3(0, 0, 100), new float3(55.22847f, 0, 100),
                new float3(100, 0, 55.22847f), new float3(100, 0, 0));
            foreach (int side in new[] { -1, 1 })
            foreach (bool entry in new[] { false, true })
            foreach (bool reverse in new[] { false, true })
            foreach (bool cut in new[] { false, true })
            {
                float3 Point(float x, float z) => new float3(x, 0, side * z);
                var bend = new Bezier4x3(Point(-40,15),Point(-18,-5),Point(18,-5),Point(40,15));
                var follow = MathUtils.Cut(bend, entry ? new float2(0,.5f) : new float2(.5f,1));
                if (reverse) { bend = MathUtils.Invert(bend); follow = MathUtils.Invert(follow); }
                var pick = new HighwayPick {
                    First = new HighwaySection { Axis = bend },
                    Second = cut ? null : new HighwaySection { Axis = follow, Ends = ends },
                    Node = entry == reverse ? ends.m_Start : ends.m_End, Entry = entry, Interior = cut,
                    T = .5f, FromEnd = reverse == entry, Position = Point(0,0), Direction = new float2(entry ? -1 : 1,0)
                };
                if (pick.OutsideOnBend != (side > 0)) throw new Exception("Ramp would cross the main road");
            }
            Check(true, "Outside shoulder on 16 bends, both travel and storage directions, cuts and nodes");
            foreach (float change in new[] { -4f, -2f, 2f, 4f })
            {
                var offset = RoadPlan.OffsetAxis(arc, change);
                for (int i = 0; i <= 100; ++i)
                {
                    float d = math.distance(MathUtils.Position(arc.xz, i * .01f), MathUtils.Position(offset.xz, i * .01f));
                    if (math.abs(d - math.abs(change)) > .05f) throw new Exception("Offset curve drift " + d);
                }
            }
            Check(!DrawSession.TunnelView(2.5, 4, false) && !DrawSession.TunnelView(-11.25, 4, false) &&
                DrawSession.TunnelView(-12, 4, false) && DrawSession.TunnelView(-1.25, 4, true) &&
                !DrawSession.TunnelView(0, 4, true), "Drawing follows network-specific tunnel depth");
            // The game identifies new nodes by exact float coordinates. Exercise
            // arbitrary map positions, both travel directions and different
            // storage orders for each replacement prefab, including live B.
            var axis = NetUtils.StraightCurve(new float3(3605, 460.132f, -2350), new float3(3795, 460.132f, -2350));
            var mouth = axis;
            mouth.a.z += 6;
            mouth.b.z += 4;
            Check(CourseSlice.Fork(axis, mouth, 16, 0) && !CourseSlice.Fork(axis, mouth, 0, 24) &&
                !CourseSlice.Fork(axis, mouth, 0, 0), "Balanced exit can recenter at A without moving the far end");
            mouth.d.x += 4;
            mouth.d.y += .1f;
            Check(!CourseSlice.Fork(axis, mouth, 16, 0) && CourseSlice.Fork(axis, mouth, 16, 24),
                "Only a balanced merge can recenter the other end too");
            foreach (bool back in new[] { false, true })
            foreach (float shift in new[] { -2f, 2f })
            {
                var c = back ? MathUtils.Invert(axis) : axis;
                var arm = RoadPlan.OffsetAxis(c, back ? shift : -shift);
                var delta = new float3(0, 0, shift);
                if (!(c.a + delta).Equals(arm.a) || !(c.b + delta).Equals(arm.b) ||
                    !(c.c + delta).Equals(arm.c) || !(c.d + delta).Equals(arm.d))
                    throw new Exception("Ramp rotated a straight or moved a connected through road");
            }
            Check(true, "All four control points of a straight ramp arm shift equally in either direction");
            foreach (var c in new [] { axis, MathUtils.Invert(axis), new Bezier4x3(
                new float3(-5201.21f, 511.18f, -490f), new float3(-5170, 511.3f, -530.67f),
                new float3(-5142, 514.23f, -550), new float3(-5000, 515.2f, -578.05f)) })
            for (int i = 1; i <= 255; ++i)
            {
                float t = i / 257f;
                var pos = MathUtils.Position(c, t);
                var interval = new float2(t * .5f, .5f + t * .5f);
                var split = MathUtils.Cut(c, interval);
                split.b.y += 1.3f;
                split.c.y -= 1.7f;
                if (!CourseSlice.Match(c, split, out var actual, out var restored) ||
                    math.cmax(math.abs(interval - actual)) > .0001f ||
                    math.abs(restored.b.y + 1.3f - split.b.y) > .005f ||
                    math.abs(restored.c.y - 1.7f - split.c.y) > .005f)
                    throw new Exception("Portal slice failed " + t + " " + actual);
                split.b.x += .1f;
                if (CourseSlice.Match(c, split, out _, out _)) throw new Exception("Different road matched at " + t);
                if (!MathUtils.Cut(c, new float2(0,t)).d.Equals(pos) ||
                    !MathUtils.Cut(c, new float2(t,1)).a.Equals(pos)) ++rounded;
                foreach (bool before in new[] { false, true })
                foreach (bool after in new[] { false, true })
                {
                    RoadPlan.Cut(c, ends, t, pos, before, after, out var incoming, out var outgoing);
                    var first = before ? incoming.m_StartPosition : incoming.m_EndPosition;
                    var second = after ? outgoing.m_EndPosition : outgoing.m_StartPosition;
                    var near = before ? incoming.m_EndPosition : incoming.m_StartPosition;
                    var far = after ? outgoing.m_StartPosition : outgoing.m_EndPosition;
                    if ((near.m_Flags & far.m_Flags & first.m_Flags & second.m_Flags & Game.Tools.CoursePosFlags.DisableMerge) == 0)
                        throw new Exception("The game can absorb a neighbour at this cut");
                    if (!first.m_Position.Equals(pos) || !second.m_Position.Equals(pos) ||
                        first.m_Entity != Entity.Null || second.m_Entity != Entity.Null ||
                        near.m_Entity != (before ? ends.m_End : ends.m_Start) ||
                        far.m_Entity != (before ? ends.m_Start : ends.m_End))
                        throw new Exception("Disconnected junction at " + t);
                    ++tests;
                }
            }
            Check(tests == 3060, $"{tests} exact three-way junctions, {rounded} stations exposed different rounding");
        }
    }
}
