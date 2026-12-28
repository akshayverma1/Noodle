// Built only into the disposable, paused smoke map.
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
using Curve = Game.Net.Curve;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private sealed class GradeCheck
        {
            internal readonly string Name;
            internal readonly int Index;
            internal bool Failed;
            internal bool Rail => Index >= 3;
            internal bool Tunnel => Index == 2 || Index == 4;
            internal bool Crossing => Index == 1 || Tunnel;
            internal Entity TrainType;
            internal RoadPlan Seed;
            internal NetCourse[] Expected;
            internal Entity[] Original;
            internal CompositionFlags[] Structures;
            internal float PreviewMargin;
            internal int Before;
            internal GradeCheck(string name, int index) { Name = name; Index = index; }
        }
        private readonly GradeCheck[] grades = {
            new GradeCheck("fixed ends", 0), new GradeCheck("bridge over train track", 1),
            new GradeCheck("road tunnel below train track", 2), new GradeCheck("free rail end", 3),
            new GradeCheck("rail tunnel below road", 4)
        };

        private Entity TestTrackType()
        {
            var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
            Entity result = Entity.Null;
            int best = -1;
            using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<TrackData>(),
                ComponentType.ReadOnly<PlaceableNetData>(), ComponentType.ReadOnly<NetGeometryData>(),
                ComponentType.Exclude<Deleted>()))
            using (var all = query.ToEntityArray(Allocator.Temp))
            foreach (var prefab in all)
            {
                if (EntityManager.GetComponentData<TrackData>(prefab).m_TrackType != TrackTypes.Train ||
                    EntityManager.HasComponent<RoadData>(prefab)) continue;
                var name = prefabs.GetPrefabName(prefab);
                var geometry = EntityManager.GetComponentData<NetGeometryData>(prefab);
                var range = EntityManager.GetComponentData<PlaceableNetData>(prefab).m_ElevationRange;
                Mod.Log.Info($"Train track option {name} width {geometry.m_DefaultWidth} height {range.min} to {range.max}");
                string lower = name.ToLowerInvariant();
                if (lower.Contains("stop") || lower.Contains("station") || lower.Contains("bridge") ||
                    lower.Contains("depot") || lower.Contains("yard") || range.min >= 0) continue;
                int score = (lower.Contains("double") || lower.Contains("two-way") ? 10 : 0) +
                    (lower.Contains("train track") ? 5 : 0) + (lower.Contains("one-way") || lower.Contains("single") ? 0 : 2);
                if (score > best) { best = score; result = prefab; }
            }
            if (result == Entity.Null) throw new Exception("No ordinary train track available");
            Mod.Log.Info("Selected test prefab " + prefabs.GetPrefabName(result));
            return result;
        }

        // All five lanes of the test site are clear of the existing ramp
        // exercises. Only a perpendicular cross road or track is present.
        private RoadPlan GradeFixture(GradeCheck test)
        {
            var centre = refinementCentre + new float3(-616 + 96 * test.Index, 0, 0);
            var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            var courses = new List<NetCourse>();
            var types = new List<Entity>();
            void Add(Entity prefab, float3 a, float3 b)
            {
                var course = RoadPlan.Course(NetUtils.StraightCurve(a, b), Entity.Null, Entity.Null, 0, 1);
                ElevationProfile.SetOffsets(ref terrain, ref course, EntityManager.GetComponentData<NetGeometryData>(prefab).m_ElevationLimit);
                courses.Add(course);
                types.Add(prefab);
            }
            var stock = tool.Highways.Stock(2).Prefab;
            if (test.Index > 0) test.TrainType = TestTrackType();
            var road = test.Rail ? test.TrainType : stock;
            float[] offsets = test.Index == 0 ? new float[] { 0, 1, 4, 3, 8, 7, 10, 10 } :
                test.Tunnel ? new float[] { 0, -4, -14, -20, -20, -14, -4, 0 } :
                test.Index == 1 ? new float[] { 0, 2, 7, 12.5f, 12.5f, 7, 2, 0 } : new float[8];
            // Fixed ends deliberately includes corners. Regrading must
            // retain every horizontal bend, even on an unsmoothed road.
            float[] side = test.Index == 0 ? new float[] { 0, 5, 9, 0, 4, 7, 4, 0 } : new float[8];
            // The stock game subdivides a 96 m elevated span at its
            // midpoint, putting a pier on the rail before Slope can run.
            // Start with a clear central span and keep both endpoints.
            float3 Point(int i) => centre + new float3(side[i], offsets[i],
                (i - 3.5f) * (test.Index == 1 && (i == 3 || i == 4) && !Has("Anarchy") ? 64 : 96));
            for (int i = 0; i < 7; ++i) Add(road, Point(i), Point(i + 1));
            if (test.Crossing) Add(test.Rail ? stock : test.TrainType, centre - new float3(34, 0, 0), centre + new float3(34, 0, 0));
            if (test.Index == 2)
            {
                float3 Buried(float z)
                {
                    float3 p = centre + new float3(44, 0, z);
                    p.y = TerrainUtils.SampleHeight(ref terrain, p) - 17.5f;
                    return p;
                }
                Add(stock, Buried(-302), Buried(-222));
            }
            return new RoadPlan(road, courses.ToArray(), types: types.ToArray());
        }

        private Entity GradeEdge(float3 at, bool start)
        {
            using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Edge>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var list = query.ToEntityArray(Allocator.Temp))
            foreach (var id in list)
            {
                var type = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                if (!EntityManager.HasComponent<Road>(id) && !EntityManager.HasComponent<TrackData>(type) &&
                    !EntityManager.HasComponent<PathwayData>(type)) continue;
                var c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                if (math.distance(start ? c.a : c.d, at) < .05f) return id;
            }
            throw new Exception("Missing road or track end at " + at);
        }

        private void PickGrade(GradeCheck test)
        {
            void Choose(float3 point, bool start)
            {
                var edge = GradeEdge(point, start);
                if (!HighwayPick.TryPick(EntityManager, edge, point, WorkMode.Slope, left, out var pick, out var reason))
                    throw new Exception("Cannot select " + edge + " " + reason);
                if (pick.First.Rail != test.Rail) throw new Exception("Wrong infrastructure type");
                tool.PickNetwork(pick);
            }
            var a = test.Seed.Courses[0].m_Curve.a;
            var b = test.Seed.Courses[6].m_Curve.d;
            bool reverse = test.Index == 0 || test.Index == 3;
            Choose(reverse ? b : a, !reverse);
            Choose(reverse ? a : b, reverse);
            test.Before = roads.CalculateEntityCount();
        }

        private void RunGrades()
        {
            const int duration = 171;
            int time = frame++ - 9500;
            int index = time / duration, step = time % duration;
            if (index >= grades.Length)
            {
                if (Array.TrueForAll(grades, t => !t.Failed)) Mod.Log.Info("PASS Slope, railway and tunnel suite");
                if (tool.Underground) tool.Command("underground");
                SetTestAnarchy(true);
                tool.TestPlan = null;
                tool.Command("reset");
                tool.Command("cancel");
                frame = roundTrip ? 342 : 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + (roundTrip ? 180 : 5);
                return;
            }
            var test = grades[index];
            if (test.Failed) return;
            try
            {
                if (step == 0)
                {
                    quitAt = UnityEngine.Time.realtimeSinceStartup + 180;
                    if (!tool.Active) { tool.Command("open"); tool.Command("connect"); }
                    SetTestAnarchy(true);
                    if (tool.Underground) tool.Command("underground");
                    tool.TestLimits = false;
                    tool.Command("connect");
                    tool.Command("reset");
                    Mod.Log.Info("Checking slope " + test.Name);
                }
                if (step == 3) tool.TestPlan = test.Seed = GradeFixture(test);
                if (step == 18) Apply("Prepare " + test.Name);
                if (step == 38)
                {
                    if (Cash != money || tool.TestPlan != null) throw new Exception("Test construction failed");
                    if (index == 1)
                    {
                        var through = test.Seed.Courses[7].m_Curve;
                        SupportProbe.Margin(EntityManager, GradeEdge(through.a, true), (through.a + through.d) * .5f,
                            false, message => Mod.Log.Info("Unedited " + message));
                    }
                    tool.Command("slope");
                    tool.Command("defaults");
                }
                if (step == 42) PickGrade(test);
                if (step == 51)
                {
                    if (tool.Design.Chain == null || tool.Design.Slope == null) throw new Exception("No profile " + tool.BuildStatus);
                    Mod.Log.Info($"Initial {test.Name} {tool.Design.Chain.Count} pieces, {tool.BuildStatus}");
                    tool.Command("back");
                    if (!tool.Design.AwaitingEnd || tool.Design.Slope != null) throw new Exception("Second selection survived Undo");
                    tool.Command("back");
                    if (tool.Design.Pick != null || !tool.Active) throw new Exception("Undo closed Slope");
                    PickGrade(test);
                }
                if (step == 57)
                {
                    if (test.Crossing)
                    {
                        tool.Command("slope-crest");
                        tool.Command("set-peak:288");
                        tool.Command("set-deck:96");
                        tool.Command(test.Tunnel ? "set-rise:-17.5" : "set-rise:8.5");
                        if (!test.Tunnel) SetTestAnarchy(false);
                    }
                    else if (test.Rail)
                    {
                        tool.Command("slope-end");
                        tool.Command("hold-b");
                        tool.Command("set-grade:2.5");
                        tool.TestLimits = true;
                    }
                    else
                    {
                        tool.Command("set-easeIn:35");
                        tool.Command("set-easeOut:-5");
                        tool.Command("flipSlope");
                        if (tool.Design.EaseIn != 0 || tool.Design.EaseOut != 35)
                            throw new Exception("Switch moved fixed-end easing to the wrong side");
                        tool.Command("flipSlope");
                        tool.Command("set-easeIn:0");
                        tool.Command("set-easeOut:0");
                    }
                }
                if (step == 67)
                {
                    if (index == 1)
                    {
                        if (tool.Anarchy.Enabled || tool.Pending == null || tool.NeedsReview || tool.CanBuild != tool.NativeAllowed)
                            throw new Exception("The 8.5 m crossing disagreed with Cities II. " + tool.BuildStatus);
                        Mod.Log.Info($"PASS 8.5 m rail crossing with Anarchy off, game {tool.NativeAllowed}, {tool.BuildStatus}");
                        SetTestAnarchy(true);
                    }
                    if (index == 3)
                    {
                        if (tool.CanBuild || !tool.ExceedsGrade || !tool.BuildStatus.StartsWith("Rail reaches"))
                            throw new Exception("Rail grade cap did not block the climb " + tool.BuildStatus);
                        Mod.Log.Info("PASS capped rail " + tool.BuildStatus);
                        tool.Command("hold-a");
                    }
                    if (index == 0)
                    {
                        var fixedEnds = tool.Design.Slope;
                        if (!tool.CanReset || Math.Abs(fixedEnds.GradeAt(0) - fixedEnds.Grade) > .001 ||
                            Math.Abs(fixedEnds.GradeAt(fixedEnds.Length) - fixedEnds.Grade) > .001)
                            throw new Exception("Constant slope ignored");
                        tool.Command("resetValues");
                        if (tool.CanReset || tool.Design.SlopeMode != SlopeShape.Between)
                            throw new Exception("Reset changed the fixed-end mode or left changes pending");
                    }
                }
                if (step == 74 && index == 3)
                {
                    if (tool.Design.Grade != 2.5 || tool.Design.FromEnd) throw new Exception("Grade flipped at hold A");
                    tool.Command("hold-b");
                    tool.Command("nodes-slide");
                    tool.Command("set-grade:1.5");
                }
                if (step == 82 && index == 3)
                {
                    if (!tool.CanBuild || tool.Design.Grade != 1.5 || !tool.Design.FromEnd)
                        throw new Exception("Rail limit rejected its boundary " + tool.BuildStatus);
                    Mod.Log.Info("PASS held end grade sign and 1.5% rail boundary");
                    tool.TestLimits = false;
                    tool.Command("set-grade:2.5");
                    tool.Command("limit-on");
                    tool.Command("set-limit:8.75");
                }
                if (step == 78 && index == 1)
                {
                    if (tool.Pending == null || tool.NeedsReview || tool.CanBuild != tool.NativeAllowed)
                        throw new Exception("Noodle overrode native rail clearance. " + tool.BuildStatus + " " + tool.RoutingNote);
                    Mod.Log.Info($"PASS 8.5 m rail crossing, Anarchy {tool.Anarchy.Enabled}, game {tool.NativeAllowed}, {tool.BuildStatus}");
                    tool.TestLimits = true;
                    tool.Command("nodes-slide");
                    tool.Command("set-peak:278.375");
                    tool.Command("set-deck:115.25");
                    tool.Command("set-rise:8.75");
                }
                if (step == 92)
                {
                    var slope = tool.Design.Slope;
                    var plan = tool.Pending;
                    if (plan?.Originals == null || slope == null) throw new Exception("No slope plan " + tool.BuildStatus);
                    if (tool.Design.EaseIn != SlopeProfile.DefaultEase || tool.Design.EaseOut != SlopeProfile.DefaultEase)
                        throw new Exception("Expected default easing at both ends");
                    if (index == 0)
                    {
                        double halfEase = slope.Length * SlopeProfile.DefaultEase / 200;
                        if (Math.Abs(slope.GradeAt(halfEase) - slope.Grade * .5) > .001 ||
                            Math.Abs(slope.GradeAt(slope.Length - halfEase) - slope.Grade * .5) > .001)
                            throw new Exception("Reset did not restore the fixed-end easing curves");
                    }
                    if (test.Crossing)
                    {
                        float clearance = GapBetween(plan, test.Seed.Courses[7].m_Curve);
                        if (Math.Abs(clearance - (test.Tunnel ? 17.5 : 8.75)) > .01 || !math.isfinite(clearance) ||
                            slope.Shape != SlopeShape.Crest || slope.Peak == slope.PlateauEnd)
                            throw new Exception("Wrong clearance " + clearance + " or level run");
                    }
                    if (index == 1 && (Math.Abs(slope.LevelStart - 278.375) > .001 ||
                        Math.Abs(slope.LevelEnd - slope.LevelStart - 115.25) > .001 || !tool.CanBuild))
                        throw new Exception("Slide lost exact deck stations " + tool.BuildStatus);
                    if (index == 3 && (!slope.Limited || Math.Abs(slope.Rise - 8.75) > .001 ||
                        Math.Abs(slope.GradeAt(1)) > .001)) throw new Exception("Expected an 8.75 m plateau");
                    if (index == 3 && (!slope.FromEnd || Math.Abs(slope.Grade - 2.5) > .0001)) throw new Exception("Wrong rail slope");
                    test.Original = plan.Originals;
                    test.Expected = plan.Courses;
                    test.Structures = new CompositionFlags[test.Expected.Length];
                    for (int i = 0; i < test.Expected.Length; ++i)
                    {
                        var composition = EntityManager.GetComponentData<Composition>(test.Original[i]).m_Edge;
                        test.Structures[i] = EntityManager.GetComponentData<NetCompositionData>(composition).m_Flags;
                        var before = EntityManager.GetComponentData<Curve>(test.Original[i]).m_Bezier;
                        if (!tool.Design.SlideNodes && !before.xz.Equals(test.Expected[i].m_Curve.xz))
                            throw new Exception("Bend changed at " + i);
                        if (tool.Design.SlideNodes && math.abs(before.a.x - test.Expected[i].m_Curve.a.x) > .003f)
                            throw new Exception("Road left the original alignment at " + i);
                        var ends = EntityManager.GetComponentData<Edge>(test.Original[i]);
                        if (math.abs(EntityManager.GetComponentData<Node>(ends.m_Start).m_Position.y - before.a.y) > .025f ||
                            math.abs(EntityManager.GetComponentData<Node>(ends.m_End).m_Position.y - before.d.y) > .025f)
                            throw new Exception("Preview moved a permanent node");
                    }
                    if (index == 1)
                    {
                        var through = test.Seed.Courses[7].m_Curve;
                        test.PreviewMargin = SupportProbe.Margin(EntityManager, GradeEdge(through.a, true),
                            (through.a + through.d) * .5f, true, message => Mod.Log.Info(message));
                    }
                    Apply("Slope " + test.Name);
                }
                if (step == 111)
                {
                    if (Cash != money || roads.CalculateEntityCount() != test.Before)
                        throw new Exception("Wrong price or road count");
                    VerifyGrade(test, false);
                }
                if (test.Tunnel && step == 114)
                {
                    tool.Command("underground");
                    if (!tool.Underground) throw new Exception("No underground view");
                    var point = test.Expected[test.Expected.Length / 2].m_Curve.a;
                    if (!HighwayPick.TryPick(EntityManager, GradeEdge(point, true), point, WorkMode.Slope, left,
                        out var pick, out string why) || pick.First.Rail != test.Rail)
                        throw new Exception("Cannot select tunnel " + why);
                    tool.PickNetwork(pick);
                    if (tool.Design.Pick == null) throw new Exception("Tunnel pick lost");
                    tool.Command("back");
                    tool.Command("underground");
                    Mod.Log.Info("PASS underground selection " + test.Name);
                }
                if (step == 119 && index == 2)
                {
                    tool.TestLimits = true;
                    tool.Command("draw");
                    tool.Command("set-drawRoad:" + tool.Highways.Stock(2).Index);
                    tool.Command("set-step:1.25");
                    tool.Command("set-height:3.75");
                    tool.Command("height-");
                    tool.SetUnderground(true);
                    if (tool.Underground || tool.Draft.Height != 2.5) throw new Exception("Positive height triggered tunnel view");
                    tool.Command("set-height:-11.25");
                    if (tool.Underground) throw new Exception("Shallow cut triggered tunnel view");
                    var end = test.Seed.Courses[8].m_Curve.d;
                    var road = GradeEdge(end, false);
                    var at = end + new float3(1, 17.5f, 1);
                    var part = EntityManager.GetComponentData<Composition>(road).m_Edge;
                    if ((EntityManager.GetComponentData<NetCompositionData>(part).m_Flags.m_General & CompositionFlags.General.Tunnel) == 0)
                        throw new Exception("Expected a buried road end");
                    if (tool.TryDrawEnd(Entity.Null, at, out _)) throw new Exception("Surface grabbed the buried road");
                    tool.Command("height-");
                    if (!tool.Underground || tool.Draft.Height != -12.5 ||
                        !tool.TryDrawEnd(Entity.Null, at, out var snap) || snap.Road.Id != road || !snap.AtEnd)
                        throw new Exception("Cannot snap to tunnel end through terrain");
                    tool.Command("set-height:-17.5");
                    tool.PlaceDrawPoint(snap);
                    tool.PlaceDrawPoint(new DrawPoint(at + new float3(-1, 0, 70)));
                    tool.Command("set-grade:7");
                }
                if (step == 132 && index == 2)
                {
                    if (!tool.ExceedsGrade || tool.CanBuild || tool.Draft.Count != 2)
                        throw new Exception("Draw road limit was skipped " + tool.BuildStatus);
                    Mod.Log.Info("PASS Draw bracket depth, tunnel snap and grade cap " + tool.BuildStatus);
                    tool.Command("set-grade:0");
                }
                if (step == 143 && index == 2)
                {
                    if (!tool.CanBuild || tool.NeedsReview) throw new Exception("Unchecked drawing: " + tool.BuildStatus);
                    tool.Command("buildDraw");
                }
                if (step == 155 && index == 2)
                {
                    var end = test.Seed.Courses[8].m_Curve.d;
                    var road = GradeEdge(end, false);
                    if (tool.Draft.Count != 0 || HighwaySection.Degree(EntityManager, EntityManager.GetComponentData<Edge>(road).m_End) != 2)
                        throw new Exception("Single-action Draw failed " + tool.BuildStatus + " " + tool.RoutingNote);
                    Mod.Log.Info("PASS single-action Draw to tunnel end");
                    tool.Command("slope");
                }
                if (step == 165) tool.TestLimits = false;
            }
            catch (Exception ex)
            {
                test.Failed = true;
                tool.TestLimits = false;
                Mod.Log.Warn($"Slope failed {test.Name} step {step} {ex}");
                tool.TestPlan = null;
                tool.Command("reset");
            }
        }

        private void VerifyGrade(GradeCheck test, bool reloaded)
        {
            Entity previous = Entity.Null;
            bool structure = false;
            for (int i = 0; i < test.Expected.Length; ++i)
            {
                var expected = test.Expected[i].m_Curve;
                var id = GradeEdge(expected.a, true);
                var c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                if (!JoinPoint.Same(c, expected) || (!reloaded && id != test.Original[i]))
                    throw new Exception($"The built section changed {i}, {id} {test.Original[i]}");
                var composition = EntityManager.GetComponentData<Composition>(id).m_Edge;
                if (!StructureProfile.Matches(test.Structures[i],
                    EntityManager.GetComponentData<NetCompositionData>(composition).m_Flags, false))
                    throw new Exception("Slope changed an existing structure at " + i);
                var ends = EntityManager.GetComponentData<Edge>(id);
                if (EntityManager.HasComponent<Fixed>(ends.m_Start) || EntityManager.HasComponent<Fixed>(ends.m_End))
                    throw new Exception("Preview pin survived construction");
                if (test.Rail != (HighwaySection.Read(EntityManager, id, true)?.Rail ?? false))
                    throw new Exception("Track geometry was lost");
                if (previous != Entity.Null)
                {
                    var last = EntityManager.GetComponentData<Edge>(previous);
                    var node = test.Index == 0 || test.Index == 3 ? ends.m_End : ends.m_Start;
                    if (node != last.m_End && node != last.m_Start || HighwaySection.Degree(EntityManager, node) != 2)
                        throw new Exception("Non-contiguous sections");
                    if (test.Rail && !TrackGeometry.Through(EntityManager, previous, node, id))
                        throw new Exception("Lost train path at " + i);
                }
                if (test.Crossing && Math.Abs(c.a.z - refinementCentre.z) < 70 && Math.Abs(c.d.z - refinementCentre.z) < 70 &&
                    c.a.z <= refinementCentre.z && c.d.z >= refinementCentre.z)
                {
                    var part = EntityManager.GetComponentData<Composition>(id).m_Edge;
                    var flags = EntityManager.GetComponentData<NetCompositionData>(part).m_Flags;
                    var needed = test.Tunnel ? CompositionFlags.General.Tunnel : CompositionFlags.General.Elevated;
                    if ((flags.m_General & needed) == 0 || !test.Tunnel && ((flags.m_Left | flags.m_Right) & CompositionFlags.Side.Raised) != 0)
                        throw new Exception("Unexpected deck " + flags.m_General + " " + flags.m_Left + " " + flags.m_Right);
                    var through = test.Seed.Courses[7].m_Curve;
                    var lower = GradeEdge(through.a, true);
                    if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(lower).m_Bezier, through))
                        throw new Exception("Cross road moved");
                    if (!test.Tunnel && !structure)
                    {
                        SupportProbe.Check(EntityManager, lower, (through.a + through.d) * .5f, false, message => Mod.Log.Info(message));
                        if (test.PreviewMargin < 0 || !math.isfinite(test.PreviewMargin))
                            throw new Exception("Obstructed preview over railway " + test.PreviewMargin);
                    }
                    structure = true;
                }
                previous = id;
            }
            if (test.Crossing && !structure) throw new Exception("No crossing span found");
            if (!test.Rail)
            {
                var a = test.Expected[0].m_Curve.a;
                var b = test.Expected[test.Expected.Length - 1].m_Curve.d;
                var first = GradeEdge(a, true);
                var last = GradeEdge(b, false);
                if (test.Index == 0) (first, last) = (last, first);
                Through(first, last);
            }
            Mod.Log.Info($"PASS Slope {test.Name} {test.Expected.Length} verified sections" + (reloaded ? " after reload" : ""));
        }

        private int gradeView;
        private float nextGradeView;
        private bool ReviewGrades()
        {
            if (UnityEngine.Time.realtimeSinceStartup < nextGradeView) return false;
            if (gradeView == 0)
            {
                if (!tool.Active) { tool.Command("open"); tool.Command("connect"); }
                tool.Command("slope");
                tool.Command("reset");
                ++gradeView;
                nextGradeView = UnityEngine.Time.realtimeSinceStartup + 1;
                return false;
            }
            if (gradeView > grades.Length) return true;
            var test = grades[gradeView - 1];
            if (tool.Underground != test.Tunnel) tool.Command("underground");
            var camera = World.GetExistingSystemManaged<Game.Rendering.CameraUpdateSystem>().gamePlayController;
            float zoom = test.Crossing ? 230 : 450;
            float angle = test.Tunnel ? 66 : test.Crossing ? 23 : 16;
            float bearing = test.Crossing ? -48 : -90;
            var point = refinementCentre + new float3(-616 + 96 * test.Index, test.Tunnel ? -7 : 5, 0);
            camera.angle = new float2(bearing, angle);
            float yaw = math.radians(bearing);
            camera.pivot = point - new float3(math.sin(yaw), 0, math.cos(yaw)) * (.12f * zoom);
            camera.zoom = zoom;
            Mod.Log.Info($"Review {gradeView} {test.Name} at {point}");
            ++gradeView;
            nextGradeView = UnityEngine.Time.realtimeSinceStartup + 16;
            return false;
        }

        private void VerifyGrades()
        {
            foreach (var test in grades) if (!test.Failed) VerifyGrade(test, true);
            if (Array.TrueForAll(grades, t => !t.Failed)) Mod.Log.Info("PASS Slope, railway and tunnel reload");
        }
    }
}
