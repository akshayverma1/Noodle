// Smoke only. Keep hands-on UI checks, independent editor builds and reload
// verification in one disposable city, without restarting for each example.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Curve = Game.Net.Curve;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private float3 editorCentre, refinementCentre;
        private float inspectUntil;
        private bool inspected;
        private readonly List<Exercise> editorRuns = new List<Exercise>();
        private static readonly string[] EditorNames =
        {
            "5 to 4 right", "5 to 3 left", "Interior 5 to 4", "Balance ramp", "Automatic large loop",
            "City road", "Custom connector", "Zero median", "Add outside left", "Two-lane balance",
            "Lane end to free road", "Free road to lane start", "Two ending lanes", "Lane end to added lane",
            "Draw four points", "Draw snapped", "Draw reverse", "Draw both ways", "Draw custom", "Connected lane end"
        };

        private void InspectPanel()
        {
            inspected = interactive = true;
            tool.PreparingTestMap = false;
            tool.Practice = VisitExample;
            tool.ContinueBatch = ResumeBatch;
            frame = 500;
            FocusPractice();
            int duration = 900;
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg.StartsWith("--noodleSeconds=") && int.TryParse(arg.Substring(arg.IndexOf('=') + 1),
                    out int seconds) && seconds > 0 && seconds <= 1800) duration = seconds;
            quitAt = float.PositiveInfinity;
            inspectUntil = UnityEngine.Time.realtimeSinceStartup + duration;
            Mod.Log.Info("Ready for batch inspection. Resume in Help.");
        }

        private void ResumeBatch()
        {
            tool.ContinueBatch = null;
            tool.Practice = null;
            tool.PreparingTestMap = true;
            interactive = false;
            tool.Command("open");
            tool.Command("connect");
            tool.Command("connect");
            tool.Command("reset");
            tool.Command("road-0");
            ReadApproaches(out int total);
            if (total != count || Cash != money || a == null || b == null)
            {
                Mod.Log.Warn("Smoke failed: practice roads changed during inspection");
                quitAt = UnityEngine.Time.realtimeSinceStartup + 5;
                return;
            }
            frame = 248;
            quitAt = UnityEngine.Time.realtimeSinceStartup + 150;
            Mod.Log.Info("Resuming combined automated tests");
        }

        private HighwayCatalog.Entry CustomRoad()
        {
            HighwayCatalog.Entry choice = null;
            foreach (var e in tool.Highways.Entries)
                if (e.Custom && !e.Reverse && e.Lanes == 1 && e.Back == 0)
                {
                    if (e.Highway) return e;
                    choice = e;
                }
            return choice;
        }

        private HighwayCatalog.Entry CityRoad(int lanes)
        {
            HighwayCatalog.Entry choice = null;
            foreach (var e in tool.Highways.Entries)
                if (e.RegularStreet && !e.Reverse && e.Lanes == lanes && e.Back == 0 &&
                    (choice == null || math.abs(16 - e.Width) < math.abs(16 - choice.Width))) choice = e;
            return choice;
        }

        private float3 Site(float x, float z) => editorCentre + new float3(x, 0, z);

        private RoadPlan EditorRoads()
        {
            refinementCentre = PracticeGround.Check(World, refinementCentre, true);
            editorCentre = PracticeGround.Check(World, editorCentre, true);
            var courses = new List<Game.Tools.NetCourse>();
            var types = new List<Entity>();
            var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            void Line(Entity type, float3 a, float3 b)
            {
                var road = RoadPlan.Course(NetUtils.StraightCurve(a, b), Entity.Null, Entity.Null, 0, 1);
                ElevationProfile.SetOffsets(ref terrain, ref road,
                    EntityManager.GetComponentData<NetGeometryData>(type).m_ElevationLimit);
                types.Add(type);
                courses.Add(road);
            }
            Entity Stock(int lanes) => tool.Highways.Stock(lanes).Prefab;
            // Reserve one unchanged road for the clearance matrix and
            // separate mainlines for the new ramp options.
            Line(Stock(3), Trial(355, -658), Trial(565, -658));
            Line(Stock(3), Trial(350, -505), Trial(530, -505));
            Line(Stock(3), Trial(350, -418), Trial(530, -418));
            Line(Stock(3), Trial(350, -325), Trial(530, -325));
            Line(Stock(1), Trial(350, -233), Trial(530, -233));
            // A straight boundary, a lane gain and a lane drop. Reuse
            // the existing node from either neighbouring segment.
            Line(Stock(3), Trial(286, -140), Trial(440, -140));
            Line(Stock(3), Trial(440, -140), Trial(594, -140));
            Line(Stock(2), Trial(286, -50), Trial(440, -50));
            Line(Stock(3), Trial(440, -50), Trial(594, -50));
            Line(Stock(3), Trial(286, 140), Trial(440, 140));
            Line(Stock(2), Trial(440, 140), Trial(594, 140));
            Line(Stock(3), Trial(265, 55), Trial(405, 55));
            Line(Stock(1), SlidePoint(0), SlidePoint(50));
            Line(Stock(1), SlidePoint(120, 40), SlidePoint(307, 40));
            Line(Stock(5), Site(-200, 228), Site(-70, 228));
            Line(Stock(5), Site(-200, 130), Site(-70, 130));
            Line(Stock(5), Site(-110, 65), Site(90, 65));
            Line(Stock(3), Site(-200, -70), Site(-15, -70));
            Line(Stock(3), Site(15, -10), Site(200, -10));
            Line(Stock(1), Site(-200, -106), Site(-108, -106));
            Line(Stock(3), Site(10, -153), Site(198, -153));
            Line(Stock(4), Site(-200, -650), Site(-15, -650));
            Line(Stock(3), Site(15, -576), Site(200, -576));
            Line(Stock(1), Site(505, -100), Site(360, -100));
            Line(Stock(1), Site(672, 212), Site(672, 70));
            var city = (CityRoad(2) ?? CityRoad(1))?.Prefab ?? Stock(2);
            Line(city, Site(-230, -183), Site(-120, -183));
            Line(city, Site(100, -183), Site(230, -183));
            Line(Stock(1), Site(-90, -267), Site(0, -267));
            Line(Stock(1), Site(108, -267), Site(201, -267));
            // Single existing taper at either end, two lanes ending
            // together, and a taper that feeds a new receiving lane.
            Line(Stock(3), Site(-200, -405), Site(-100, -405));
            Line(Stock(2), Site(-100, -405), Site(-10, -405));
            Line(Stock(1), Site(100, -342), Site(201, -342));
            Line(Stock(1), Site(-610, -116), Site(-515, -116));
            Line(Stock(2), Site(-405, -52), Site(-315, -52));
            Line(Stock(3), Site(-315, -52), Site(-215, -52));
            Line(Stock(4), Site(-610, 108), Site(-515, 108));
            Line(Stock(2), Site(-515, 108), Site(-425, 108));
            Line(Stock(2), Site(-405, 185), Site(-315, 185));
            Line(Stock(4), Site(-315, 185), Site(-215, 185));
            Line(Stock(4), Site(-610, -330), Site(-515, -330));
            Line(Stock(3), Site(-515, -330), Site(-425, -330));
            Line(Stock(2), Site(-405, -255), Site(-215, -255));
            Line(Stock(2), DrawSite(-278, 416), DrawSite(-195, 416));
            Line(Stock(2), DrawSite(100, 470), DrawSite(189, 470));
            Line(Stock(3), Site(-600, -205), Site(-508, -205));
            Line(Stock(2), Site(-508, -205), Site(-400, -205));
            Line(Stock(2), Site(-400, -205), Site(-300, -205));
            Line(Stock(1), Site(-309, -143), Site(-219, -143));
            var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
            foreach (var e in tool.Highways.Entries)
                if (prefabs.GetPrefabName(e.Prefab) == "Highway Twoway - 4 lanes")
                {
                    Line(e.Prefab, Site(-180, -510), Site(-70, -510));
                    break;
                }
            return new RoadPlan(pad.Prefab, courses.ToArray(), types: types.ToArray());
        }

        private void ChooseEditorRoads(int index, Exercise test)
        {
            void Select(float3 end, bool start, float3 hit, int lane)
            {
                var id = AtEnd(end, start);
                if (!HighwayLanes.TryPick(EntityManager, id, hit, out var road, out var msg))
                    throw new Exception("Road pick failed " + msg);
                bool first = tool.Session.A == null;
                tool.Session.Pick(road);
                tool.Command((first ? "set-a:" : "set-b:") + lane);
            }
            if (index == 19)
            {
                tool.Session.Pick(PickTransition(Site(-508, -205), true, false));
                Select(Site(-309, -143), true, Site(-309, -143), 1);
                return;
            }
            if (index >= 14) { DrawExample(index); return; }
            if (index < 3 || index == 7)
            {
                var point = index == 0 ? Site(-70, 228) : index == 1 ? Site(-70, 130) :
                    index == 2 ? Site(-70, 65) : Site(-70, -510);
                var edge = AtEnd(index == 2 ? Site(90, 65) : point, false);
                if (!HighwayPick.TryPick(EntityManager, edge, point, tool.Design.Mode, left, out test.Pick, out var msg))
                    throw new Exception("Pick failed " + msg);
                tool.PickNetwork(test.Pick);
                tool.Command("set-taper:72");
                tool.Command("set-run:76");
                tool.Command("set-gap:" + (index < 2 ? "6.25" : "0"));
                tool.Command("set-grade:0");
                if (index != 7)
                {
                    tool.Command(index == 0 ? "right" : "left");
                    tool.Command(index == 1 ? "set-lanes:2" : "set-lanes:1");
                }
                return;
            }
            if (index == 3)
            {
                tool.Command("road-" + tool.Highways.Standard[0]);
                Select(Site(-200, -70), true, Site(-100, -64), 1);
                Select(Site(200, -10), false, Site(100, -16), 3);
                tool.Command("set-changeA:1");
                tool.Command("set-changeB:-1");
                return;
            }
            if (index == 10)
            {
                tool.Session.Pick(PickTransition(Site(-100, -405), true, false));
                Select(Site(100, -342), true, Site(100, -342), 1);
                return;
            }
            if (index == 11)
            {
                Select(Site(-515, -116), false, Site(-515, -116), 1);
                tool.Session.Pick(PickTransition(Site(-315, -52), false, true));
                return;
            }
            if (index == 12)
            {
                tool.Session.Pick(PickTransition(Site(-515, 108), true, false, 4));
                tool.Session.Pick(PickTransition(Site(-315, 185), false, true, 4));
                return;
            }
            if (index == 13)
            {
                tool.Session.Pick(PickTransition(Site(-515, -330), true, false, 4, 3));
                Select(Site(-215, -255), false, Site(-315, -259), 2);
                tool.Command("balance");
                if (tool.Session.ChangeA != 0 || tool.Session.ChangeB != 1)
                    throw new Exception("Balance must only widen the destination");
                return;
            }
            if (index == 9)
            {
                tool.Command("road-" + tool.Highways.Standard[0]);
                Select(Site(-200, -650), true, Site(-100, -644), 1);
                Select(Site(200, -576), false, Site(100, -582), 3);
                tool.Command("balance");
                if (tool.Session.ChangeA != 1 || tool.Session.ChangeB != 1)
                    throw new Exception("Default balance");
                tool.Command("road-" + tool.Highways.Standard[1]);
                if (tool.Session.ChangeA != 2 || tool.Session.ChangeB != 2)
                    throw new Exception("Lane changes did not follow the connector");
                tool.Command("set-changeA:-2"); // Exercise an explicit two-lane drop on the four-lane road.
                return;
            }
            if (index == 8)
            {
                // Build a single added lane without changing the approach.
                tool.Command("road-" + tool.Highways.Standard[0]);
                Select(Site(-108, -106), false, Site(-108, -106), 1);
                Select(Site(198, -153), false, Site(100, -149), 1);
                tool.Command("set-changeB:1");
                return;
            }
            if (index == 4)
            {
                tool.Command("curve");
                Select(Site(360, -100), false, Site(360, -100), 1);
                Select(Site(672, 212), true, Site(672, 212), 1);
                if (tool.Session.B == null || tool.Session.Loop) throw new Exception("Clothoid lost second pick");
                tool.Command("loop");
                tool.Command("over");
                return;
            }
            if (index == 5)
            {
                var city = CityRoad(2) ?? CityRoad(1) ?? throw new Exception("Missing one-way city road");
                tool.Command("road-" + city.Index);
                Select(Site(-120, -183), false, Site(-120, -183), 1);
                Select(Site(100, -183), true, Site(100, -183), 1);
                Mod.Log.Info("Using city road " + city.Name);
                return;
            }
            var custom = CustomRoad() ?? CityRoad(1);
            if (custom == null) throw new Exception("Missing one-lane connector");
            tool.Command("road-" + custom.Index);
            Select(Site(0, -267), false, Site(0, -267), 1);
            Select(Site(108, -267), true, Site(108, -267), 1);
            Mod.Log.Info($"Using connector {custom.Name}, custom {custom.Custom}");
        }

        private void RunEditorSuite()
        {
            if (frame < 4100)
            {
                switch (frame++)
                {
                    case 4000:
                        quitAt = UnityEngine.Time.realtimeSinceStartup + 150;
                        tool.Command("connect");
                        tool.Command("reset");
                        editorCentre = PracticeGround.Level(World, roads, origin);
                        return;
                    case 4020:
                        refinementCentre = PracticeGround.Level(World, roads, origin, editorCentre);
                        return;
                    case 4040: tool.TestPlan = EditorRoads(); return;
                    case 4070:
                        if (!tool.CanBuild) TracePreview();
                        Apply("Editor examples");
                        return;
                }
                return;
            }
            int index = (frame - 4100) / 80;
            int step = (frame++ - 4100) % 80;
            if (index == EditorNames.Length)
            {
                if (!editorRuns.Exists(x => x.Failed)) Mod.Log.Info("PASS editor suite");
                frame = 6000;
                return;
            }
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 150;
                editorRuns.Add(new Exercise { Name = EditorNames[index], Before = roads.CalculateEntityCount() });
                tool.Command("connect");
                tool.Command("reset");
                tool.Command("road-0");
                tool.Command(index < 3 ? "split" : index == 7 ? "divide" : "connect");
            }
            var test = editorRuns[index];
            if (test.Failed) return;
            try
            {
                if (step == 5)
                {
                    ChooseEditorRoads(index, test);
                    if (index >= 3 && index <= 6)
                    {
                        tool.Command("set-grade:2.13");
                        tool.Command("grade+");
                        if (tool.Session.Grade != 2.5) throw new Exception("Grade snap " + tool.Session.Grade);
                        tool.Command("grade-");
                        if (tool.Session.Grade != 2) throw new Exception("Grade decrement " + tool.Session.Grade);
                        tool.Command("set-rise:0");
                        if (!tool.Session.ByHeight) throw new Exception("Height editing");
                    }
                }
                if (index == 3 && step == 15 && !tool.CanBuild) TracePreview();
                if (index >= 14 && index <= 18) CheckDraft(index, step);
                if (index == 3 && step == 16)
                {
                    Mod.Log.Info($"Add at A and remove at B: {tool.BuildStatus} {tool.RoutingNote}");
                    if (tool.Session.ChangeA != 1 || tool.Session.ChangeB != -1) throw new Exception("Independent edits");
                    tool.Command("keep");
                }
                if (index == 3 && step == 26)
                {
                    if (!tool.CanBuild || tool.Session.ChangeA != 0 || tool.Session.ChangeB != 0)
                        throw new Exception("Keep failed " + tool.BuildStatus);
                    tool.Command("balance");
                    if (tool.Session.ChangeA != 1 || tool.Session.ChangeB != 1)
                        throw new Exception("Balance should preserve the through lanes");
                    tool.Command("set-changeA:-1");
                }
                if ((step == 15 || step == 26 || step == 36) && (index == 2 || index == 7))
                {
                    if (tool.Design.Gap != 0) throw new Exception("Zero gap changed");
                    Mod.Log.Info($"Zero gap {test.Name} at {tool.Design.Taper} m taper, buildable {tool.CanBuild}: {tool.BuildStatus}");
                    if (!tool.CanBuild)
                    {
                        if (step == 15) { TracePreview(); tool.Command("set-taper:32"); }
                        else if (step == 26) tool.Command("set-taper:20");
                        else
                        {
                            tool.Command("set-taper:72");
                            tool.Command("set-gap:6");
                        }
                    }
                }
                if (step == 45)
                {
                    if (index == 3 && (tool.Session.ChangeA != -1 || tool.Session.ChangeB != 1))
                        throw new Exception("Balance failed");
                    if (index == 4)
                    {
                        Mod.Log.Info($"Large loop auto {tool.Session.AutoRadius}, min {tool.Session.MinimumRadius}, " +
                            $"radius {tool.Session.Radius}, {tool.BuildStatus} {tool.Session.Error}");
                        if (!tool.CanBuild) TracePreview();
                        if (!tool.Session.AutoRadius || tool.Session.Radius >= 385 || tool.Pending?.Reference?.Crossing == null)
                            throw new Exception("Automatic loop fit failed");
                    }
                    test.Plan = tool.Pending;
                    test.Right = tool.Design.Right;
                    test.Second = tool.Design.SecondPart;
                    if (!tool.CanBuild || index == 3) TracePreview();
                    Apply(test.Name);
                }
                if (step == 72)
                {
                    int expected = test.Before + test.Plan.NativeCount - (index == 2 ? 1 : 0) +
                        (index == 3 || index == 9 ? 2 : index == 8 || index == 13 ? 1 : 0);
                    if (Cash != money || roads.CalculateEntityCount() != expected)
                        throw new Exception($"Expected {expected} edges and {money} cash. Saw {roads.CalculateEntityCount()}, {Cash}");
                    CheckEditor(index);
                }
            }
            catch (Exception ex)
            {
                test.Failed = true;
                Mod.Log.Warn("Editor exercise failed " + test.Name + " " + ex);
            }
        }

        private void VerifyEditorSuite()
        {
            for (int i = 0; i < editorRuns.Count; ++i) if (!editorRuns[i].Failed) CheckEditor(i);
            if (!editorRuns.Exists(x => x.Failed)) Mod.Log.Info("PASS all editor exercises after reload");
        }

        private void CheckEditor(int index)
        {
            var test = editorRuns[index];
            var p = test.Plan.Courses;
            void Check(Entity first, Entity last, string pair = null, Entity twoWay = default)
            {
                if (!RouteProbe.Check(EntityManager, first, last, out var lanes, pair, twoWay))
                    throw new Exception("Lane check " + pair + " " + lanes);
                if (!PathProbe.Check(World, first, last, out var paths)) throw new Exception("Path " + paths);
                archive.RecordRoute(EntityManager, first, last, pair, twoWay);
                Mod.Log.Info("PASS " + test.Name + " " + lanes + " " + paths);
            }
            void CheckEdge(Entity through, float3 origin, float2 direction, float before, float after, bool right)
            {
                var axis = EntityManager.GetComponentData<Curve>(through).m_Bezier;
                float expected = (right ? 1 : -1) * (after - before) * .5f;
                float offset = math.dot(axis.a.xz - origin.xz, MathUtils.Right(direction));
                float error = math.abs(expected - offset);
                Mod.Log.Info($"{test.Name} retained edge offset {offset:F3}, expected {expected:F3}, edge error {error:F4} m");
                if (error > .015f) throw new Exception("Through edge alignment changed");
            }
            if (index == 19)
            {
                var aligned = test.Plan.Start;
                var start = Unchanged(aligned.Source.Transition.Wide, true);
                var near = AtEnd(Site(-508, -207), true);
                var far = AtEnd(Site(-300, -205), false);
                var curve = EntityManager.GetComponentData<Curve>(near).m_Bezier;
                var next = EntityManager.GetComponentData<Curve>(far).m_Bezier;
                // The game centres the logical node between the two road
                // mouths. They are 2 m apart. Each road must stay straight.
                var shared = EntityManager.GetComponentData<Game.Net.Edge>(near).m_End;
                var nodeAt = EntityManager.GetComponentData<Node>(shared).m_Position;
                if (shared != EntityManager.GetComponentData<Game.Net.Edge>(far).m_Start ||
                    HighwaySection.Degree(EntityManager, shared) != 2 ||
                    math.distance(nodeAt, .5f * (curve.d + next.a)) > .015f)
                    throw new Exception("Disconnected or off-centre downstream node");
                if (!JoinPoint.Same(curve, aligned.NarrowCurve) ||
                    !JoinPoint.Same(curve, NetUtils.StraightCurve(Site(-508, -207), Site(-400, -207))) ||
                    !JoinPoint.Same(next, NetUtils.StraightCurve(Site(-400, -205), Site(-300, -205))))
                    throw new Exception("The shifted section or the next road changed heading");
                Check(start, far, "A2->B1");
                Check(start, far, "A3->B2");
                Check(start, AtEnd(Site(-219, -143), false), "A1->B1");
                Mod.Log.Info("PASS 2 m parallel shift, shared node centred, next section unchanged");
                return;
            }
            if (index >= 14) { VerifyDraw(index, test); return; }
            if (index < 3 || index == 7)
            {
                var parent = AtEnd(test.Pick.FarPosition, true);
                var through = AtEnd(p[test.Second - 1].m_Curve.d, false);
                if (index == 7)
                {
                    Check(parent, through, null, parent);
                    Check(AtEnd(p[test.Second].m_Curve.a, true), parent, null, parent);
                    return;
                }
                int branches = index == 1 ? 2 : 1;
                var branch = AtEnd(p[p.Length - 1].m_Curve.d, false);
                CheckEdge(through, test.Pick.Position, test.Pick.Direction, test.Pick.First.Width,
                    test.Plan.BuildType.Width, test.Right);
                StraightLanes(parent, through, test.Right, test.Name);
                for (int lane = 1; lane <= 5; ++lane)
                {
                    bool leaves = test.Right ? lane > 5 - branches : lane <= branches;
                    int target = leaves ? (test.Right ? lane - 5 + branches : lane) : (test.Right ? lane : lane - branches);
                    Check(parent, leaves ? branch : through, $"A{lane}->B{target}");
                }
                return;
            }
            if (index == 3 || index == 8 || index == 9)
            {
                bool right = index != 8;
                var afterA = test.Plan.Start;
                var afterB = test.Plan.End;
                var start = AtEnd(afterA.Centre.a, true);
                Entity After(JoinPoint join)
                {
                    var d = math.normalize(join.Centre.d.xz - join.Centre.a.xz);
                    float width = tool.Highways.Stock(join.Source.Count).Width;
                    var r = MathUtils.Right(d) * (float)Noodle.Core.ParallelFork.ThroughOffset(
                        width, join.After.Width, join.RightSide);
                    var result = AtEnd(join.Centre.d + new float3(r.x, 0, r.y), false);
                    CheckEdge(result, join.Position, d, width, join.After.Width, join.RightSide);
                    StraightLanes(AtEnd(join.Centre.a, true), result, join.RightSide, test.Name + (join.Outgoing ? " A" : " B"));
                    return result;
                }
                if (index == 9)
                {
                    var remaining = After(afterA);
                    var widened = After(afterB);
                    Check(start, remaining, "A3->B1");
                    Check(start, remaining, "A4->B2");
                    for (int i = 1; i <= 3; ++i)
                        Check(AtEnd(afterB.Centre.a, true), widened, $"A{i}->B{i}");
                    Check(start, widened, "A1->B4");
                    Check(start, widened, "A2->B5");
                    if (afterB.RampLane != 5 ||
                        math.distance(p[p.Length - 1].m_Curve.d, afterB.Position + new float3(0, 0, -10)) > .015f)
                        throw new Exception("Two-lane connector missed the new lane group");
                    Mod.Log.Info("PASS left exit lanes 1 and 2 merge into added right lanes 4 and 5");
                    return;
                }
                if (right)
                {
                    var aThrough = After(afterA);
                    Check(start, aThrough, "A2->B1");
                    Check(start, aThrough, "A3->B2");
                }
                else if (afterA.After != null) throw new Exception("A changed during a B-only gain");
                var end = After(afterB);
                var last = p[p.Length - 1].m_Curve.d;
                int outside = right ? 4 : 1;
                var contact = afterB.Position + new float3(0, 0, right ? -8 : 8);
                if (afterB.RampLane != outside || math.distance(contact, last) > .015 ||
                    !HighwayLanes.TryPick(EntityManager, end, contact, out var receiving, out _) ||
                    receiving.Count != 4 || math.abs(receiving.Curve(outside).a.z - contact.z) > .025)
                    throw new Exception("The ramp mouth does not align with the added outside lane at B");
                Mod.Log.Info($"PASS 3 to 4 ramp terminates on the new outside lane {outside}, 8 m from the original axis");
                var beforeB = AtEnd(right ? Site(15, -10) : Site(10, -153), true);
                for (int i = 1; i <= 3; ++i)
                    Check(beforeB, end, $"A{i}->B{(right ? i : i + 1)}");
                Check(start, end, $"A1->B{outside}");
                return;
            }
            Entity Approach(JoinPoint join)
            {
                var edge = AtEnd(join.Outgoing ? join.Centre.a : join.Centre.d, join.Outgoing);
                var road = EntityManager.GetComponentData<Edge>(edge);
                var node = join.Outgoing ? road.m_End : road.m_Start;
                if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(edge).m_Bezier, join.Retained) ||
                    math.distance(EntityManager.GetComponentData<Node>(node).m_Position, join.Position) > .025f ||
                    HighwaySection.Degree(EntityManager, node) != 2 ||
                    HighwaySection.Read(EntityManager, edge) == null)
                    throw new Exception("Selected end moved, lost a section or became fixed");
                return edge;
            }
            if (index >= 10)
            {
                var a = test.Plan.Start;
                var b = test.Plan.End;
                int lanes = index == 12 ? 2 : 1;
                if (test.Plan.BuildType.Lanes != lanes || test.Plan.BuildType.Back != 0 ||
                    a.Existing != (index != 11) || b.Existing != (index == 11 || index == 12))
                    throw new Exception("Wrong taper selection or automatic road type");
                var first = a.Existing ? Unchanged(a.Source.Transition.Wide, true) : Approach(a);
                if (a.Existing)
                {
                    var through = Aligned(a, first, test.Name + " A");
                    for (int lane = 1; lane <= a.ExitCount; ++lane)
                        Check(first, through, $"A{lane + lanes}->B{lane}");
                }
                Entity last;
                if (b.Existing)
                {
                    last = Unchanged(b.Source.Transition.Wide, false);
                    var through = Aligned(b, last, test.Name + " B");
                    for (int lane = 1; lane <= b.EntryCount; ++lane)
                        Check(through, last, $"A{lane}->B{lane}");
                }
                else if (index == 13)
                {
                    var through = AtEnd(Site(-405, -255), true);
                    last = AtEnd(Site(-215, -257), false);
                    CheckEdge(last, b.Position, new float2(1, 0), 12, 16, true);
                    StraightLanes(through, last, true, test.Name + " B");
                    Check(through, last, "A1->B1");
                    Check(through, last, "A2->B2");
                }
                else last = Approach(b);
                for (int lane = 1; lane <= lanes; ++lane)
                    Check(first, last, $"A{lane}->B{(index == 10 ? lane : lane + 2)}");
                return;
            }
            var firstRoad = Approach(test.Plan.Start);
            var lastRoad = Approach(test.Plan.End);
            Check(firstRoad, lastRoad);
            if (index == 4) VerifyCrossing(test.Plan, firstRoad, lastRoad, true);
            Mod.Log.Info($"PASS {test.Name} preserved both approaches and editable joins");
        }
    }
}
