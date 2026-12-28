// Smoke build only. Camera bookmarks and read-only picks on the
// training roads. Nothing in this file can press Build or modify the map.
using System;
using Colossal.Mathematics;
using Game.Net;
using Game.Rendering;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private bool OpenSlide => interactive && Has("Slide") && Has("Ramp") && !Has("Branch") &&
            !Has("Return") && !Has("Mirror") && !Has("Custom");
        private float3 SlideA => PadAt(-325, 350);
        private float3 SlideB => PadAt(-255, 390);

        private void FocusPractice(float x = 0, float z = 0, float zoom = 385, float panelSpace = 0)
        {
            var cameras = World.GetExistingSystemManaged<CameraUpdateSystem>();
            var camera = cameras.gamePlayController;
            if (x == 0 && z == 0)
            {
                if (OpenSlide) { x = -253; z = 235; zoom = 584; panelSpace = .045f; }
                else if (Crossing) zoom = 620;
                else if (loop && Has("Branch")) { zoom = 660; x = 50; z = Has("Mirror") ? 65 : -65; }
                else if (loop && Has("Return")) zoom = 480;
                else if (loop) zoom = 395;
            }
            // The gameplay camera projects its ground pivot below the
            // screen centre. Frame the whole exercise above the toolbar,
            // even after the player has rotated the view.
            float3 aim = PadAt(x, z);
            if (cameras.activeCamera != null)
            {
                var forward = cameras.activeCamera.transform.forward;
                var right = cameras.activeCamera.transform.right;
                aim -= math.normalizesafe(new float3(forward.x, 0, forward.z)) * (.14f * zoom);
                aim -= math.normalizesafe(new float3(right.x, 0, right.z)) * (panelSpace * zoom);
            }
            camera.pivot = aim;
            camera.zoom = zoom;
        }

        private static readonly string[] Bookmarks =
            { "ramp", "balance", "ends", "begins", "loop", "under", "curve", "bridge", "split", "five", "divide", "move", "draw",
                "entry", "entry-mid", "together", "smooth", "merge", "angled", "tangent", "crest", "dip", "bend-exit", "offset",
                "slide", "group", "types", "centre" };
        private int tourCount, tourMoney;
        private string tourFailures = "";
        private void RunPracticeTour()
        {
            int index = (frame - 2000) / 20;
            int step = (frame++ - 2000) % 20;
            if (index == Bookmarks.Length)
            {
                tool.Practice = null;
                tool.TestLimits = tool.ShowTestPreview = false;
                if (tourFailures != "") Mod.Log.Warn("Practice views failed:" + tourFailures);
                if (tourCount != roads.CalculateEntityCount() || tourMoney != Cash)
                    throw new Exception("The practice tour modified the map");
                if (tourFailures == "") Mod.Log.Info($"PASS practice tour, {Bookmarks.Length - 2} buildable examples, 2 camera views, no permanent changes");
                // The launcher still reports a failed primary connection.
                // There is no built road to reload when that was the only build.
                frame = connector == null && !Has("Works") ? 500 : 340;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 5;
                return;
            }
            string name = Bookmarks[index];
            if (step == 0)
            {
                if (index == 0)
                {
                    tourCount = roads.CalculateEntityCount();
                    tourMoney = Cash;
                    tool.TestLimits = true;
                    BeginTourPictures();
                }
                quitAt = UnityEngine.Time.realtimeSinceStartup + 60;
                tool.Command("examples");
                tool.Command("visit-" + name);
                ShowTourView(name);
            }
            if (name == "slide")
            {
                var s = tool.Session;
                if (step == 0)
                {
                    tool.TestLimits = false;
                    tool.Command("fixed");
                }
                if (step == 6 || step == 12)
                {
                    bool moved = s.ShiftA > 1 && s.ShiftB > 1;
                    Mod.Log.Info($"Practice ends, slide {s.Slide}, A {s.ShiftA:F2}, B {s.ShiftB:F2}, {tool.BuildStatus}");
                    if (s.A == null || s.B == null || s.Slide != (step == 12) || moved != s.Slide ||
                        s.Slide && !tool.CanBuild) tourFailures += " road ends";
                    if (step == 12) tool.TestLimits = true;
                    tool.Command("slide");
                }
            }
            if (step == 18)
            {
                SaveTourView(name);
                bool expectPlan = name != "types" && name != "centre";
                bool ok = tool.Active && !tool.Examples && tool.CanBuild == expectPlan &&
                    (tool.Pending != null) == expectPlan;
                if (name == "dip")
                {
                    var slope = tool.Design.Slope;
                    ok &= slope?.Limited == true && tool.Design.SlideNodes &&
                        Math.Abs(slope.Grade + 3) < .001 && Math.Abs(slope.Rise + 3) < .001 &&
                        Math.Abs(slope.LevelEnd - slope.LevelStart - 33.75) < .001;
                }
                if (name == "bend-exit")
                    ok &= tool.Design.Pick?.Second != null && !tool.Design.Entry &&
                        tool.Design.TangentRamp && tool.Design.Gap < 0;
                if (name == "offset") ok &= tool.Design.CopyBeside && tool.Design.FlipCopy;
                if (name == "slide") ok &= tool.Session.Slide && tool.Session.ShiftA > 1 && tool.Session.ShiftB > 1;
                if (name == "group") ok &= tool.Design.Selection.Length == 3;
                if (name == "merge" || name == "angled")
                {
                    // The stock two-lane approaches must stay on their own
                    // side of the two-way stem, regardless of pick order.
                    var d = tool.Design;
                    double side = left ? -1 : 1;
                    ok &= d.FirstOffset * side > 0 && d.SecondOffset * side < 0;
                    Mod.Log.Info($"Merge offsets {name}, LHT {left}, in {d.FirstOffset:F2}, out {d.SecondOffset:F2}");
                }
                if (!ok) { tourFailures += " " + name; TracePreview(); }
                Mod.Log.Info($"Tour {name} {ok}, {tool.BuildStatus} {tool.RoutingNote} {tool.Session.Error}");
            }
        }

        // Exercise the same picker as the player. Hit each side of the
        // taper, the node itself and both visible lane ends.
        private HighwayLanes PickTransition(float3 point, bool exit, bool right, int lanes = 3, int through = 2)
        {
            var wide = AtEnd(point, !exit);
            var narrow = AtEnd(point, exit);
            var ends = EntityManager.GetComponentData<Edge>(wide);
            var node = exit ? ends.m_End : ends.m_Start;
            HighwayLanes PickAt(Entity target, float offset)
            {
                var hit = point + new float3(offset, 0, (right ? -2 : 2) * (lanes - 1));
                if (!HighwayLanes.TryPick(EntityManager, target, hit, out var pick, out string message, exit, left, true) ||
                    pick.Transition?.Node != node || pick.Edge != wide || pick.Transition.Narrow.Id != narrow ||
                    pick.NearestLane != (right ? lanes : 1) || pick.Count != lanes || pick.ChangedLanes != lanes - through)
                    throw new InvalidOperationException($"Snap at {point} on {target.Index} {message} " +
                        $"lane {pick?.NearestLane}, change {pick?.ChangedLanes}, node {pick?.Transition?.Node.Index}");
                return pick;
            }
            PickAt(node, 0);
            PickAt(wide, exit ? -6 : 6);
            var approach = PickAt(narrow, exit ? 6 : -6);
            if (Has("Tour"))
            {
                var grass = point + new float3(0, 0, (right ? -1 : 1) * (lanes * 2 + 3));
                if (!tool.TryNearContact(grass, exit, out var offRoad) || offRoad.Transition?.Node != node ||
                    offRoad.NearestLane != approach.NearestLane)
                    throw new InvalidOperationException("Missed the lane change from just outside the pavement");
                Mod.Log.Info($"PASS snap from grass at a lane change, {lanes} lanes, picked {offRoad.NearestLane}");
            }
            if (HighwayLanes.TryPick(EntityManager, wide, point, out var free, out _, exit, left, false) &&
                free.Transition != null) throw new InvalidOperationException("Snap switch ignored");
            return approach;
        }

        private void VisitExample(string name)
        {
            if (!running || !Requested() || !(interactive && frame == 500 || Has("Tour") && frame >= 2000 ||
                Has("Works") && frame >= 1000)) return;
            var session = tool.Session;
            try
            {
                void Pick(Entity e, float3 point, int lane)
                {
                    bool start = session.A == null;
                    if (!HighwayLanes.TryPick(EntityManager, e, point, out var road, out var message))
                        throw new InvalidOperationException(message);
                    if (lane > road.Count) throw new InvalidOperationException("Lane count changed.");
                    session.Pick(road);
                    if (start ? session.A == null : session.B == null)
                        throw new InvalidOperationException(session.Error);
                    int delta = lane - road.NearestLane;
                    for (int i = 0; i < math.abs(delta); ++i)
                        tool.Command((start ? "a" : "b") + (delta > 0 ? "+" : "-"));
                }
                void Gap(float3 first, float3 last, int lanes, string deck = null)
                {
                    tool.Command("road-" + tool.Highways.Standard[lanes - 1]);
                    if (deck != null)
                    {
                        tool.Command("loop");
                        tool.Command(deck);
                    }
                    Pick(AtEnd(first, false), first, 1);
                    Pick(AtEnd(last, true), last, 1);
                    if (session.A?.FreeNode(EntityManager, true) == Entity.Null ||
                        session.B?.FreeNode(EntityManager, false) == Entity.Null)
                        throw new InvalidOperationException("Already connected.");
                }
                void Select(string mode, float3 point)
                {
                    tool.Command(mode);
                    if (!HighwayPick.TryPick(EntityManager, AtEnd(point, false), point, tool.Design.Mode, left,
                        out var picked, out var message)) throw new InvalidOperationException(message);
                    tool.PickNetwork(picked);
                }
                void Network(string mode, float3 end, bool start, float3? at = null)
                {
                    tool.Command(mode);
                    if (!HighwayPick.TryPick(EntityManager, AtEnd(end, start), at ?? end, tool.Design.Mode, left,
                        out var picked, out string message, tool.Design.Entry)) throw new InvalidOperationException(message);
                    tool.PickNetwork(picked);
                }
                float hand = left ? -1 : 1;
                switch (name)
                {
                    case "ramp":
                    case "balance":
                        FocusPractice(0, 255, 390);
                        tool.Command("road-" + tool.Highways.Standard[0]);
                        var a = AtEnd(PadAt(-195, 220), true);
                        var b = AtEnd(PadAt(195, 290), false);
                        if (a != AtEnd(PadAt(-5, 220), false) || b != AtEnd(PadAt(5, 290), true))
                            throw new InvalidOperationException("Already connected.");
                        Pick(a, PadAt(-100, 226), 1);
                        Pick(b, PadAt(100, 284), 3);
                        tool.Command(name == "balance" ? "balance" : "keep");
                        break;
                    case "ends":
                    case "begins":
                        bool right = name == "begins";
                        FocusPractice(0, right ? -380 : -136, 355);
                        tool.Command("road-0");
                        session.Pick(PickTransition(PadAt(-100, right ? -348 : -168), true, right));
                        session.Pick(PickTransition(PadAt(100, right ? -413 : -104), false, !right));
                        if (session.ConnectorChoice(tool.SourceType(session.A), tool.SourceType(session.B)) != 0 ||
                            tool.Connector?.Lanes != 1 || tool.Connector.Back != 0)
                            throw new InvalidOperationException("Automatic continuation did not choose a one-lane road.");
                        break;
                    case "loop":
                        FocusPractice(465, 168, 468, .026f);
                        Gap(PadAt(355, 245), PadAt(355, 91), 1, "over");
                        break;
                    case "under":
                        FocusPractice(432, 476, 710, .10f);
                        Gap(PadAt(260, 304), PadAt(624, 304), 1, "under");
                        tool.Command("left");
                        break;
                    case "slide":
                        FocusPractice(-253, 235, 584, .045f);
                        Gap(SlideA, SlideB, 1, "over");
                        tool.Command("right");
                        tool.Command("slide");
                        break;
                    case "curve":
                        FocusPractice(0, -258, 405);
                        Gap(PadAt(-95, -228), PadAt(95, -288), 2);
                        break;
                    case "bridge":
                        FocusPractice(0, 442, 415);
                        Gap(PadAt(-100, 442) + new float3(0, 14, 0),
                            PadAt(100, 442) + new float3(0, 14, 0), 2);
                        tool.Command("straight");
                        break;
                    case "split":
                        FocusPractice(-292, left ? -384 : -474, 565);
                        Select("split", PadAt(-355, -427));
                        break;
                    case "five":
                        FocusPractice(-341, -120, 380);
                        Select("split", PadAt(-345, -120));
                        tool.Command("right");
                        tool.Command("set-lanes:1");
                        break;
                    case "divide":
                        FocusPractice(-400, 315, 520);
                        Select("divide", PadAt(-400, 345));
                        break;
                    case "move":
                        FocusPractice(365, -416, 462, .095f);
                        Select("move", PadAt(362, -410));
                        tool.PlaceNetwork(PadAt(380, -382));
                        break;
                    case "draw":
                        FocusPractice(-390, -264, 424, .04f);
                        tool.Command("draw");
                        tool.Command("set-drawRoad:" + tool.Highways.Standard[1]);
                        tool.PlaceDrawPoint(new DrawPoint(PadAt(-542, -294)));
                        tool.PlaceDrawPoint(new DrawPoint(PadAt(-448, -260)));
                        tool.PlaceDrawPoint(new DrawPoint(PadAt(-355, -248)));
                        tool.PlaceDrawPoint(new DrawPoint(PadAt(-272, -264)));
                        tool.Command("finish");
                        break;
                    case "entry":
                        FocusPractice(-562, -120, 385, .045f);
                        Network("split", PadAt(-525, -120), true);
                        tool.Command("right");
                        break;
                    case "entry-mid":
                        FocusPractice(-455, 0, 360);
                        tool.Command("split");
                        tool.Command("entry");
                        Network("split", PadAt(-525, 0), true, PadAt(-425, 0));
                        tool.Command("left");
                        break;
                    case "together":
                        FocusPractice(-32, 570, 404, .05f);
                        Network("move", PadAt(-32, 561), false);
                        // This example must not overwrite the player's global reach.
                        tool.Design.Edit("set-reach:100", tool.Highways);
                        tool.PlaceNetwork(PadAt(-32, 588));
                        break;
                    case "group":
                        FocusPractice(-32, 570, 404, .05f);
                        Network("move", PadAt(-72, 561), false);
                        foreach (var x in new[] { -32, 8 })
                        {
                            var point = PadAt(x, 561);
                            if (!HighwayPick.TryPick(EntityManager, AtEnd(point, false), point,
                                WorkMode.Move, left, out var grip, out var reason)) throw new InvalidOperationException(reason);
                            tool.ToggleMoveNode(grip);
                        }
                        tool.PlaceNetwork(PadAt(8, 580));
                        break;
                    case "smooth":
                    case "crest":
                    case "dip":
                        // The zigzag has a corner at every interior node.
                        // Use the straight neighbour to demonstrate sliding
                        // both ends of a level section between old nodes.
                        bool dip = name == "dip";
                        FocusPractice(-32, dip ? 561 : 654, 420, .035f);
                        string action = name == "smooth" ? "smooth" : "slope";
                        Network(action, PadAt(-192, dip ? 561 : 634), true);
                        Network(action, PadAt(128, dip ? 561 : 674), false);
                        if (action == "slope")
                        {
                            tool.Design.Prepare(EntityManager, World.GetExistingSystemManaged<Game.Simulation.TerrainSystem>(),
                                tool.Highways, out _);
                            tool.Command("slope-crest");
                            if (dip)
                            {
                                tool.Command("set-grade:-3");
                                tool.Command("nodes-slide");
                                tool.Command("limit-on");
                                tool.Command("set-limit:3");
                                tool.Command("set-deck:33.75");
                            }
                            else tool.Command("set-rise:5");
                        }
                        break;
                    case "merge":
                        FocusPractice(-550, 220, 335);
                        Network("merge", PadAt(-600, 220 - 22 * hand), false);
                        Network("merge", PadAt(-600, 220 + 22 * hand), true);
                        tool.Command("set-taper:94");
                        tool.Command("set-run:52");
                        break;
                    case "angled":
                        FocusPractice(328, -570, 400);
                        Network("merge", PadAt(298, -570 + 26 * hand), true);
                        Network("merge", PadAt(282, -570 - 26 * hand), false);
                        break;
                    case "tangent":
                        FocusPractice(425, -105, 552, .065f);
                        Gap(PadAt(406, 6), PadAt(626, -90), 1, "over");
                        break;
                    case "bend-exit":
                        FocusPractice(-404, 542, 312, .059f);
                        // Aim at the join itself, as a raycast would, even
                        // when a long approach has been subdivided by CS2.
                        Network("split", PadAt(-440, 532), false);
                        tool.Command("tangentRamp");
                        break;
                    case "offset":
                        FocusPractice(-518, -351, 410, .04f);
                        Network("parallel", PadAt(-650, -341), true);
                        Network("parallel", PadAt(-385, -344), false);
                        tool.Command("copyOpposite");
                        tool.Command("right");
                        tool.Command("set-gap:4");
                        break;
                    case "types":
                        FocusPractice(-430, 0, 535);
                        break;
                    default:
                        FocusPractice();
                        break;
                }
                Mod.Log.Info("Practice view " + name);
            }
            catch (InvalidOperationException ex)
            {
                tool.Design.Clear();
                session.Reset("This example has changed. Choose another road.");
                Mod.Log.Info($"Practice view {name}: " + ex.Message);
            }
        }
    }
}
