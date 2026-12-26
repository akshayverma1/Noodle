// Compiled into the disposable Smoke build only.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        // Keep the long arms of the large loop clear of these fixtures.
        private float3 Trial(float x, float z) => refinementCentre + new float3(x - 440, 0, z + 60);

        // Leave the full footprint of the loop clear. At the old station
        // its lower approach crossed the lane-drop fixture only 2 m above it.
        private float3 SlidePoint(float along, float across = 0) => Trial(265 + along, 325 + across);

        // Submit unfiltered native previews over the SAME existing road.
        // No construction. Do not use the Noodle height warning as the
        // answer to the question this comparison is meant to measure.
        private static readonly float[] Heights = { 1.25f, 2.5f, 3.75f, 5, 6.25f, 7.5f, 8, 8.25f, 8.75f, 10, 11.25f, 12.5f };
        private static readonly int[] DeckLanes = { 1, 3, 5 };
        private readonly float[] firstAllowed = { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };
        private readonly float[] firstDeck = { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };
        private static int HeightCount => Heights.Length * DeckLanes.Length;
        private int priorEdges, priorCash;

        private void MeasureClearance(int tick)
        {
            if (tick == 0)
            {
                tool.Command("connect");
                tool.Command("reset");
                if (tool.Anarchy.Enabled) tool.Command("anarchy");
                priorEdges = roads.CalculateEntityCount();
                priorCash = Cash;
                return;
            }
            if (tick < 8) return;
            int index = (tick - 8) / 10;
            int step = (tick - 8) % 10;
            if (index == HeightCount)
            {
                if (step != 0) return;
                tool.TestPlan = null;
                tool.Command("reset");
                if (Has("Anarchy") && !tool.Anarchy.Enabled) tool.Command("anarchy");
                if (Cash != priorCash || roads.CalculateEntityCount() != priorEdges)
                    throw new Exception("Clearance preview changed the city");
                for (int i = 0; i < DeckLanes.Length; ++i)
                {
                    Mod.Log.Info($"Native minimum on the 1.25 m grid {firstAllowed[i]:F2} m, first elevated " +
                        $"{firstDeck[i]:F2} m, {DeckLanes[i]} over 3 lanes. Cash and roads unchanged.");
                    if (firstAllowed[i] != 7.5f || firstDeck[i] > ConnectSession.DefaultClearance)
                        throw new Exception("Stock crossing no longer supports the selected default.");
                }
                return;
            }
            int size = index / Heights.Length;
            int lanes = DeckLanes[size];
            float lift = Heights[index % Heights.Length];
            if (step == 0)
            {
                if (tool.Anarchy.Enabled) throw new Exception("Clearance measurement needs native checks");
                var p = Trial(460, -658) + new float3(0, lift, 0);
                var d = new float3(0, 0, lanes == 1 ? 25 : 36);
                var course = RoadPlan.Course(NetUtils.StraightCurve(p - d, p + d), Entity.Null, Entity.Null, 0, 1);
                var pf = tool.Highways.Stock(lanes).Prefab;
                var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
                ElevationProfile.SetOffsets(ref terrain, ref course,
                    EntityManager.GetComponentData<NetGeometryData>(pf).m_ElevationLimit);
                tool.TestPlan = new RoadPlan(pf, new[] { course });
            }
            if (step != 8) return;
            var lower = AtEnd(Trial(355, -658), true);
            var lowType = EntityManager.GetComponentData<Composition>(lower).m_Edge;
            var lo = EntityManager.GetComponentData<NetCompositionData>(lowType).m_HeightRange;
            string upper = "no deck";
            int newRoads = 0;
            bool elevated = false;
            float relative = 0;
            using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Composition>(),
                ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>()))
            using (var ids = query.ToEntityArray(Allocator.Temp))
                foreach (var e in ids)
                {
                    if (EntityManager.GetComponentData<Temp>(e).m_Original != Entity.Null) continue;
                    var type = EntityManager.GetComponentData<Composition>(e).m_Edge;
                    var composition = EntityManager.GetComponentData<NetCompositionData>(type);
                    var high = composition.m_HeightRange;
                    elevated = (composition.m_Flags.m_General & CompositionFlags.General.Elevated) != 0;
                    var curve = EntityManager.GetComponentData<Curve>(e).m_Bezier;
                    ++newRoads;
                    relative = MathUtils.Position(curve, .5f).y -
                        MathUtils.Position(EntityManager.GetComponentData<Curve>(lower).m_Bezier, .5f).y;
                    upper = $"upper {high.min:F2} to {high.max:F2}, measured {relative:F2}";
                }
            Mod.Log.Info($"Crossing {lift:F2} m, Anarchy {tool.Anarchy.Enabled}, elevated {elevated}, game {tool.NativeAllowed}, " +
                $"preview {tool.CanBuild}, {lanes} over 3 lanes, lower {lo.min:F2} to {lo.max:F2}, {upper}, {tool.BuildStatus}");
            if (tool.NativeAllowed && tool.CanBuild && newRoads == 1 && math.abs(relative - lift) < .01f && lift % 1.25f == 0)
            {
                firstAllowed[size] = math.min(firstAllowed[size], lift);
                if (elevated) firstDeck[size] = math.min(firstDeck[size], lift);
            }
            if (!tool.CanBuild && (lift == 8.25f || lift == 10)) TracePreview();
        }

        private static readonly string[] Checks07 = { "share-exit", "widen-entry", "widen-exit", "share-single-entry", "widen-end", "ring", "slide",
            "ramp-at-node", "ramp-at-gain", "ramp-at-drop" };
        private readonly List<Exercise> refinements = new List<Exercise>();
        private static readonly int[] SiteZ = { -505, -418, -325, -233, 55, 0, 0, -140, -50, 140 };

        private void RunRefinements()
        {
            int tick = frame++ - 7000;
            if (tick < 18 + HeightCount * 10) { MeasureClearance(tick); return; }
            tick -= 18 + HeightCount * 10;
            int index = tick / 56;
            int step = tick % 56;
            if (index == Checks07.Length)
            {
                if (!refinements.Exists(x => x.Failed)) Mod.Log.Info("PASS ramp and Draw refinements");
                tool.Command("reset");
                frame = 8000;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 180;
                return;
            }
            bool ring = index == 5, slide = index == 6, entry = index == 1 || index == 3 || index == 8;
            if (step == 0)
            {
                refinements.Add(new Exercise { Name = Checks07[index], Before = roads.CalculateEntityCount() });
                quitAt = UnityEngine.Time.realtimeSinceStartup + 120;
                if (!tool.Active) { tool.Command("open"); tool.Command("connect"); }
                tool.Command(ring ? "draw" : slide ? "connect" : "split");
                tool.Command("reset");
                tool.Command("defaults");
            }
            var test = refinements[index];
            if (test.Failed) return;
            try
            {
                if (step == 4)
                {
                    if (slide)
                    {
                        tool.Command("loop");
                        tool.Command("road-" + tool.Highways.Stock(1).Index);
                        void Pick(float3 p, bool start)
                        {
                            if (!HighwayLanes.TryPick(EntityManager, AtEnd(p, start), p, out var road, out var reason))
                                throw new Exception(reason);
                            tool.Session.Pick(road);
                        }
                        Pick(SlidePoint(50), false);
                        Pick(SlidePoint(120, 40), true);
                        tool.Command("slide");
                    }
                    else if (ring)
                    {
                        tool.Command("set-drawRoad:" + tool.Highways.Stock(1).Index);
                        tool.Command("set-step:1.25");
                        for (int i = 0; i < 6; ++i)
                        {
                            double a = i * Math.PI / 3;
                            tool.PlaceDrawPoint(new DrawPoint(Trial(468 + 79 * (float)Math.Cos(a), 494 + 73 * (float)Math.Sin(a))));
                        }
                        tool.Command("closeRoad");
                        tool.Command("back");
                        if (tool.Draft.Count != 6 || tool.Draft.Closed) throw new Exception("Back did not reopen the ring");
                        tool.Command("g3");
                        tool.Command("closeRoad");
                    }
                    else
                    {
                        var e = AtEnd(Trial(index >= 7 ? 286 : index == 4 ? 265 : 350, SiteZ[index]), true);
                        if (index == 7) e = EntityManager.GetComponentData<Edge>(e).m_End;
                        if (index == 9) e = AtEnd(Trial(594, SiteZ[index]), false);
                        if (!HighwayPick.TryPick(EntityManager, e, Trial(index == 4 ? 405 : 440, SiteZ[index]),
                            WorkMode.Split, left, out test.Pick, out var error, entry)) throw new Exception(error);
                        if (index >= 7 && (test.Pick.Second == null || test.Pick.Entry != entry ||
                            (test.Pick.Transition != null) != (index > 7))) throw new Exception("Missed the existing node");
                        tool.PickNetwork(test.Pick);
                        tool.Command("right");
                        tool.Command(index >= 7 ? "ramp-auto" : index == 0 || index == 3 ? "ramp-keep" : "ramp-add");
                        if (index <= 1) tool.Command("set-grade:4");
                    }
                }
                if (slide && (step == 12 || step == 22))
                {
                    var s = tool.Session;
                    Mod.Log.Info($"Slide {step}, {s.ShiftA:F2}/{s.RoomA:F2}, {s.ShiftB:F2}/{s.RoomB:F2}, " +
                        $"holding {s.HoldingPicks}, centre moved {s.CentreMoved}, {tool.CanBuild}, {tool.BuildStatus}");
                    if (!tool.CanBuild) TracePreview();
                    if (step == 12 && s.Path?.Crossing != null)
                    {
                        var centre = Core.LoopSolver.ArcCentre(s.Path);
                        s.MoveCentre(centre.X + 4, centre.Y - 5);
                    }
                }
                if (ring && step == 12)
                {
                    if (!tool.Draft.Closed || tool.Draft.Count != 6 || !tool.Draft.AutoGrade)
                        throw new Exception("Ring lost its closing point or terrain mode");
                    tool.Command("cancel");
                }
                if (ring && step == 16)
                {
                    if (tool.Active) throw new Exception("Tool still active after close");
                    tool.Command("open");
                    tool.Command("draw");
                }
                if (step == 27)
                {
                    if (Has("Anarchy") && !tool.Anarchy.Enabled) throw new Exception("Anarchy was not restored");
                    if (ring && (!tool.Draft.Closed || tool.Draft.Count != 6 || !tool.Draft.Eased || tool.Draft.Step != 1.25))
                        throw new Exception("Reopening lost the draft or its settings");
                    test.Plan = tool.Pending;
                    if (!tool.CanBuild) TracePreview();
                    if (test.Plan == null) throw new Exception(tool.BuildStatus);
                    if (slide)
                    {
                        if (!tool.Session.Slide || tool.Session.Path?.Crossing == null ||
                            tool.Session.ShiftA >= 50 || tool.Session.ShiftB >= 187)
                            throw new Exception("The loop lost a selected road");
                    }
                    else if (!ring)
                    {
                        test.Second = tool.Design.SecondPart;
                        if (tool.Design.CommonCount != (index == 3 ? 1 : index == 0 || index >= 7 ? 3 : 4))
                            throw new Exception("Wrong common lane count");
                        if (index <= 1)
                        {
                            var p = test.Plan.Courses;
                            var first = p[entry ? p.Length - 1 : test.Second].m_Curve;
                            float y = test.Pick.Position.y;
                            if (math.cmax(math.abs(new float4(first.a.y, first.b.y, first.c.y, first.d.y) - y)) > .001f ||
                                math.abs(tool.Design.Rise - .03 * tool.Design.Run) > .001)
                                throw new Exception("The first ramp segment was not level or the parabolic rise changed");
                        }
                    }
                    Apply("Refinement " + test.Name);
                }
                if (step == 49)
                {
                    if (Cash != money || roads.CalculateEntityCount() != test.Before + test.Plan.NativeCount - (ring || slide ? 0 : 1))
                        throw new Exception("Wrong edge count or price");
                    VerifyRefinement(index);
                }
            }
            catch (Exception ex)
            {
                test.Failed = true;
                Mod.Log.Warn("Refinement failed " + test.Name + " " + ex);
                if (!tool.Active) { tool.Command("open"); tool.Command("connect"); }
            }
        }

        // Optional visual inspection of the actual reloaded network.
        // This only moves the practice camera. No extra launch or save.
        private RoadReview review;
        private void ReviewBuiltRoads()
        {
            if (review == null) review = new RoadReview
            {
                Drop = Trial(440, 140), Exit = Site(-70, 228), Bridge = PadAt(406, -90)
            };
            if (Has("ReviewRoads") && !review.Complete(World, s => Mod.Log.Info(s))) return;
            if (Has("ReviewGrades") && !ReviewGrades()) return;
            frame = 500;
            quitAt = UnityEngine.Time.realtimeSinceStartup + 1;
        }

        private void VerifyRefinements()
        {
            for (int i = 0; i < refinements.Count; ++i)
                if (!refinements[i].Failed) VerifyRefinement(i);
            if (!refinements.Exists(x => x.Failed)) Mod.Log.Info("PASS refinements after reload");
        }

        private void VerifyRefinement(int index)
        {
            var test = refinements[index];
            var p = test.Plan.Courses;
            void Route(Entity from, Entity to, string pair, List<Entity> corridor = null, string suffix = "")
            {
                if (!RouteProbe.Check(EntityManager, from, to, out var lanes, pair, corridor: corridor)) throw new Exception(pair + " " + lanes);
                if (!PathProbe.Check(World, from, to, out var paths, both: index == 5, corridor: corridor)) throw new Exception(paths);
                archive.RecordRoute(EntityManager, from, to, pair, scenario: test.Name + suffix, corridor: corridor);
                Mod.Log.Info("PASS " + test.Name + " " + lanes);
            }
            if (index == 6)
            {
                var first = AtEnd(SlidePoint(0), true);
                var last = AtEnd(SlidePoint(307, 40), false);
                VerifyCrossing(test.Plan, first, last, true, Has("Anarchy"));
                Route(first, last, "A1->B1");
                return;
            }
            if (index == 5)
            {
                var first = AtEnd(p[0].m_Curve.a, true);
                var last = AtEnd(p[p.Length - 1].m_Curve.d, false);
                if (EntityManager.GetComponentData<Edge>(last).m_End != EntityManager.GetComponentData<Edge>(first).m_Start)
                    throw new Exception("The ring has two separate ends");
                // The return path travels the entire one-way ring. Verify
                // both the closing seam and every edge on the long way round.
                Route(last, first, "A1->B1", suffix: "-seam");
                var corridor = new List<Entity> { first };
                for (int i = 1; i < p.Length; ++i)
                {
                    var next = AtEnd(p[i].m_Curve.a, true);
                    var node = EntityManager.GetComponentData<Edge>(next).m_Start;
                    if (EntityManager.GetComponentData<Edge>(corridor[corridor.Count - 1]).m_End != node)
                        throw new Exception("A drawn ring section lost its next neighbour");
                    corridor.Add(node);
                    corridor.Add(next);
                }
                Route(first, last, "A1->B1", corridor);
                return;
            }
            bool entry = index == 1 || index == 3 || index == 8;
            var main = index >= 7 ? AtEnd(test.Pick.FarPosition, !entry) : AtEnd(entry ? p[0].m_Curve.d : p[0].m_Curve.a, !entry);
            var through = AtEnd(entry ? p[index >= 7 ? 0 : 1].m_Curve.a : p[test.Second - 1].m_Curve.d, entry);
            var ramp = AtEnd(entry ? p[test.Second].m_Curve.a : p[p.Length - 1].m_Curve.d, entry);
            int count = index == 3 ? 1 : index == 0 || index >= 7 ? 3 : 4;
            for (int i = 1; i <= (index == 3 ? 1 : index >= 7 ? 2 : 3); ++i)
                Route(entry ? through : main, entry ? main : through, $"A{i}->B{i}", suffix: "-through");
            Route(entry ? ramp : main, entry ? main : ramp, entry ? "A1->B" + count : "A" + count + "->B1");
        }
    }
}
