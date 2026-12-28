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
        // The mixed one-way/two-way join intentionally lacks a return
        // movement. Cross another track away from its nodes without
        // splitting it or changing its existing two-way connection.
        private void QueueParallelTrackCheck()
        {
            var em = EntityManager;
            float3 P(float x, float z) => origin + new float3(x, 0, z);
            var a = P(448, -510);
            var b = P(528, -510);
            var c = P(608, -510);
            var crossing = P(574, -544);
            var middle = P(574, -606);
            var end = P(574, -644);
            var shift = new float3(0, 0, -80);
            HighwaySection from = null, to = null, first = null, last = null;
            int previewSections = 0;
            void Require(bool result, string reason)
            {
                if (!result) throw new Exception(reason + ". " + tool.BuildStatus + " " + tool.RoutingNote);
            }
            void Pick(HighwaySection track, float3 at)
            {
                Require(HighwayPick.TryPick(em, track.Id, at, WorkMode.Parallel, left, out var pick, out var why), why);
                tool.PickNetwork(pick);
            }
            editorChecks.Enqueue(("Parallel across an existing track under Anarchy", 80, step =>
            {
                if (step == 0)
                {
                    tool.Command("connect");
                    tool.Command("reset");
                    SetTestAnarchy(true);
                }
                if (step == 3)
                {
                    var single = tool.Highways.TrackVariant(TrackTypes.Train, false, 0).Prefab;
                    var pair = tool.Highways.TrackVariant(TrackTypes.Train, true, 0).Prefab;
                    NetCourse Line(float3 x, float3 y) =>
                        RoadPlan.Course(NetUtils.StraightCurve(x, y), Entity.Null, Entity.Null, 0, 1);
                    tool.TestPlan = new RoadPlan(single,
                        new[] { Line(a, b), Line(b, c), Line(crossing, middle), Line(middle, end) },
                        types: new[] { single, pair, pair, pair });
                }
                if (step == 16) Apply("Seed parallel track crossing");
                if (step == 31)
                {
                    from = HighwaySection.ReadHeight(em, GradeEdge(a, true));
                    to = HighwaySection.ReadHeight(em, GradeEdge(c, false));
                    first = HighwaySection.ReadHeight(em, GradeEdge(crossing, true));
                    last = HighwaySection.ReadHeight(em, GradeEdge(end, false));
                    Require(TrackGeometry.Through(em, first.Id, first.Ends.m_End, last.Id), "Missing existing rail route");
                    tool.Command("parallel");
                    tool.Command("reset");
                    SetTestAnarchy(false);
                    Pick(from, a);
                    Pick(to, c);
                    tool.Command("copySame");
                    tool.Command("left");
                    tool.Command("set-gap:8");
                }
                if (step == 46)
                {
                    Require(!tool.CanBuild && (!tool.NativeAllowed || tool.BuildStatus.Contains("track connection")),
                        "A missing return movement must block without Anarchy");
                    SetTestAnarchy(true);
                    tool.Command("right");
                    float gap = -shift.z - math.max(from.Width, to.Width);
                    tool.Command("set-gap:" + gap.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                if (step == 61)
                {
                    Require(tool.CanBuild && !tool.NeedsReview && tool.RoutingNote.Contains("copied sections"),
                        "Expected a buildable track overlap with a connection warning");
                    previewSections = tool.Pending.NativeCount;
                    Apply("Parallel track crossing with Anarchy");
                }
                if (step != 80) return;
                var leftEdge = GradeEdge(a + shift, true);
                var rightEdge = GradeEdge(c + shift, false);
                // Cities II can subdivide the copy near the crossing. Walk
                // the physical chain independently of the missing return
                // movement and require a separate, two-edge node at each cut.
                var chain = RouteProbe.Chain(em, leftEdge, rightEdge, track: true);
                Require(chain.Count == 2 * previewSections - 1, "Built track differs from the validated preview");
                var point = a + shift;
                bool changedType = false;
                for (int i = 0; i < chain.Count; i += 2)
                {
                    var part = HighwaySection.ReadHeight(em, chain[i]);
                    Require(part != null && part.Type == (changedType ? to.Type : from.Type) &&
                        math.distance(part.Axis.a, point) < .025f && part.Axis.d.x > point.x &&
                        math.distance(part.Axis.d.yz, point.yz) < .025f, "Unexpected copied track section " + i / 2);
                    if (i > 0)
                        Require(part.Ends.m_Start == chain[i - 1] && HighwaySection.Degree(em, chain[i - 1]) == 2,
                            "The copy lost its join or merged with the crossing");
                    if (i + 1 < chain.Count) Require(part.Ends.m_End == chain[i + 1], "Reversed copied track");
                    point = part.Axis.d;
                    changedType |= math.distance(point, b + shift) < .025f;
                }
                Require(changedType && math.distance(point, c + shift) < .025f, "Missing transition or far end");
                Require(from.Current(em) && to.Current(em) && first.Current(em) && last.Current(em) &&
                    TrackGeometry.Through(em, first.Id, first.Ends.m_End, last.Id),
                    "Copy changed an existing track or interrupted its route");
            }));
        }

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
                if (step == 59)
                {
                    test.Copy = tool.Pending;
                    if (tool.Design.ChangeNodes || test.Copy == null)
                        throw new Exception("Parallel did not start on Keep. " + tool.BuildStatus);
                    tool.Command("nodes-slide");
                }
                if (step == 63)
                {
                    var changed = tool.Pending;
                    if (!tool.Design.ChangeNodes || changed == null || changed.Courses.Length > test.Copy.Courses.Length ||
                        changed.CopySources.Length != changed.Courses.Length || changed.CopyFlipped != test.Copy.CopyFlipped)
                        throw new Exception("Parallel lost the copied sections or direction on Change.");
                    tool.Command("nodes-keep");
                }
                if (step == 70)
                {
                    var p = tool.Pending;
                    if (p == null || p.Originals != null || !tool.Design.CopyBeside || tool.Design.ChangeNodes ||
                        p.Courses.Length != test.Copy.Courses.Length)
                        throw new Exception("Invalid new alignment. " + tool.BuildStatus);
                    for (int i = 0; i < p.Courses.Length; ++i)
                        if (p.CopySources[i] != test.Copy.CopySources[i] ||
                            !JoinPoint.Same(p.Courses[i].m_Curve, test.Copy.Courses[i].m_Curve))
                            throw new Exception("Switching back to Keep changed the original copy.");
                    test.Copy = p;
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
