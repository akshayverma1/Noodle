// Independent checks in one disposable city. A failed edit should not
// prevent collecting results for unrelated tools in the same session.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        internal void TestBackDuringDraw(float3 position)
        {
            PlaceDrawPoint(new DrawPoint(position));
            if (Draft.Count != 1) throw new Exception("Expected the first Draw point");
            drawGrip = 0;
            lastPointTime = UnityEngine.Time.realtimeSinceStartup;
            Command("back");
            if (Draft.Count != 0 || Dragging || lastPointTime >= 0 || cancelRequested || ToolbarOnly)
                throw new Exception("Back must release the point, clear double-click timing and stay in Draw");
        }

        internal void CheckCrestHandles()
        {
            CollectHandles();
            int peak = Array.FindIndex(handles, 0, handleCount, h => h.Kind == Grip.Peak);
            int deck = Array.FindIndex(handles, 0, handleCount, h => h.Kind == Grip.Deck);
            if (peak < 0 || deck < 0 || HandleIcon(Grip.Deck) != "level" ||
                handles[peak].Viewport == handles[deck].Viewport)
                throw new Exception("Crest needs two distinct map handles even at zero level length");
        }

        internal Action<float> TestContactDrag(bool first)
        {
            CollectHandles();
            var kind = first ? Grip.A : Grip.B;
            int index = Array.FindIndex(handles, 0, handleCount, h => h.Kind == kind);
            if (index < 0) throw new Exception("No grip " + kind);
            var press = handles[index];
            return shift => DragContact(press, new float2(shift, 0));
        }
    }

    public sealed partial class MapSmokeTest
    {
        private readonly Queue<(string title, int frames, Action<int> tick)> editorChecks =
            new Queue<(string, int, Action<int>)>();
        private readonly List<string> editorErrors = new List<string>();
        private int editorTick;

        private void RunEditorCheck()
        {
            if (editorTick < 0) { editorTick++; return; }
            var test = editorChecks.Peek();
            try
            {
                test.tick(editorTick++);
                if (editorTick <= test.frames) return;
                Mod.Log.Info("PASS " + test.title);
            }
            catch (Exception error)
            {
                editorErrors.Add(test.title);
                Mod.Log.Warn($"Editor check {test.title} at tick {editorTick - 1}: {error}");
                if (tool.Pending?.Drawing != null)
                    foreach (var join in tool.Pending.Drawing.Junctions) Mod.Log.Info("Junction " + join.Trace);
                TracePreview();
                if (tool.TestPlan != null)
                {
                    tool.TestPlan = null;
                    tool.Command("reset");
                }
                if (testKeys?.added == true) InputSystem.RemoveDevice(testKeys);
                if (testPointer?.added == true) InputSystem.RemoveDevice(testPointer);
            }
            editorChecks.Dequeue();
            editorTick = -4;
        }

        private float3 EditorRow(int index, int row) => origin + new float3(-195 + index * 68, 0, 637 + row * 90);

        private void QueueToolbarChecks()
        {
            // Feed the same Back command as the map's right mouse button.
            // The hidden test window can be out of focus.
            foreach (var mode in new[] { "move", "draw", "connect", "split", "divide", "merge", "slope", "smooth", "parallel" })
                editorChecks.Enqueue(("Empty right-click returns " + mode + " to the toolbar", 11, step =>
                {
                    if (step == 0)
                    {
                        tool.Command(mode);
                        tool.Command("reset");
                    }
                    if (step == 1 && mode == "draw") tool.TestBackDuringDraw(EditorRow(0, 0));
                    if (step == 3)
                    {
                        if (!tool.Active || tool.ToolbarOnly || tool.Design.Pick != null || tool.Session.A != null ||
                            tool.Draft.Count != 0) throw new Exception("Expected an empty tool");
                        tool.Command("back");
                    }
                    if (step == 8)
                    {
                        if (tool.Active || !tool.ToolbarOnly || tool.Pending != null)
                            throw new Exception("Expected just the toolbar");
                        tool.Command(mode);
                    }
                    if (step == 11 && (!tool.Active || tool.ToolbarOnly))
                        throw new Exception("Could not reopen the tool");
                }));
        }

        private void QueueRoadForks()
        {
            var d = tool.Design;
            void Need(bool condition, string reason)
            {
                if (!condition) throw new Exception(reason + ". " + tool.BuildStatus + " " + tool.RoutingNote);
            }
            HighwayPick Pick(float3 at, bool start)
            {
                var edge = GradeEdge(at, start);
                Need(HighwayPick.TryPick(EntityManager, edge, at, d.Mode, left, out var pick, out var why), why);
                tool.PickNetwork(pick);
                return pick;
            }
            foreach (bool oneWay in new[] { true, false })
            {
                var at = origin + (oneWay ? new float3(-80, 0, 413) : new float3(-130, 0, -710));
                var far = at - new float3(80, 0, 0);
                float3 first = default, second = default, finish = default;
                bool backwards = false, stemBackwards = false;
                editorChecks.Enqueue((oneWay ? "Divide 4 into 1 + 3 and merge back to 4" :
                    "Divide and merge an asymmetric street", 119, step =>
                {
                    if (step == 0)
                    {
                        SetTestAnarchy(false);
                        tool.Command("divide");
                        tool.Command("reset");
                        tool.Command("defaults");
                        Pick(oneWay ? far : at, oneWay);
                    }
                    if (step == 15 && oneWay)
                    {
                        Need(tool.CanBuild && d.Entry && d.First.Lanes == 2 && d.Second.Lanes == 2,
                            "Upstream division should face the highway");
                        tool.Command("reset");
                        Pick(at, false);
                        tool.Command("set-lanes:1");
                    }
                    if (step == 30)
                    {
                        Need(d.OneWayDivide == oneWay && d.First != null && d.Second != null &&
                            (oneWay ? d.First.Lanes == 1 && d.Second.Lanes == 3 :
                                d.First.Lanes + d.Second.Lanes == 3), "Wrong lane split");
                        first = tool.Pending.Courses[d.SecondPart - 1].m_Curve.d;
                        backwards = d.Second.Reverse != d.SecondInward;
                        second = backwards ? tool.Pending.Courses[d.SecondPart].m_Curve.a :
                            tool.Pending.Courses[tool.Pending.Courses.Length - 1].m_Curve.d;
                        Apply("Divide road");
                    }
                    if (step == 48)
                    {
                        var parent = GradeEdge(far, true);
                        var arm = GradeEdge(first, false);
                        var side = GradeEdge(second, backwards);
                        Need(PathProbe.Check(World, parent, arm, out var info, both: true), info);
                        Need(PathProbe.Check(World, oneWay ? parent : side, oneWay ? side : parent, out info, both: true), info);
                        if (!oneWay) return;
                        // Either choice of branch should align all four lanes in a single pass.
                        var junction = EntityManager.GetComponentData<Game.Net.Edge>(parent).m_End;
                        int checkedArms = 0;
                        foreach (var link in EntityManager.GetBuffer<Game.Net.ConnectedEdge>(junction, true))
                        {
                            if (link.m_Edge == parent) continue;
                            var smooth = new NetworkDesign();
                            smooth.Switch(WorkMode.Smooth);
                            smooth.Select(ForkEnd(parent, junction));
                            smooth.Select(ForkEnd(link.m_Edge, junction));
                            string status = smooth.Prepare(EntityManager, null, tool.Highways, out var preview);
                            Need(preview?.Courses.Length == 2, "Smooth disturbed the opposite Divide arm " + status);
                            for (int j = 0; j < 2; ++j)
                                Need(JoinPoint.Same(EntityManager.GetComponentData<Game.Net.Curve>(preview.OriginalAt(j)).m_Bezier,
                                    preview.Courses[j].m_Curve), "Smooth reshaped a clean Divide taper");
                            CheckSmoothFork(parent, junction, link.m_Edge);
                            ++checkedArms;
                        }
                        Need(checkedArms == 2, "Expected two arms at the divided highway");
                        tool.Command("smooth");
                        tool.Command("reset");
                        Pick(far, true);
                        Pick(second, backwards);
                        tool.Command("fork-preserve");
                        tool.Command("set-bend:3");
                    }
                    if (step == 64)
                    {
                        if (oneWay)
                        {
                            var run = d.Chain;
                            Need(tool.CanBuild && run?.Branches?.Count == 1, "Smooth lost the side arm");
                            Need(run.HasDedicatedFork && !d.AlignForks, "Smooth did not keep the custom fork option");
                            var oldSide = run.Branches[0].Axis;
                            var newSide = tool.Pending.Courses[run.Count].m_Curve;
                            float2 Local(Colossal.Mathematics.Bezier4x3 road, float2 p)
                            {
                                var dir = math.normalize(road.b.xz - road.a.xz);
                                var v = p - road.a.xz;
                                return new float2(math.dot(dir, v), math.dot(Colossal.Mathematics.MathUtils.Right(dir), v));
                            }
                            var oldMain = run.Axis(1);
                            var newMain = tool.Pending.Courses[1].m_Curve;
                            Need(math.distance(Local(oldMain, oldSide.a.xz), Local(newMain, newSide.a.xz)) < .01f &&
                                math.distance(Local(oldMain, oldSide.b.xz), Local(newMain, newSide.b.xz)) < .01f &&
                                math.distance(oldSide.d, newSide.d) < .01f, "Smooth changed the overlap or branch angle");
                            Mod.Log.Info("PASS Smooth preserves ramp overlap and angle at a highway fork");
                        }
                        tool.Command("merge");
                        tool.Command("reset");
                        tool.Command("defaults");
                        Pick(second, backwards);
                        Pick(first, false);
                        if (oneWay) tool.Command("set-firstRoad:" + PracticeStreet(2, 1).Index);
                    }
                    if (step == 80 && oneWay)
                    {
                        Need(d.OneWayMerge && tool.Pending?.BuildType == PracticeStreet(2, 1) &&
                            tool.Pending.Courses.Length > d.StemPart, "Missing asymmetric merge preview");
                        Mod.Log.Info("Same-direction arms into an asymmetric street: " + tool.BuildStatus);
                        tool.Command("set-firstRoad:0");
                    }
                    if (step == 96)
                    {
                        Need(d.OneWayMerge == oneWay && d.First != null && (oneWay ? d.First.Lanes == 4 && d.First.Back == 0 :
                            d.First.Lanes + d.First.Back == 3 && d.First.Back > 0), "Wrong merged road");
                        finish = d.First.Reverse ? tool.Pending.Courses[d.StemPart].m_Curve.a :
                            tool.Pending.Courses[tool.Pending.Courses.Length - 1].m_Curve.d;
                        stemBackwards = d.First.Reverse;
                        Apply("Merge road");
                    }
                    if (step == 119)
                    {
                        var stem = GradeEdge(finish, stemBackwards);
                        var arm = GradeEdge(first, false);
                        var side = GradeEdge(second, backwards);
                        Need(PathProbe.Check(World, arm, stem, out var info, both: true), info);
                        Need(PathProbe.Check(World, oneWay ? side : stem, oneWay ? stem : side, out info, both: true), info);
                        SetTestAnarchy(true);
                    }
                }));
            }
        }

        private void QueueSlopeForkCheck()
        {
            var em = EntityManager;
            var west = origin + new float3(120, 0, -55);
            var split = west + new float3(40, 0, 0);
            var tee = split + new float3(80, 0, 0);
            var east = tee + new float3(60, 0, 0);
            math.sincos(math.radians(12f), out float sin, out float cos);
            var direction = new float3(cos, 0, -sin);
            var near = split + 40 * direction;
            var far = near + 55 * direction;
            var ordinary = tee + 96 * new float3(.5f, 0, math.sin(math.radians(60f)));
            Game.Tools.NetCourse Line(float3 a, float3 b)
            {
                var course = RoadPlan.Course(NetUtils.StraightCurve(a, b), Entity.Null, Entity.Null, 0, 1);
                RoadPlan.PreserveJunctions(ref course);
                return course;
            }
            var seed = new[] { Line(west, split), Line(split, tee), Line(tee, east),
                Line(split, near), Line(near, far), Line(tee, ordinary) };
            var edges = new Entity[seed.Length];
            RunRecord edit = null;
            void Need(bool ok, string why)
            {
                if (!ok) throw new Exception(why + ". " + tool.BuildStatus);
            }
            void Select(float3 point, Entity node)
            {
                Need(HighwayPick.TryPick(em, node, point, WorkMode.Slope, left, out var pick, out var why), why);
                tool.PickNetwork(pick);
            }
            void Check(RoadPlan plan)
            {
                Need(tool.CanBuild && tool.Design.Chain?.Count == 3 && plan?.Courses.Length == seed.Length &&
                    plan.Originals != null, "Missing or unbuildable fork sections");
                float3 Raised(float3 p) => p + new float3(0, .1f * (p.x - west.x), 0);
                for (int i = 0; i < edges.Length; i++)
                {
                    int index = Array.IndexOf(plan.Originals, edges[i]);
                    Need(index >= 0, "Lost section " + i);
                    if (i >= 3)
                    {
                        var run = plan.Design.Chain;
                        var arm = run.Branches[index - run.Count];
                        Need(arm.Id == edges[i] && run.IsDirectBranch(arm) == (i != 4),
                            "Slope should trace only the two arms touching the selected road");
                    }
                    var original = em.GetComponentData<Curve>(edges[i]).m_Bezier;
                    var course = plan.Courses[index];
                    var c = course.m_Curve;
                    Need(JoinPoint.SameHorizontal(c, original), "Slope moved section " + i + " sideways");
                    if (i <= 3)
                    {
                        // The through road and first 40 m of the 12-degree arm
                        // must share the same plane across the whole overlap.
                        Need(math.distance(c.a, Raised(original.a)) < .02f && math.distance(c.b, Raised(original.b)) < .02f &&
                            math.distance(c.c, Raised(original.c)) < .02f && math.distance(c.d, Raised(original.d)) < .02f,
                            "Section " + i + " left the 10% through grade");
                        if (i == 3)
                        {
                            float grade = 100 * (c.b.y - c.a.y) / math.distance(c.a.xz, c.b.xz);
                            Need(math.abs(grade - 10 * cos) < .02f &&
                                math.distance(course.m_EndPosition.m_Position, Raised(near)) < .02f,
                                $"Wrong acute branch grade {grade:F3}% or first node height");
                        }
                        continue;
                    }
                    var start = Raised(original.a);
                    var end = em.GetComponentData<Node>(em.GetComponentData<Edge>(edges[i]).m_End).m_Position;
                    Need(math.distance(c.a, start) < .02f && math.distance(course.m_StartPosition.m_Position, start) < .02f &&
                        math.distance(course.m_EndPosition.m_Position, end) < .02f &&
                        math.distance(c.c, original.c) < .02f && math.distance(c.d, original.d) < .02f,
                        "Detached branch or moved its far end at " + i);
                    if (i == 4) Need(math.abs(100 * (c.b.y - c.a.y) / math.distance(c.a.xz, c.b.xz) - 10 * cos) < .02f,
                        "The unhighlighted section should still continue the acute branch grade");
                    if (i == 5) Need(math.distance(c.b - c.a, original.b - original.a) < .02f,
                        "The 60-degree branch should only move with the junction");
                }
            }
            editorChecks.Enqueue(("Slope matches an acute fork, preserves a normal branch and replays both", 121, step =>
            {
                if (step == 0)
                {
                    SetTestAnarchy(true);
                    tool.Command("connect");
                    tool.Command("reset");
                    var road = tool.Highways.Stock(2).Prefab;
                    var side = tool.Highways.Stock(1).Prefab;
                    tool.TestPlan = new RoadPlan(road, seed, types: new[] { road, road, road, side, side, side });
                }
                if (step == 15) Apply("Seed flat highway with 12 and 60 degree branches");
                if (step == 30)
                {
                    for (int i = 0; i < seed.Length; ++i) edges[i] = GradeEdge(seed[i].m_Curve.d, false);
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.Command("defaults");
                    Select(west, em.GetComponentData<Edge>(edges[0]).m_Start);
                    Select(east, em.GetComponentData<Edge>(edges[2]).m_End);
                }
                if (step == 38)
                {
                    tool.Command("slope-end");
                    tool.Command("set-easeIn:0");
                    tool.Command("set-easeOut:0");
                    tool.Command("set-grade:10");
                    tool.Command("nodes-keep");
                }
                if (step == 53 || step == 68)
                {
                    Need(tool.Design.SlideNodes == (step == 68), "Wrong node choice");
                    Check(tool.Pending);
                    if (step == 53) { tool.Command("nodes-slide"); return; }
                    edit = new RunRecord(em, tool.Pending);
                    Apply("Grade through the acute fork");
                }
                if (step != 85 && step != 103 && step != 121) return;
                Need(edit.Read(em, step != 103) != null, "Fork curves or node positions differ from recorded edit");
                if (step == 85) tool.Command("undoMove");
                if (step == 103) tool.Command("redoMove");
            }));
        }

        private void StartEditorChecks()
        {
            void Need(bool ok, string what)
            {
                if (!ok) throw new Exception($"{what}. {tool.BuildStatus} {tool.MoveNote}");
            }
            float3 P(float x, float z) => origin + new float3(x, 0, z);
            float3 Row(int i, int j) => EditorRow(i, j);
            HighwayPick NodeAt(float3 position, WorkMode mode)
            {
                var node = EntityManager.GetComponentData<Edge>(GradeEdge(position, false)).m_End;
                Need(HighwayPick.TryPick(EntityManager, node, position, mode, left, out var result, out var reason),
                    "Cannot select " + position + " " + reason);
                return result;
            }
            void Connect()
            {
                tool.Command("connect");
                tool.Command("reset");
                tool.Command("road-" + tool.Highways.Stock(1).Index);
            }
            var d = tool.Design;
            void Tap(Key key)
            {
                inputWait = 0;
                InputSystem.QueueStateEvent(testKeys, new KeyboardState(key));
                InputSystem.QueueStateEvent(testPointer, new MouseState().WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(testPointer, new MouseState());
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
            }
            editorChecks.Enqueue(("Draw captures a quick Shift-click exactly once", 6, step =>
            {
                if (step == 0)
                {
                    tool.Command("draw");
                    testKeys = TestDevice<Keyboard>();
                    testPointer = TestDevice<Mouse>();
                }
                if (step == 2) Tap(Key.LeftShift);
                if (step == 3)
                {
                    if (!tool.ReceivedShiftClick && ++inputWait < 10) { --editorTick; return; }
                    Need(tool.Drawing && tool.ReceivedShiftClick, "Draw lost the Shift-click");
                }
                if (step == 6)
                {
                    InputSystem.RemoveDevice(testKeys);
                    InputSystem.RemoveDevice(testPointer);
                    Need(!tool.ReceivedShiftClick, "Draw repeated the Shift-click");
                }
            }));
            editorChecks.Enqueue(("Alt-click to toggle a corner", 36, step =>
            {
                if (step == 0)
                {
                    tool.Command("move");
                    tool.Command("spread");
                    testKeys = TestDevice<Keyboard>();
                    testPointer = TestDevice<Mouse>();
                }
                if (step == 3 || step == 21) Tap(step == 3 ? Key.LeftAlt : Key.RightAlt);
                if (step == 4 || step == 22)
                {
                    if (!tool.ReceivedAltClick && ++inputWait < 10) { --editorTick; return; }
                    Need(tool.ReceivedAltClick && !tool.ReceivedShiftClick, "Alt click lost between updates");
                    var grip = NodeAt(P(535, 175), WorkMode.Move);
                    Need(d.Corners.Contains(grip.Node) == (step == 22), "Wrong initial corner flag");
                    tool.PressNetwork(grip);
                }
                if (step == 36)
                {
                    InputSystem.RemoveDevice(testKeys);
                    InputSystem.RemoveDevice(testPointer);
                    Need(!tool.MoveBusy && d.Placing && d.CanMark && !d.Sharp && !d.Corners.Contains(d.Pick.Node),
                        "Failed to smooth the corner");
                    Mod.Log.Info("PASS Alt-click sharp and smooth, both keys, including quick releases");
                }
            }));

            RoadPlan shortLoop = null;
            MoveEdit loopEdit = null;
            editorChecks.Enqueue(("Elastic move of a crossing loop", 76, step =>
            {
                if (step == 0)
                {
                    Connect();
                    tool.Command("loop");
                    tool.Command("over");
                    if (!tool.Session.Slide) tool.Command("slide");
                    Need(HighwayLanes.TryPick(EntityManager, GradeEdge(P(315, -310), false), P(315, -310), out a, out _), "Slide A");
                    Need(HighwayLanes.TryPick(EntityManager, GradeEdge(P(385, -270), true), P(385, -270), out b, out _), "Slide B");
                    tool.Session.Pick(a);
                    tool.Session.Pick(b);
                }
                if (step == 13)
                {
                    shortLoop = tool.Pending;
                    Need(shortLoop?.Reference?.Crossing != null, "Missing self-crossing loop");
                    Apply("Build isolated crossing loop");
                }
                if (step == 30)
                {
                    tool.Command("move");
                    tool.Command("spread");
                    var at = shortLoop.Courses[shortLoop.Courses.Length / 2].m_Curve.d;
                    var grip = NodeAt(at, WorkMode.Move);
                    tool.PickNetwork(grip);
                    tool.PlaceNetwork(grip.Position + new float3(4, 0, 1));
                }
                if (step == 44)
                {
                    loopEdit = tool.Pending?.Moves?[0];
                    Need(tool.CanBuild && loopEdit != null && !loopEdit.Seed.Whole && loopEdit.Seed.CanAdjust &&
                        !loopEdit.Seed.Start.HasValue && !loopEdit.Seed.End.HasValue &&
                        math.distance(loopEdit.Target.Positions[0], loopEdit.Source.Positions[0]) < 2 &&
                        math.distance(loopEdit.Target.Positions[loopEdit.Pivot], loopEdit.Source.Positions[loopEdit.Pivot]) > 4 &&
                        math.isfinite(SelfGap(tool.Pending)), "Elastic did not deform the open loop or lost clearance");
                    Mod.Log.Info("Elastic loop deck gap " + SelfGap(tool.Pending));
                    tool.ReleaseMove(true, true);
                }
                if (step == 59)
                {
                    Need(!tool.MoveBusy && tool.CanRetune && loopEdit.Target.Read(EntityManager, loopEdit.Pivot) != null,
                        "Elastic loop did not commit");
                    tool.Command("undoMove");
                }
                if (step == 76)
                {
                    Need(!tool.MoveBusy && loopEdit.Source.Read(EntityManager, loopEdit.Pivot) != null,
                        "Undo did not restore the loop");
                    Mod.Log.Info("PASS elastic move and exact undo on an isolated self-crossing loop");
                }
            }));

            void Anarchy(bool enabled) => SetTestAnarchy(enabled);

            editorChecks.Enqueue(("Connect two open highway lanes to the outer pair of four", 48, step =>
            {
                var start = P(-80, -760);
                var end = P(80, -756);
                if (step == 0)
                {
                    Connect();
                    Anarchy(false);
                    tool.Command("road-0");
                    tool.Command("curve");
                    Need(HighwayLanes.TryPick(EntityManager, GradeEdge(end, true), end, out b, out _, true), "B");
                    tool.Session.Pick(b);
                    Need(tool.Session.PickingSource, "Destination picked first");
                    Need(HighwayLanes.TryPick(EntityManager, GradeEdge(start, false), start, out a, out _, false), "A");
                    tool.Session.Pick(a);
                    Need(tool.Session.A == a && tool.Session.B == b, "Wrong travel direction");
                    tool.Command("set-a:2");
                    tool.Command("set-b:1");
                }
                if (step == 15 || step == 30)
                {
                    var plan = tool.Pending;
                    bool right = step == 30;
                    Need(tool.CanBuild && plan?.BuildType == tool.Highways.Stock(2) &&
                        tool.FirstLaneA == 1 && tool.FirstLaneB == (right ? 3 : 1) &&
                        plan.Start.Guides.Count >= 2 && plan.End.Guides.Count >= 2 &&
                        math.distance(plan.Courses[plan.Courses.Length - 1].m_Curve.d,
                            end + new float3(0, 0, right ? -4 : 4)) < .025f, "Wrong outer lane pair");
                    if (right) Apply("Build straight into lanes 3 and 4");
                    else
                    {
                        tool.Command("set-a:1");
                        tool.Command("set-b:4");
                        tool.Command("straight");
                    }
                }
                if (step == 48)
                {
                    Anarchy(true);
                    foreach (var pair in new[] { "A1->B3", "A2->B4" })
                        Need(RouteProbe.Check(EntityManager, a.Edge, b.Edge, out var report, pair), pair + " " + report);
                }
            }));

            QueueRoadForks();
            editorChecks.Enqueue(("Connect undo after unrelated construction and redo with the same lanes", 40, step =>
            {
                var start = P(-80, -760);
                var end = P(80, -756);
                if (step == 0)
                {
                    tool.Command("connect");
                    Need(tool.CanUndo, "No Connect history");
                    tool.Command("undoMove");
                }
                if (step == 18 || step == 40)
                {
                    var entry = GradeEdge(start, false);
                    var exit = GradeEdge(end, true);
                    Need(!tool.MoveBusy && tool.CanRedo == (step == 18), "Wrong Connect history position");
                    var node = EntityManager.GetComponentData<Edge>(entry).m_End;
                    Need(HighwaySection.Degree(EntityManager, node) == (step == 18 ? 1 : 2), "Wrong approach degree");
                    var untouched = GradeEdge(P(-160, 413), true);
                    Need(HighwaySection.Degree(EntityManager, EntityManager.GetComponentData<Edge>(untouched).m_End) == 3,
                        "Undo affected the unrelated highway split");
                    if (step == 18) tool.Command("redoMove");
                    else foreach (var pair in new[] { "A1->B3", "A2->B4" })
                        Need(RouteProbe.Check(EntityManager, entry, exit, out var report, pair), pair + " " + report);
                }
            }));
            foreach (string shape in new[] { "straight", "curve" })
            {
                var start = shape == "straight" ? P(-440, 90) : P(325, -635);
                var end = shape == "straight" ? P(-440, 210) : P(325, -515);
                editorChecks.Enqueue(("Opposing highway " + shape + " along existing lanes", 15, step =>
                {
                    if (step == 0)
                    {
                        Connect();
                        Anarchy(true);
                        tool.Command(shape);
                        var offset = new float3(shape == "straight" ? 70 : 100, 0, 0);
                        Need(HighwayLanes.TryPick(EntityManager, GradeEdge(start, false), start - offset, out var u, out _, true), "A");
                        Need(HighwayLanes.TryPick(EntityManager, GradeEdge(end, true), end - offset, out var v, out _, false), "B");
                        tool.Session.Pick(u);
                        tool.Session.Pick(v);
                        tool.Command("keep");
                    }
                    if (step != 15) return;
                    Need(tool.CanBuild && tool.Pending.Start.Interior && tool.Pending.End.Interior &&
                        tool.Pending.Reference.Crossing == null, "Could not connect opposing carriageways at midpoints");
                }));
                editorChecks.Enqueue(("Built and routed opposing highway " + shape, 33, step =>
                {
                    if (step == 0)
                    {
                        Connect();
                        Anarchy(false);
                        tool.Command(shape);
                        Need(HighwayLanes.TryPick(EntityManager, GradeEdge(start, false), start, out a, out _, true), "A");
                        Need(HighwayLanes.TryPick(EntityManager, GradeEdge(end, true), end, out b, out _, false), "B");
                        tool.Session.Pick(a);
                        tool.Session.Pick(b);
                    }
                    if (step == 15)
                    {
                        var path = tool.Pending?.Reference;
                        Need(tool.CanBuild && path != null && !path.IsLoop && path.Crossing == null &&
                            (shape == "straight" ? math.abs(path.Length - 120) < .01 : path.Length > 175),
                            "Unbuildable opposing connection");
                        Apply("Opposing highway " + shape + " without Anarchy");
                    }
                    if (step == 33)
                    {
                        Anarchy(true);
                        Need(RouteProbe.Check(EntityManager, a.Edge, b.Edge, out var lanes), "Lane links " + lanes);
                        Need(PathProbe.Check(World, a.Edge, b.Edge, out var route), "Routing " + route);
                    }
                }));
            }

            editorChecks.Enqueue(("Connect restores both splits and reopens a kept-lane U-turn", 102, step =>
            {
                var u = P(225, -635);
                var v = P(225, -515);
                void PickPair(bool existing)
                {
                    void Pick(bool first, float3 at)
                    {
                        var edge = GradeEdge(P(125, at.z - origin.z), first);
                        Need(HighwayLanes.TryPick(EntityManager, edge, at, out var pick, out _, first, left) &&
                            pick.AtJunction == existing, "Could not pick the approach");
                        tool.Session.Pick(pick);
                    }
                    Pick(true, u);
                    Pick(false, v);
                }
                if (step == 0)
                {
                    Connect();
                    Anarchy(true);
                    tool.Command("curve");
                    PickPair(false);
                    tool.Command("keep");
                }
                if (step == 16)
                {
                    var plan = tool.Pending;
                    Need(plan?.Reference != null && plan.Start.After == null && plan.End.After == null &&
                        plan.Start.Pose.Tx > .9 && plan.End.Pose.Tx < -.9 &&
                        math.abs(plan.Start.Pose.Ty) > .15 && math.abs(plan.End.Pose.Ty) > .15,
                        "U-turn did not separate from the through lanes");
                    Apply("Kept-lane U-turn");
                }
                if (step == 31)
                {
                    Need(tool.Session.A == null && tool.Session.B == null, "Picks survived the first build");
                    tool.Command("undoMove");
                }
                if (step == 51)
                {
                    Need(tool.CanRedo && GradeEdge(P(125,-635), true) == GradeEdge(P(325,-635), false) &&
                        GradeEdge(P(125,-515), false) == GradeEdge(P(325,-515), true), "Undo lost a through road");
                    tool.Command("redoMove");
                }
                if (step == 71)
                {
                    PickPair(true);
                    tool.Command("curve");
                }
                if (step == 86)
                {
                    var curve = tool.Pending?.Reference;
                    Need(tool.CanBuild && curve != null && curve.At(curve.Length * .5).X > u.x + 15,
                        "Second connection lost its curve");
                    tool.Command("straight");
                }
                if (step == 102)
                {
                    var chord = tool.Pending?.Reference;
                    Need(chord != null && math.abs(chord.Length - 120) < .2, "Straight did not restore the chord");
                    tool.Command("reset");
                }
            }));

            editorChecks.Enqueue(("Slope hover includes the last edge and retains the selected stretch", 30, step =>
            {
                if (step == 0)
                {
                    Anarchy(true);
                    tool.Command("slope");
                }
                if (step == 4)
                {
                    var start = NodeAt(Row(1, 1), WorkMode.Slope);
                    var near = NodeAt(Row(3, 1), WorkMode.Slope);
                    var hit = GradeEdge(Row(3, 1), true);
                    Need(tool.SlopeEnd(hit, near) == near && d.Chain == null, "Hover before A");
                    tool.PickNetwork(start);
                    Need(d.AwaitingEnd && d.Chain == null, "Single pick highlighted a segment");
                    var end = tool.SlopeEnd(hit, near);
                    Need(end.Node == NodeAt(Row(4, 1), WorkMode.Slope).Node, "Hover stopped before the segment");
                    Need(tool.SlopeEnd(near.Node, near) == near, "Direct node hover extended the selection");
                    tool.PickNetwork(end);
                }
                if (step == 19)
                {
                    Need(d.Chain?.Count == 3 && d.EndPick != null, "Selected highlight disappeared");
                    tool.Command("back");
                }
                if (step == 30) Need(d.AwaitingEnd && d.Chain == null, "Old route survived Back");
            }));

            editorChecks.Enqueue(("Free crest and level handles snap back, Reset keeps the crest", 30, step =>
            {
                if (step == 0)
                {
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.PickNetwork(NodeAt(Row(1, 1), WorkMode.Slope));
                    tool.PickNetwork(NodeAt(Row(4, 1), WorkMode.Slope));
                }
                if (step == 5)
                {
                    Need(!d.SlideNodes, "Flat selection should keep its nodes");
                    tool.Command("slope-crest");
                    tool.Command("set-rise:1");
                    tool.Command("nodes-keep");
                    tool.Command("set-peak:51.375");
                }
                if (step == 9)
                {
                    Need(d.SlideNodes && Math.Abs(d.Slope.LevelStart - 51.375) < .001, "Crest snapped during drag");
                    tool.Command("nodes-keep");
                }
                if (step == 13)
                {
                    Need(!d.SlideNodes && Math.Abs(d.Slope.LevelStart - 68) < .01, "Crest missed nearest node");
                    tool.Command("set-deck:61.75");
                }
                if (step == 17)
                {
                    Need(d.SlideNodes && Math.Abs(d.Slope.LevelEnd - 129.75) < .01, "Level run snapped during drag");
                    tool.Command("nodes-keep");
                }
                if (step == 24)
                {
                    Need(!d.SlideNodes && Math.Abs(d.Slope.LevelStart - 68) < .01 &&
                        Math.Abs(d.Slope.LevelEnd - 136) < .01 && tool.Pending?.RunCuts == null,
                        "Keep failed to restore both level boundaries");
                    var a = d.Pick;
                    var b = d.EndPick;
                    tool.Command("set-easeIn:30");
                    tool.Command("set-easeOut:90");
                    Need(d.EaseIn == 30 && d.EaseOut == 70, "Easing exceeded the available length");
                    tool.Command("resetValues");
                    Need(!tool.CanReset && d.Pick == a && d.EndPick == b && !d.HasNodeChoice,
                        "Reset lost the crest picks or left a manual node choice");
                }
                if (step == 30)
                    Need(d.Slope?.Shape == SlopeShape.Crest && d.ByHeight && d.SlideNodes &&
                        Math.Abs(d.Slope.LevelStart - 102) < .01 && d.LevelMetres == 0 &&
                        d.Rise == ConnectSession.DefaultClearance && !tool.CanReset,
                        "Reset did not restore the default crest");
            }));

            editorChecks.Enqueue(("Slope snaps both handles without making Change permanent", 33, step =>
            {
                if (step == 0)
                {
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.PickNetwork(NodeAt(Row(1, 1), WorkMode.Slope));
                    tool.PickNetwork(NodeAt(Row(4, 1), WorkMode.Slope));
                }
                if (step == 5)
                {
                    Need(!d.SnapSlope, "Slope snapping should start off");
                    tool.Command("snap");
                    tool.Command("slope-crest");
                    tool.Command("nodes-keep");
                    tool.Command("set-peak:88");
                }
                if (step == 9)
                {
                    Need(d.SnapSlope && d.SlideNodes && !d.HasNodeChoice &&
                        Math.Abs(d.Slope.LevelStart - 88) < .01, "Distant node captured the crest");
                    tool.Command("set-peak:64");
                }
                if (step == 13)
                {
                    Need(!d.SlideNodes && !d.HasNodeChoice && Math.Abs(d.Slope.LevelStart - 68) < .01,
                        "Crest failed to reuse a nearby node");
                    tool.Command("set-deck:52");
                }
                if (step == 17)
                {
                    Need(d.SlideNodes && !d.HasNodeChoice && Math.Abs(d.Slope.LevelEnd - 120) < .01,
                        "Level run could not leave the node");
                    tool.Command("set-deck:63");
                }
                if (step == 21)
                {
                    Need(!d.SlideNodes && !d.HasNodeChoice && Math.Abs(d.Slope.LevelEnd - 136) < .01,
                        "Level run failed to reuse a nearby node");
                    tool.Command("set-peak:86");
                    tool.Command("set-peak:62");
                }
                if (step == 25)
                {
                    Need(!d.SlideNodes && Math.Abs(d.Slope.LevelStart - 68) < .01 &&
                        Math.Abs(d.Slope.LevelEnd - 136) < .01, "Moving the crest lost the snapped level run");
                    tool.Command("peak+");
                }
                if (step == 29)
                {
                    Need(d.SlideNodes && Math.Abs(d.Slope.LevelStart - 69) < .01, "One-metre nudge got stuck");
                    tool.Command("nodes-slide");
                    tool.Command("set-peak:65");
                }
                if (step == 33)
                {
                    Need(d.SlideNodes && d.HasNodeChoice && Math.Abs(d.Slope.LevelStart - 68) < .01 &&
                        Math.Abs(d.Slope.LevelEnd - 136) < .01, "Snapping overrode a deliberate Change");
                    tool.Command("snap");
                }
            }));

            editorChecks.Enqueue(("Single-section reversed crest, inserted deck and shared undo/redo", 112, step =>
            {
                var a = Row(3, 1);
                var b = Row(2, 1);
                if (step == 0)
                {
                    Anarchy(true);
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.PickNetwork(NodeAt(a, WorkMode.Slope));
                    tool.PickNetwork(NodeAt(b, WorkMode.Slope));
                }
                if (step == 5)
                {
                    Need(d.Chain?.Count == 1 && !d.SlideNodes, "Expected one level section");
                    tool.Command("slope-end");
                    tool.Command("set-rise:6");
                }
                if (step == 10)
                {
                    Need(d.SlideNodes && tool.Pending?.RunCuts?.Count == 3, "Missing automatic easing points");
                    if (!d.SnapSlope) tool.Command("snap");
                    tool.Command("slope-crest");
                    tool.Command("set-rise:1");
                    tool.Command("set-peak:22");
                    tool.Command("set-deck:24");
                }
                if (step == 18)
                {
                    Need(d.SnapSlope && d.SlideNodes && !d.HasNodeChoice && tool.CanBuild && tool.Pending?.RunCuts?.Count == 3 &&
                        Math.Abs(d.Slope.LevelEnd - 46) < .001, "Expected two new level boundaries");
                    tool.Command("snap");
                    Apply("Build single-section crest");
                }
                if (step == 40 || step == 84)
                {
                    var l = GradeEdge(b, true);
                    var r = GradeEdge(a, false);
                    var top = GradeEdge(b + new float3(22, 1, 0), true);
                    var deck = EntityManager.GetComponentData<Curve>(top).m_Bezier;
                    Need(l != r && math.distance(deck.d, a + new float3(-22, 1, 0)) < .02f &&
                        tool.CanUndo && PathProbe.Check(World, l, r, out _), "Missing raised deck or traffic route");
                    tool.Command("undoMove");
                }
                if (step == 62 || step == 108)
                {
                    Need(GradeEdge(b, true) == GradeEdge(a, false) && tool.CanRedo &&
                        d.Mode == WorkMode.Slope && d.Chain?.Count == 1, "Undo did not restore the single section");
                    if (step == 62) tool.Command("redoMove");
                }
            }));

            editorChecks.Enqueue(("Parallel, Slope and Smooth keep or reduce a split road, with undo and redo", 165, step =>
            {
                var a = Row(2, 1);
                var b = Row(3, 1);
                var middle = math.lerp(a, b, .5f);
                void Select(string name, WorkMode mode)
                {
                    tool.Command(name);
                    tool.Command("reset");
                    tool.PickNetwork(NodeAt(b, mode));
                    tool.PickNetwork(NodeAt(a, mode));
                }
                if (step == 0)
                {
                    Anarchy(true);
                    tool.Command("move");
                    tool.Command("node-add");
                    Need(HighwayPick.TryPick(EntityManager, GradeEdge(a, true), middle, WorkMode.Move,
                        left, out var pick, out _) && pick.Interior, "Missing split point");
                    tool.PlaceNode(pick, NodeAction.Add, pick.Position);
                    tool.ReleaseMove(true, true);
                }
                if (step == 20)
                {
                    Need(GradeEdge(a, true) != GradeEdge(b, false), "Split did not persist");
                    Select("parallel", WorkMode.Parallel);
                }
                if (step == 25)
                {
                    Need(!d.ChangeNodes && tool.Pending?.Courses.Length == 2, "Parallel did not match the original");
                    tool.Command("nodes-slide");
                }
                if (step == 30)
                {
                    Need(d.ChangeNodes && tool.Pending?.Courses.Length == 1, "Parallel did not simplify the copy");
                    Select("slope", WorkMode.Slope);
                }
                if (step == 35)
                {
                    Need(!d.ChangeNodes && tool.Pending?.Courses.Length == 2, "Slope did not keep the existing nodes");
                    tool.Command("nodes-slide");
                }
                if (step == 40 || step == 88)
                {
                    Need(d.ChangeNodes && tool.Pending?.RunCuts?.Count == 1 && tool.CanBuild, "Missing combined span");
                    Apply("Combine the split road");
                }
                if (step == 60 || step == 108 || step == 148)
                {
                    Need(GradeEdge(a, true) == GradeEdge(b, false) && tool.CanUndo, "Combined road or undo missing");
                    if (step != 148) tool.Command("undoMove");
                }
                if (step == 70 || step == 128)
                {
                    Need(GradeEdge(a, true) != GradeEdge(b, false) && tool.CanRedo, "Undo did not restore the node");
                    if (step == 70) Select("smooth", WorkMode.Smooth);
                    else
                    {
                        Need(tool.Pending?.RunCuts?.Count == 1 && tool.CanBuild,
                            "Cannot reapply Smooth after restoring a removed node " + tool.BuildStatus);
                        tool.Command("redoMove");
                    }
                }
                if (step == 74)
                {
                    Need(d.ChangeNodes && tool.Pending?.RunCuts?.Count == 1, "Smooth should simplify by default");
                    tool.Command("nodes-keep");
                }
                if (step == 77)
                {
                    Need(!d.ChangeNodes && tool.Pending?.Courses.Length == 2, "Smooth did not keep both sections");
                    tool.Command("nodes-slide");
                }
                if (step == 165) tool.Command("back");
            }));

            editorChecks.Enqueue(("Insert, slide, remove and restore a node on a 3% approach", 98, step =>
            {
                var start = P(-550, -220) + new float3(0, 2.4f, 0);
                var end = P(-470, -220);
                var inserted = math.lerp(start, end, .4f);
                var slid = math.lerp(start, end, .65f);
                if (step == 0)
                {
                    tool.Command("move");
                    tool.Command("node-add");
                    Need(HighwayPick.TryPick(EntityManager, GradeEdge(start, true), inserted, WorkMode.Move,
                        left, out var pick, out _) && pick.Interior, "Missing insertion point");
                    tool.PlaceNode(pick, NodeAction.Add, pick.Position);
                    tool.ReleaseMove(true, true);
                }
                if (step == 20 || step == 40)
                {
                    bool slide = step == 20;
                    var pick = NodeAt(slide ? inserted : slid, WorkMode.Move);
                    Need(pick.Second != null && tool.CanUndo, "Missing through node or undo");
                    tool.Command(slide ? "node-slide" : "node-remove");
                    tool.PlaceNode(pick, slide ? NodeAction.Slide : NodeAction.Remove, slid);
                    tool.ReleaseMove(true, true);
                }
                if (step == 60 || step == 98)
                {
                    Need(GradeEdge(start, true) == GradeEdge(end, false), "Did not restore the directed approach");
                    if (step == 60) tool.Command("undoMove");
                    else tool.Command("node-move");
                }
                if (step == 79)
                {
                    Need(NodeAt(slid, WorkMode.Move).Second != null && tool.CanRedo, "Undo lost the slid node");
                    tool.Command("redoMove");
                }
            }));

            editorChecks.Enqueue(("Slope moves either connected end and Reset keeps the held end", 44, step =>
            {
                if (step == 0)
                {
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.PickNetwork(NodeAt(P(-470, -220), WorkMode.Slope));
                    tool.PickNetwork(NodeAt(P(-260, -220), WorkMode.Slope));
                }
                if (step == 8)
                {
                    tool.Command("slope-end");
                    tool.Command("hold-a");
                    tool.Command("set-rise:2.5");
                }
                if (step == 22 || step == 38)
                {
                    bool holdA = step == 22;
                    var plan = tool.Pending;
                    Need(plan?.Courses.Length == 4 && d.FromEnd != holdA, "Missing adjacent section");
                    var outside = plan.Courses[3].m_Curve;
                    var held = holdA ? plan.Courses[0].m_Curve.a : plan.Courses[2].m_Curve.d;
                    var moved = holdA ? plan.Courses[2].m_Curve.d : plan.Courses[0].m_Curve.a;
                    Need(math.abs(held.y - origin.y) < .01f &&
                        math.abs(moved.y - held.y - (holdA ? 2.5f : -2.5f)) < .01f &&
                        math.distance(moved, holdA ? outside.a : outside.d) < .01f, "Connected end separated");
                    if (!holdA)
                    {
                        var a = d.Pick;
                        var b = d.EndPick;
                        tool.Command("set-grade:3");
                        tool.Command("limit-on");
                        tool.Command("set-limit:2");
                        tool.Command("easeIn+");
                        tool.Command("easeOut-");
                        Need(d.EaseIn == SlopeProfile.DefaultEase + 5 && d.EaseOut == SlopeProfile.DefaultEase - 5,
                            "Wrong easing steps");
                        tool.Command("flipSlope");
                        Need(!d.FromEnd && d.Pick == b && d.EndPick == a && d.EaseIn == SlopeProfile.DefaultEase + 5,
                            "Switch did not keep the held end and its easing together");
                        tool.Command("flipSlope");
                        tool.Command("resetValues");
                        Need(!tool.CanReset && d.Pick == a && d.EndPick == b && !d.HasNodeChoice && !d.LimitHeight,
                            "Reset lost the free-end picks or kept a manual setting");
                        return;
                    }
                    tool.Command("set-grade:3");
                    foreach (bool slide in new[] { false, true })
                    {
                        tool.Command(slide ? "nodes-slide" : "nodes-keep");
                        tool.Command("limit-on");
                        Need(d.LimitActive && d.SlideNodes == slide, "Hold changed interior nodes");
                        tool.Command("limit-off");
                        Need(!d.LimitActive && d.SlideNodes == slide, "Off changed interior nodes");
                    }
                    tool.Command("nodes-keep");
                    tool.Command("hold-b");
                    tool.Command("set-rise:-2.5");
                }
                if (step == 44)
                {
                    // From B to A the outside grades are -2% and +3%.
                    // Equal end heights require a slight fall between the parabolas.
                    var profile = d.Slope;
                    Need(profile?.Shape == SlopeShape.End && d.FromEnd && d.ByHeight && !tool.CanReset &&
                        d.EaseIn == SlopeProfile.DefaultEase && d.EaseOut == SlopeProfile.DefaultEase &&
                        Math.Abs(profile.Start - origin.y) < .01 && Math.Abs(profile.End - origin.y) < .01 &&
                        Math.Abs(profile.GradeAt(0) + 3) < .01 && Math.Abs(profile.GradeAt(profile.Length) - 2) < .01 &&
                        Math.Abs(d.Rise) < .01 && Math.Abs(d.Grade + .125) < .01,
                        $"Reset held B {d.FromEnd}, mode {d.SlopeMode}, rise {d.Rise}, grade {d.Grade}, reset {tool.CanReset}");
                }
            }));

            editorChecks.Enqueue(("Slope matches sloping neighbours with unequal easing and in both selection orders", 54, step =>
            {
                var start = P(-470, -220);
                var end = P(-260, -220);
                if (step == 0 || step == 18)
                {
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.Command("slope-between");
                    tool.PickNetwork(NodeAt(step == 0 ? start : end, WorkMode.Slope));
                    tool.PickNetwork(NodeAt(step == 0 ? end : start, WorkMode.Slope));
                }
                if (step == 6)
                {
                    tool.Command("set-easeIn:10");
                    tool.Command("set-easeOut:35");
                }
                if (step == 14 || step == 33)
                {
                    var profile = tool.Design.Slope;
                    Need(tool.CanBuild && profile != null &&
                        Math.Abs(profile.GradeAt(0) + (step == 14 ? 3 : 2)) < .01 &&
                        Math.Abs(profile.GradeAt(profile.Length) - (step == 14 ? 2 : 3)) < .01,
                        "Did not inherit the adjacent road grades");
                    if (step == 14)
                    {
                        Need(Math.Abs(profile.GradeAt(.05 * profile.Length) - (profile.Grade - 3) / 2) < .01 &&
                            Math.Abs(profile.GradeAt(.825 * profile.Length) - (profile.Grade + 2) / 2) < .01,
                            "Slope did not use both easing percentages");
                        tool.Command("flipSlope");
                        Need(d.EaseIn == 35 && d.EaseOut == 10, "Switch moved the easing away from its end");
                        tool.Command("resetValues");
                        Need(!tool.CanReset && d.SlopeMode == SlopeShape.Between &&
                            d.EaseIn == SlopeProfile.DefaultEase && d.EaseOut == SlopeProfile.DefaultEase,
                            "Reset failed to restore the fixed-end defaults");
                    }
                    else Apply("Ease into sloped roads");
                }
                if (step == 54)
                {
                    double Grade(float3 vector) => 100 * vector.y / math.length(vector.xz);
                    var l = EntityManager.GetComponentData<Curve>(GradeEdge(start, false)).m_Bezier;
                    for (int i = 0; i < 4; ++i)
                    {
                        var r = EntityManager.GetComponentData<Curve>(GradeEdge(l.d, true)).m_Bezier;
                        Need(Math.Abs(Grade(l.d - l.c) - Grade(r.b - r.a)) < .01, "Built slope has a step at " + l.d);
                        l = r;
                    }
                }
            }));

            HighwayPick[] raisedPair = null;
            editorChecks.Enqueue(("Move two selected nodes vertically and undo", 48, step =>
            {
                if (step == 0)
                {
                    tool.Command("move");
                    tool.Command("reset");
                    raisedPair = new[] { NodeAt(Row(1, 0), WorkMode.Move), NodeAt(Row(3, 0), WorkMode.Move) };
                    d.SelectNodes(raisedPair);
                    tool.Command("set-height:2.5");
                }
                if (step == 16) Apply("Raise a pair of nodes");
                if (step == 32 || step == 48)
                {
                    foreach (var pick in raisedPair)
                    {
                        var position = EntityManager.GetComponentData<Node>(pick.Node).m_Position;
                        Need(math.distance(position, pick.Position + new float3(0, step == 32 ? 2.5f : 0, 0)) < .015f,
                            "Wrong pair height " + position + " " + tool.MoveNote);
                    }
                    if (step == 32) tool.Command("undoMove");
                    else Need(tool.CanRedo, "Pair undo did not advance history");
                }
            }));
            editorChecks.Enqueue(("Retain the rest of a drawing and Move selection after a road changes", 6, step =>
            {
                if (step == 0)
                {
                    tool.Command("move");
                    tool.Command("reset");
                    var stale = NodeAt(Row(2, 0), WorkMode.Move);
                    d.SelectNodes(new[] { stale, NodeAt(Row(1, 0), WorkMode.Move), NodeAt(Row(3, 0), WorkMode.Move) });
                    // Invalidate only the saved snapshot. Do not mutate the road.
                    stale.First.Type = Entity.Null;
                    var draft = new DrawSession();
                    var loose = Row(2, 0);
                    var snapped = stale.First.Axis.d;
                    Need(draft.Add(new DrawPoint(snapped, stale.First, true)) &&
                        draft.Add(new DrawPoint(loose + new float3(0, 0, 120))), "Recovery drawing");
                    draft.ReleaseChangedEnds(EntityManager, p => p.y - 12.5f);
                    Need(draft.Count == 2 && draft.First.LostSnap && !draft.First.Attached && !draft.Last.LostSnap &&
                        math.distance(draft.First.At.xz, snapped.xz) < .01f &&
                        Math.Abs(draft.First.Elevation - snapped.y) < .01, "Lost point or height after detach");
                }
                if (step == 6)
                {
                    Need(d.Selection.Length == 2 && d.Pick == d.Selection[0] && d.SelectionCurrent(EntityManager),
                        "A stale member cleared valid nodes");
                    tool.Command("reset");
                }
            }));
            editorChecks.Enqueue(("Escape cancels Move, keeps Draw and leaves the toolbar open", 16, step =>
            {
                if (step == 0)
                {
                    tool.Command("move");
                    tool.Command("reset");
                    tool.PickNetwork(NodeAt(Row(2, 0), WorkMode.Move));
                    tool.PlaceNetwork(Row(2, 0) + new float3(0, 0, 3));
                    Need(d.Placed && tool.HandleCancel(escape: true) && !d.Placed && tool.Active && !tool.ToolbarOnly,
                        "Escape did not discard just the pending move");
                    tool.Command("draw");
                    tool.PlaceDrawPoint(new DrawPoint(Row(2, 0)));
                    tool.Editing = true;
                    try { tool.HandleCancel(escape: true); }
                    finally { tool.Editing = false; }
                    tool.AboutToken = 17;
                    try
                    {
                        tool.HandleCancel(escape: true);
                        tool.PlaceDrawPoint(new DrawPoint(Row(3, 0)));
                        tool.Command("finish");
                        Need(tool.Draft.Review, "About swallowed the Draw action");
                        tool.Command("extend");
                        tool.Command("back");
                        Need(tool.Draft.Review && tool.Draft.Count == 2, "First right-click did not pause Draw");
                        tool.Command("back");
                    }
                    finally { tool.AboutToken = 0; }
                }
                if (step == 4)
                {
                    Need(tool.Active && tool.Drawing && tool.Draft.Count == 1, "Field or dialog Escape reached the map");
                    tool.HandleCancel(escape: true);
                }
                if (step == 9)
                {
                    tool.HandleCancel(escape: true);
                    Need(!tool.Active && tool.ToolbarOnly && tool.Pending == null, "Escape hid the toolbar");
                    tool.Command("draw");
                }
                if (step == 12)
                {
                    Need(tool.Active && tool.Drawing && tool.Draft.Count == 1, "Escape lost the draft");
                    tool.Command("cancel");
                }
                if (step == 16)
                {
                    Need(!tool.Visible, "Explicit toggle did not dismiss the toolbar");
                    tool.Command("open");
                    tool.Command("draw");
                    tool.Command("reset");
                }
            }));
            QueueToolbarChecks();
            QueueRampRetry(Anarchy);
            if (globalAnarchy != null) QueueParallelTrackCheck();
            QueueHoverChecks(Connect);
            QueueSelectionChecks(Connect, Anarchy);
            editorChecks.Enqueue(("Snap to ordinary nodes and drag A and B both ways", 15, step =>
            {
                if (step == 0)
                {
                    Connect();
                    tool.Command("curve");
                    foreach (bool first in new[] { true, false })
                    {
                        int i = first ? 1 : 4, row = first ? 0 : 1;
                        var node = NodeAt(Row(i, row), WorkMode.Move).Node;
                        var hit = Row(i, row) + new float3(0, 0, first ? 2 : -2);
                        Need(HighwayLanes.TryPick(EntityManager, node, hit, out var picked, out _, first, left) &&
                            picked.Transition?.Continuous == true && picked.Transition.Node == node, "Snap to road node");
                        tool.Session.Pick(picked);
                        var drag = tool.TestContactDrag(first);
                        foreach (float shift in new[] { 29f, -29f, 0f, first ? 97f : -97f, 0f })
                        {
                            drag(shift);
                            var chosen = first ? tool.Session.A : tool.Session.B;
                            Need(shift == 0 ? chosen.Transition?.Node == node :
                                chosen.Along && math.abs(chosen.Pose(chosen.NearestLane).X - hit.x - shift) < .2,
                                $"Incorrect station at {(first ? "A" : "B")} after dragging {shift}, " +
                                $"position {chosen.Pose(chosen.NearestLane).X:F2}, expected {hit.x + shift:F2}");
                        }
                    }
                    // Continuous nodes now support automatic lane maths too.
                    // Exercise the unchanged approaches explicitly.
                    tool.Command("keep");
                }
                if (step != 15) return;
                Need(tool.CanBuild && tool.Pending.Start.Existing && tool.Pending.End.Existing &&
                    tool.Pending.Start.After == null && tool.Pending.End.After == null &&
                    tool.Session.KeepA && tool.Session.KeepB, "Existing node join changed a through road");
                Need(!tool.RoutingNote.Contains("unsafe"), "Connect flagged an unrelated turn at the node");
            }));

            void DrawStreet()
            {
                tool.Command("draw");
                tool.Command("reset");
                tool.Command("defaults");
                tool.Command("set-drawRoad:" + PracticeStreet(1, 1).Index);
            }
            editorChecks.Enqueue(("Draw two straights joined by a smooth rising curve", 36, step =>
            {
                var a = P(-658, -760);
                var b = P(-608, -760);
                var c = P(-528, -728);
                var end = P(-478, -728);
                const float rise = 2.5f;
                if (step == 0)
                {
                    DrawStreet();
                    Anarchy(false);
                    tool.PlaceDrawPoint(new DrawPoint(a));
                    tool.PlaceDrawPoint(new DrawPoint(b), line: true);
                    tool.PlaceDrawPoint(new DrawPoint(c));
                    tool.PlaceDrawPoint(new DrawPoint(end), line: true);
                    tool.Command("set-rise:2.5");
                }
                if (step != 15 && step != 36) return;
                bool preview = step == 15;
                var plan = tool.Pending;
                List<Entity> corridor = null;
                if (preview)
                    Need(tool.CanBuild && !tool.NeedsReview && plan?.Drawing?.Junctions.Count == 0 &&
                        plan.Reference.CornerStations.Count == 0, "Mixed drawing lost its smooth joins");
                else
                {
                    Need(tool.Draft.Count == 0, "Mixed drawing was not built");
                    var first = GradeEdge(a, true);
                    var last = GradeEdge(end + new float3(0, rise, 0), false);
                    corridor = RouteProbe.Chain(EntityManager, first, last);
                    Need(PathProbe.Check(World, first, last, out var route, both: true), route);
                }

                // Inspect the actual edges after Apply too. The native preview
                // may subdivide a course, so locate the joins by position.
                float Grade(float3 v) => 100 * v.y / math.length(v.xz);
                int count = preview ? plan.Courses.Length : (corridor.Count + 1) / 2;
                Bezier4x3 CurveAt(int i) => preview ? plan.Courses[i].m_Curve :
                    EntityManager.GetComponentData<Curve>(corridor[2 * i]).m_Bezier;
                bool entry = false, exit = false;
                var previous = CurveAt(0);
                Need(math.distance(previous.a, a) < .05f, "Mixed drawing missed its start");
                for (int i = 0; i < count; ++i)
                {
                    var part = CurveAt(i);
                    if (part.d.x <= b.x + .02f || part.a.x >= c.x - .02f)
                    {
                        float z = part.d.x <= b.x + .02f ? b.z : c.z;
                        Need(math.cmax(math.abs(part.z.abcd - z)) < .02f, "Straight chord bowed on section " + i);
                    }
                    if (i > 0)
                    {
                        var incoming = previous.d - previous.c;
                        var outgoing = part.b - part.a;
                        Need(math.distance(previous.d, part.a) < .02f &&
                            math.dot(math.normalize(incoming.xz), math.normalize(outgoing.xz)) > .99995f &&
                            math.abs(Grade(incoming) - Grade(outgoing)) < .25f,
                            "Direction or grade broke at mixed join " + i);
                        entry |= math.distance(part.a.xz, b.xz) < .02f;
                        exit |= math.distance(part.a.xz, c.xz) < .02f;
                    }
                    previous = part;
                }
                Need(entry && exit && math.distance(previous.d, end + new float3(0, rise, 0)) < .05f,
                    "Mixed drawing missed a control point or the requested rise");
                if (preview) tool.Command("buildDraw");
            }));

            foreach (string shape in new[] { "four-way", "T-end", "T-start at node", "angled four-way" })
            {
                bool oblique = shape == "angled four-way";
                bool cross = oblique || shape == "four-way", reuse = shape == "T-start at node";
                float x = oblique ? 545 : cross ? 155 : reuse ? -10 : 370;
                var junction = P(x, oblique ? 310 : 520);
                var west = oblique ? P(480, 310) : P(cross ? 70 : reuse ? -80 : 290, 520);
                var east = oblique ? P(615, 310) : P(cross ? 240 : reuse ? 45 : 455, 520);
                var begin = oblique ? P(510, 240) : P(x, 450);
                var finish = oblique ? P(585, 390) : P(x, 600);
                editorChecks.Enqueue(("Draw " + shape + " with through and turning routes", 34, step =>
                {
                    if (step == 0)
                    {
                        DrawStreet();
                        Anarchy(oblique);
                        var host = GradeEdge(west, true);
                        Need(tool.TryDrawJunction(host, junction + new float3(reuse ? -1 : 0, 0, 1), out var branch) &&
                            branch.Junction && (branch.Node != Entity.Null) == reuse &&
                            math.distance(branch.At, junction) < .02f, "Branch did not snap to the street");
                        tool.PlaceDrawPoint(reuse ? branch : new DrawPoint(begin));
                        tool.PlaceDrawPoint(reuse || cross ? new DrawPoint(finish) : branch);
                    }
                    if (step == 15)
                    {
                        Need(tool.Draft.Review == (!cross && !reuse) && tool.CanBuild && !tool.NeedsReview &&
                            tool.Pending?.Drawing?.Junctions.Count == 1, "Missing road intersection or unexpected warning");
                        if (cross)
                        {
                            Need(tool.Pending.Courses.Length == 2, "Extra sections around a crossing on level ground");
                            foreach (var course in tool.Pending.Courses)
                                Need(math.distance(course.m_Curve.a, course.m_Curve.d) > 60, "Short stub in the junction");
                        }
                        tool.Command(tool.Draft.Review ? "build" : "buildDraw");
                    }
                    if (step != 34) return;
                    Need(tool.Draft.Count == 0, "Build needed a second press");
                    var a = GradeEdge(west, true);
                    var b = GradeEdge(east, false);
                    var node = EntityManager.GetComponentData<Edge>(a).m_End;
                    Need(node == EntityManager.GetComponentData<Edge>(b).m_Start &&
                        HighwaySection.Degree(EntityManager, node) == (cross ? 4 : 3), "Built incorrect junction");
                    void Path(Entity from, Entity to)
                    {
                        var corridor = new List<Entity> { from, node, to };
                        Need(PathProbe.Check(World, from, to, out var report, both: true, corridor: corridor),
                            "Unroutable junction " + report);
                    }
                    Path(a, b);
                    Path(b, a);
                    foreach (var item in EntityManager.GetBuffer<ConnectedEdge>(node, true))
                    {
                        var arm = item.m_Edge;
                        if (arm == a || arm == b) continue;
                        Path(arm, a);
                        Path(a, arm);
                    }
                }));
            }

            editorChecks.Enqueue(("Draw a terrain-following curve from one street across another", 64, step =>
            {
                // Keep both host streets clear of the junctions reused by Slope and Smooth.
                var west = P(-630, -410);
                var far = P(-476, -512);
                if (step == 0)
                {
                    Connect();
                    Anarchy(true);
                    tool.TestPlan = new RoadPlan(PracticeStreet(1, 1).Prefab, new[]
                    {
                        RoadPlan.Course(NetUtils.StraightCurve(west, P(-550, -410)), Entity.Null, Entity.Null, 0, 1),
                        RoadPlan.Course(NetUtils.StraightCurve(far, P(-476, -434)), Entity.Null, Entity.Null, 0, 1)
                    });
                }
                if (step == 15) Apply("Seed streets for the curved crossing");
                if (step == 30)
                {
                    DrawStreet();
                    Need(tool.TryDrawJunction(GradeEdge(west, true), P(-590, -410), out var branch) &&
                        branch.Junction, "Could not snap to the first street");
                    tool.PlaceDrawPoint(branch);
                    tool.PlaceDrawPoint(new DrawPoint(P(-552, -465)));
                    tool.PlaceDrawPoint(new DrawPoint(P(-415, -441)));
                }
                if (step == 45)
                {
                    Need(tool.Draft.AutoGrade && tool.Draft.Intersections && tool.CanBuild &&
                        tool.Pending?.Drawing?.Junctions.Count == 2, "Curve lost its branch or crossing");
                    tool.Command("buildDraw");
                }
                if (step != 64) return;
                int Degree(float3 start) => HighwaySection.Degree(EntityManager,
                    EntityManager.GetComponentData<Edge>(GradeEdge(start, true)).m_End);
                Need(tool.Draft.Count == 0 && Degree(west) == 3 && Degree(far) == 4,
                    "Expected a T-junction and a four-way crossing from one Build");
            }));

            // These fixtures are also used by Smooth and Slope. Undo the
            // redo as well, so those checks see the original layout.
            editorChecks.Enqueue(("Slide a four-way junction and undo", 48, step =>
            {
                var at = P(155, 520);
                var to = at + new float3(6, 0, 1);
                if (step == 0)
                {
                    Anarchy(false);
                    tool.Command("move");
                    tool.Command("reset");
                    tool.Command("node-slide");
                    tool.PlaceNode(NodeAt(at, WorkMode.Move), NodeAction.Slide, to);
                }
                if (step == 16)
                {
                    Need(tool.CanBuild && tool.Pending?.Moves?.Length == 4 &&
                        math.distance(d.Target, at + new float3(6, 0, 0)) < .05f, "Slide missed the guide or an approach");
                    Apply("Slide the junction");
                }
                if (step == 32 || step == 48)
                {
                    Need(!tool.MoveBusy && NodeAt(step == 32 ? at + new float3(6, 0, 0) : at, WorkMode.Move).BoundaryDegree == 4,
                        "Slide lost an approach");
                    tool.Command(step == 32 ? "undoMove" : "reset");
                }
            }));
            foreach (bool junction in new[] { true, false })
            {
                MoveEdit[] edits = null;
                HighwayPick moveGrip = null;
                editorChecks.Enqueue((junction ? "Move a four-way junction" : "Move a two-to-four lane change", 80, step =>
                {
                    if (step == 0)
                    {
                        Anarchy(false);
                        tool.Command("move");
                        tool.Command("reset");
                        tool.Command("single");
                        moveGrip = NodeAt(junction ? P(155, 520) : P(-440, -315), WorkMode.Move);
                        Need(moveGrip.BoundaryDegree == (junction ? 4 : 2), "Wrong Move grip");
                        tool.PickNetwork(moveGrip);
                        tool.Command("pickHeight");
                        Need(tool.PickingHeight && tool.HeightSource(moveGrip.Node, moveGrip.Position + new float3(0, 5, 0),
                            out var sample) && sample.y == moveGrip.Position.y, "Height picker used the hit instead of the node");
                        tool.Command("back");
                        Need(!tool.PickingHeight && d.Pick == moveGrip && !d.Placed, "Cancelling height pick lost the selection");
                        tool.PlaceNetwork(moveGrip.Position + new float3(0, 0, 3));
                    }
                    if (step == 16)
                    {
                        var plan = tool.Pending;
                        edits = plan?.Moves;
                        Need(tool.CanBuild && edits?.Length == (junction ? 4 : 1) &&
                            plan.Courses.Length == (junction ? 4 : 2), "Missing Move approaches");
                        if (!junction) Need(plan.TypeAt(0) != plan.TypeAt(1), "Changed lane layout");
                        var seen = new HashSet<Entity>();
                        int index = 0;
                        foreach (var part in edits)
                            for (int i = 0; i < part.Source.Count; i++, index++)
                            {
                                var old = part.Run.Sections[i];
                                var c = plan.Courses[index];
                                Need(plan.OriginalAt(index) == old.Id && seen.Add(old.Id) && plan.TypeAt(index) == old.Type &&
                                    c.m_StartPosition.m_Entity == old.Ends.m_Start && c.m_EndPosition.m_Entity == old.Ends.m_End &&
                                    c.m_Curve.a.y == old.Axis.a.y && c.m_Curve.d.y == old.Axis.d.y, "Replaced, duplicated or reversed an approach");
                                Need(math.distance(part.Target.Positions[part.Pivot], d.Target) < .01f, "Grip moved off target");
                                // A surviving boundary can be a direct link to the
                                // actual node, while the grip needs a moved copy.
                                bool atStart = old.Ends.m_Start == moveGrip.Node;
                                Need(plan.Heights.Check(EntityManager, old.Id, old.Ends, index,
                                    atStart ? .5f : 0, atStart ? 1 : .5f) == null &&
                                    plan.Heights.Check(EntityManager, old.Id, old.Ends, index, 0, 1) != null,
                                    "Misclassified an unchanged or moved native node");
                            }
                        Apply("Move a shared grip");
                    }
                    if (step != 32 && step != 48 && step != 64 && step != 80) return;
                    bool movedNow = step == 32 || step == 64;
                    Need(!tool.MoveBusy && d.Selection.Length == 1 && d.Selection[0].Node == moveGrip.Node,
                        "Missing or duplicate grip after Move");
                    foreach (var edit in edits)
                        Need((movedNow ? edit.Target : edit.Source).Read(EntityManager, edit.Pivot) != null,
                            "Move history changed an approach or its road type");
                    tool.Command(step == 80 ? "reset" : movedNow ? "undoMove" : "redoMove");
                }));
            }
            QueueSlopeChecks(Anarchy);
            // Seed the deliberately overlapping fork in the Anarchy test city.
            if (globalAnarchy != null) QueueSlopeForkCheck();
            var south = P(-375, -684);
            var north = P(-375, -396);
            HighwaySection lower = null;
            RoadPlan slope = null;
            bool built = false;
            editorChecks.Enqueue(("Draw overlapping streets, then separate the levels with Slope", 79, step =>
            {
                if (step == 0)
                {
                    DrawStreet();
                    Anarchy(true);
                    tool.Command("intersections-off");
                    lower = HighwaySection.Read(EntityManager, GradeEdge(P(-460, -540), true));
                    tool.PlaceDrawPoint(new DrawPoint(south));
                    tool.PlaceDrawPoint(new DrawPoint(P(-375, -576)));
                    tool.PlaceDrawPoint(new DrawPoint(P(-375, -504)));
                    tool.PlaceDrawPoint(new DrawPoint(north));
                }
                if (step == 15)
                {
                    Need(!tool.Draft.Review && tool.Pending?.Drawing?.Junctions.Count == 0 && !tool.NeedsReview,
                        "The independent streets were joined or required review");
                    Need(tool.CanBuild == tool.NativeAllowed, "Noodle overrode the game's collision result");
                    Mod.Log.Info($"Overlap at grade, game {tool.NativeAllowed}, Anarchy {tool.Anarchy.Enabled}, {tool.BuildStatus}");
                    if (tool.Anarchy.Enabled) Need(tool.CanBuild, "The overlapping streets were blocked");
                    built = tool.CanBuild;
                    if (built) tool.Command("buildDraw");
                    else tool.Command("reset");
                }
                if (!built) return;
                if (step == 35)
                {
                    Need(tool.Draft.Count == 0 && lower.Current(EntityManager), "Build needed a second click or changed the lower street");
                    tool.Command("slope");
                    tool.Command("reset");
                    tool.Command("defaults");
                    void Pick(float3 at, bool start)
                    {
                        var edge = EntityManager.GetComponentData<Edge>(GradeEdge(at, start));
                        var node = start ? edge.m_Start : edge.m_End;
                        Need(HighwayPick.TryPick(EntityManager, node, at, WorkMode.Slope, left,
                            out var pick, out var why), "Cannot pick the overlapping street. " + why);
                        tool.PickNetwork(pick);
                    }
                    Pick(south, true);
                    Pick(north, false);
                }
                if (step == 43)
                {
                    Need(d.Slope != null && d.Chain.Count > 1, "The new road is missing its profile");
                    tool.Command("slope-crest");
                    tool.Command("set-rise:12.5");
                    if (d.Chain?.Count >= 3)
                    {
                        tool.Command("nodes-slide");
                        tool.Command("set-peak:113");
                        tool.Command("set-deck:62");
                    }
                }
                if (step == 55)
                {
                    slope = tool.Pending;
                    Need(tool.CanBuild && !tool.NeedsReview && slope != null && GapBetween(slope, lower.Axis) > 8,
                        $"Could not raise the overlapping street. {tool.RoutingNote} Rise {d.Rise:F2} m, gap {(slope == null ? 0 : GapBetween(slope, lower.Axis)):F2} m");
                    Apply("Lift the new road over the untouched street");
                }
                if (step == 79)
                {
                    var a = GradeEdge(south, true);
                    var b = GradeEdge(north, false);
                    Need(lower.Current(EntityManager), "The original street changed");
                    Need(a != b && PathProbe.Check(World, a, b, out _, both: true) &&
                         PathProbe.Check(World, b, a, out _, both: true), "Raised street is disconnected");
                    Need(HighwaySection.Degree(EntityManager, lower.Ends.m_Start) == 1 &&
                         HighwaySection.Degree(EntityManager, lower.Ends.m_End) == 1,
                        "The crossing created a connection to the lower road");
                    double gap = double.PositiveInfinity;
                    foreach (var course in slope.Courses)
                    {
                        var id = GradeEdge(course.m_Curve.a, true);
                        var ends = EntityManager.GetComponentData<Edge>(id);
                        Need(HighwaySection.Degree(EntityManager, ends.m_Start) == (id == a ? 1 : 2) &&
                            HighwaySection.Degree(EntityManager, ends.m_End) == (id == b ? 1 : 2),
                            "The elevated road acquired an unrequested junction");
                        var curve = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                        gap = Math.Min(gap, ElevationProfile.Centreline(curve).Separation(ElevationProfile.Centreline(lower.Axis)));
                    }
                    Need(Math.Abs(gap - 12.5) < .06, "Built separation " + gap);
                    Mod.Log.Info($"PASS one-click overlap, raise later {gap:F2} m, two-way traffic, lower road unchanged and separate");
                }
            }));
            QueueElevatedChecks(Anarchy);

            // Reuse one physical road so replay has to restore overlapping
            // edits in order, including the full vertical control polygon.
            RunRecord gradeEdit = null, smoothEdit = null;
            MoveEdit moved = null;
            Entity startNode = default, endNode = default, gripNode = default;
            RunRecord adjusted = null;
            editorChecks.Enqueue(("Slope, Move and Smooth share history and restore selections", 164, step =>
            {
                if (step == 0)
                {
                    Anarchy(false);
                    tool.Command("slope");
                    tool.Command("reset");
                    var a = NodeAt(Row(1, 0), WorkMode.Slope);
                    var b = NodeAt(Row(5, 0), WorkMode.Slope);
                    startNode = a.Node;
                    endNode = b.Node;
                    gripNode = NodeAt(Row(3, 0), WorkMode.Move).Node;
                    tool.PickNetwork(a);
                    tool.PickNetwork(b);
                }
                if (step == 6)
                {
                    tool.Command("slope-crest");
                    tool.Command("set-rise:8");
                    tool.Command("nodes-keep");
                }
                if (step == 15)
                {
                    var edit = tool.Pending;
                    Need(tool.CanBuild && edit?.Courses.Length == 4, "Cannot grade the test road");
                    tool.CheckCrestHandles();
                    var c = edit.Courses[0].m_Curve;
                    Need(ConnectTool.SectionGrade(c, false) > 0 && ConnectTool.SectionGrade(c, true) < 0,
                        "Grade did not follow the selection");
                    gradeEdit = new RunRecord(EntityManager, edit);
                    Apply("Raise ground road without changing its type");
                }
                if (step == 28)
                {
                    var run = gradeEdit.Read(EntityManager, true);
                    Need(run != null && tool.CanUndo && !tool.CanRedo, "Slope missing from history");
                    foreach (var edge in run.Sections)
                        Need(math.all(ElevationProfile.Stored(EntityManager, edge.Id) == 0) &&
                            !PreviewGeometry.OpenBridge(EntityManager, edge.Id), "Slope added a structure");
                    tool.Command("move");
                    tool.Command("single");
                    var pos = EntityManager.GetComponentData<Node>(gripNode).m_Position;
                    Need(HighwayPick.TryPick(EntityManager, gripNode, pos, WorkMode.Move, left, out var pick, out _), "Move pick");
                    tool.PickNetwork(pick);
                    tool.PlaceNetwork(pos + new float3(4, 0, 9));
                }
                if (step == 39)
                {
                    moved = tool.Pending?.Move;
                    Need(tool.CanBuild && moved != null, "Could not drag raised node");
                    for (int i = 0; i < moved.Source.Count; ++i)
                        Need(moved.Source.Axes[i].y.Equals(moved.Target.Axes[i].y), "Drag changed the height profile");
                    Apply("Move graded section");
                }
                if (step == 52)
                {
                    Need(moved.Target.Read(EntityManager, moved.Pivot) != null, "Move missing");
                    tool.Command("smooth");
                    tool.PickNetwork(NodeAt(Row(1, 0), WorkMode.Smooth));
                    tool.PickNetwork(NodeAt(Row(5, 0), WorkMode.Smooth));
                    tool.Command("set-bend:3");
                }
                if (step == 64)
                {
                    Need(tool.CanBuild && tool.Pending?.Courses.Length == 4, "Cannot smooth graded section");
                    smoothEdit = new RunRecord(EntityManager, tool.Pending);
                    // Model a switch at which the game finalises the node
                    // centre and handles differently from the proposal.
                    var proposal = tool.Pending;
                    var predicted = (Game.Tools.NetCourse[])proposal.Courses.Clone();
                    predicted[1].m_StartPosition.m_Position.x += 1;
                    predicted[1].m_Curve.b.z += 2;
                    adjusted = new RunRecord(EntityManager, new RoadPlan(proposal.Prefab, predicted,
                        types: proposal.Types, originals: proposal.Originals) { Design = proposal.Design });
                    Apply("Smooth after move");
                }
                if (step == 77)
                {
                    Need(smoothEdit.Read(EntityManager, true) != null, "Smooth missing");
                    Need(adjusted.Read(EntityManager, true) == null, "Unconfirmed geometry should not match");
                    Need(adjusted.Capture(EntityManager, true, (_, __) => { }, out var issue) != null, issue);
                    Need(adjusted.Read(EntityManager, true) != null && adjusted.Read(EntityManager, false) == null,
                        "Native geometry was not recorded independently of the previous shape");
                    // A stricter optional limit must not prevent replay of a
                    // recorded grade, including the steeper original profile.
                    tool.TestRoadLimit = 0;
                    tool.TestLimits = true;
                    tool.Command("slope");
                    tool.Command("undoMove");
                }
                if (step < 91 || (step - 91) % 14 != 0) return;
                int index = (step - 91) / 14;
                bool redo = index >= 3;
                var mode = new[] { WorkMode.Smooth, WorkMode.Move, WorkMode.Slope, WorkMode.Slope, WorkMode.Move, WorkMode.Smooth }[index];
                Need(!tool.MoveBusy && d.Mode == mode, "Wrong tool after replay " + index);
                if (mode == WorkMode.Move)
                    Need(d.Pick?.Node == gripNode && (redo ? moved.Target : moved.Source).Read(EntityManager, moved.Pivot) != null,
                        "Lost move selection or shape");
                else
                    Need(d.Pick?.Node == startNode && d.EndPick?.Node == endNode && d.Chain?.Count == 4 &&
                        (mode == WorkMode.Slope ? gradeEdit : smoothEdit).Read(EntityManager, redo) != null,
                        "Lost route or shape after " + mode);
                Need(tool.CanRedo == (index < 5), "Wrong redo state");
                if (index < 5) tool.Command(index < 2 ? "undoMove" : "redoMove");
                else { tool.TestLimits = false; tool.TestRoadLimit = NoodleSettings.RoadDefault; }
            }));
            MoveEdit inserted = null;
            editorChecks.Enqueue(("Move inserts a grip on a graded ground road and rebinds shared history", 88, step =>
            {
                if (step == 0)
                {
                    var run = smoothEdit.Read(EntityManager, true);
                    Need(run != null, "Missing restored alignment");
                    tool.Command("move");
                    tool.Command("reset");
                    tool.Command("single");
                    var host = run.Sections[1];
                    var pos = Colossal.Mathematics.MathUtils.Position(host.Axis, .45f);
                    Need(HighwayPick.TryPick(EntityManager, host.Id, pos, WorkMode.Move, left, out var pick,
                        out _, snap: false) && pick.Interior, "No interior grip");
                    tool.PickNetwork(pick);
                    tool.PlaceNetwork(pos + new float3(0, 0, 3));
                }
                if (step == 14)
                {
                    inserted = tool.Pending?.Move;
                    Need(tool.CanBuild && inserted?.Added == 2, "Cannot insert the new grip");
                    Apply("Move between raised nodes");
                }
                if (step == 30 || step == 88)
                {
                    var run = inserted.Target.Read(EntityManager, inserted.Pivot);
                    Need(run?.Count == 2 && d.Pick?.Node == run.NodeAt(1), "Inserted node not restored");
                    Need(math.abs(d.Pick.Position.y - inserted.Seed.Origin.y) < .01f, "Inserted node changed height");
                    foreach (var edge in run.Sections) Need(math.all(ElevationProfile.Stored(EntityManager, edge.Id) == 0),
                        "Insert added a wall or bridge");
                    if (step == 30) tool.Command("undoMove");
                }
                if (step == 44)
                {
                    Need(d.Pick?.Interior == true && inserted.Source.Read(EntityManager, inserted.Pivot) != null,
                        "Expected a recreated edge and a point on it");
                    tool.Command("undoMove");
                }
                if (step == 58)
                {
                    Need(d.Mode == WorkMode.Smooth && d.Chain?.Count == 4 && d.Pick?.Node == startNode &&
                        d.EndPick?.Node == endNode, "Earlier Smooth edit held a stale edge");
                    tool.Command("redoMove");
                }
                if (step == 72)
                {
                    Need(d.Mode == WorkMode.Smooth && tool.CanRedo && d.Chain?.Count == 4, "No Smooth redo");
                    tool.Command("redoMove");
                }
            }));
            QueuePathChecks();
            if (globalAnarchy != null)
            {
                QueueMoveBesideFork();
                QueueSmoothForkHistory();
            }
        }
    }
}
