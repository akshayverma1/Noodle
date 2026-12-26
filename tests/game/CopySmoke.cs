using System;
using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private sealed class CopyCase
        {
            internal RoadPlan Smoothed, Copy;
            internal bool Failed, Rail;
            internal double Distance;
        }
        private readonly CopyCase[] offsets = { new CopyCase(), new CopyCase { Rail = true } };

        // Equal end headings and positions would let an endpoint-only
        // generator replace the entire bend with a straight road.
        private void RunCopies()
        {
            int tick = frame++ - 9000, index = tick / 100, step = tick % 100;
            if (index == offsets.Length)
            {
                tool.TestPlan = null;
                tool.TestLimits = false;
                tool.Command("connect");
                tool.Command("reset");
                frame = 9500;
                return;
            }
            var test = offsets[index];
            if (test.Failed) return;
            string title = test.Rail ? "rail" : "road";
            try
            {
                var origin = refinementCentre + new float3(-470, 0, 468 + 96 * index);
                float3 P(int i) => origin + new float3(i * 56, 0, i == 2 || i == 3 ? 18 : 0);
                void Pick(bool a)
                {
                    var p = P(a ? 0 : 5);
                    if (!HighwayPick.TryPick(EntityManager, GradeEdge(p, a), p, tool.Design.Mode, left,
                        out var pick, out string message) || pick.First.Rail != test.Rail) throw new Exception(message);
                    tool.PickNetwork(pick);
                }
                if (step == 0)
                {
                    tool.Command("connect");
                    tool.Command("reset");
                    tool.TestLimits = true;
                    quitAt = UnityEngine.Time.realtimeSinceStartup + 90;
                }
                if (step == 3)
                {
                    var courses = new NetCourse[5];
                    for (int i = 0; i < courses.Length; ++i)
                        courses[i] = RoadPlan.Course(NetUtils.StraightCurve(P(i), P(i+1)), Entity.Null, Entity.Null, 0, 1);
                    tool.TestPlan = new RoadPlan(test.Rail ? TestTrackType() : tool.Highways.Stock(2).Prefab, courses);
                }
                if (step == 14) Apply("Seed offset " + title);
                if (step == 28)
                {
                    tool.Command("smooth");
                    Pick(true); Pick(false);
                }
                if (step == 40)
                {
                    var p = test.Smoothed = tool.Pending;
                    if (p == null || p.Courses.Length != 5 || p.Originals == null ||
                        p.Courses[2].m_Curve.a.z - origin.z < 10 || p.Courses[2].m_Curve.d.z - origin.z < 10)
                        throw new Exception("Lost surveyed bend. " + tool.BuildStatus);
                    Apply("Fit saved bend " + title);
                }
                if (step == 55)
                {
                    tool.Command("draw");
                    tool.Command("parallel");
                    Pick(!test.Rail); Pick(test.Rail);
                    tool.Command(test.Rail ? "copySame" : "copyOpposite");
                    tool.Command(test.Rail ? "left" : "right");
                    tool.Command("set-gap:3.75");
                }
                if (step == 70)
                {
                    var p = test.Copy = tool.Pending;
                    if (p == null || p.Originals != null || !tool.Design.CopyBeside)
                        throw new Exception("Invalid new alignment. " + tool.BuildStatus);
                    test.Distance = tool.Design.Chain.Sections[0].Width + 3.75;
                    Apply("Offset " + title);
                }
                if (step == 86) VerifyCopy(test, false);
            }
            catch (Exception ex)
            {
                test.Failed = true;
                tool.TestPlan = null;
                tool.Command("reset");
                Mod.Log.Warn($"Parallel copy failed {title} at {step} " + ex);
            }
        }

        private void VerifyCopy(CopyCase test, bool reload)
        {
            if (test.Failed) return;
            var originals = test.Smoothed.Courses;
            var copies = test.Copy.Courses;
            foreach (var road in originals)
            {
                var c = road.m_Curve;
                var old = GradeEdge(c.a,true);
                if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(old).m_Bezier, c))
                    throw new Exception("Original changed when copied");
            }
            float worst = 0;
            Entity previous = Entity.Null;
            for (int i = 0; i < copies.Length; i++)
            {
                var c = copies[i].m_Curve;
                var id = GradeEdge(c.a, true);
                var live = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                if (!JoinPoint.Same(live,c) || HighwaySection.Read(EntityManager,id,true)?.Rail != test.Rail)
                    throw new Exception("Different applied copy");
                if (i > 0 && test.Rail)
                {
                    // This fixture selects the track from B to A. Check
                    // the shared node, independent of native storage order.
                    var before = EntityManager.GetComponentData<Edge>(previous);
                    var after = EntityManager.GetComponentData<Edge>(id);
                    var join = after.m_Start == before.m_End || after.m_Start == before.m_Start
                        ? after.m_Start : after.m_End;
                    if (join != before.m_Start && join != before.m_End || HighwaySection.Degree(EntityManager, join) != 2 ||
                        !TrackGeometry.Through(EntityManager, previous, join, id))
                        throw new Exception("Parallel track disconnected at " + i);
                }
                previous = id;
                for (int j = 0; j <= 24; ++j)
                {
                    float2 q = MathUtils.Position(live.xz,j / 24f);
                    float gap = float.PositiveInfinity;
                    foreach (var road in originals)
                    {
                        var axis = road.m_Curve.xz;
                        MathUtils.Distance(axis, q, out float t);
                        for (int k = 0; k < 5; k++)
                        {
                            var v = MathUtils.Tangent(axis,t);
                            t = math.saturate(t + math.dot(v, q - MathUtils.Position(axis,t)) / math.lengthsq(v));
                        }
                        gap = math.min(gap, math.distance(q, MathUtils.Position(axis,t)));
                    }
                    worst = math.max(worst, math.abs(gap - (float)test.Distance));
                }
            }
            if (!test.Rail)
            {
                var a = GradeEdge(copies[copies.Length-1].m_Curve.a,true);
                var b = GradeEdge(copies[0].m_Curve.d,false);
                void Through(Entity from, Entity to, string scenario)
                {
                    const string pair = "A1->B1";
                    if (!RouteProbe.Check(EntityManager, from, to, out var report, pair)) throw new Exception(report);
                    if (!PathProbe.Check(World, from, to, out var paths)) throw new Exception(paths);
                    if (!reload) archive.RecordRoute(EntityManager, from, to, pair, scenario: scenario);
                }
                Through(GradeEdge(originals[0].m_Curve.a, true),
                    GradeEdge(originals[originals.Length - 1].m_Curve.d, false), "spiral-source");
                Through(a, b, "spiral-copy");
            }
            if (!(worst < .04f)) throw new Exception("Offset spacing changed " + worst);
            Mod.Log.Info($"PASS fitted {(test.Rail ? "rail" : "road")} and parallel copy, reload {reload}, " +
                $"{copies.Length} sections, spacing error {worst:F4} m");
        }
    }
}
