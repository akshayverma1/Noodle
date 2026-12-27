// Isolated stock path fixtures on the disposable interaction map.
using System;
using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private void QueuePathChecks()
        {
            var em = EntityManager;
            HighwayCatalog.Entry path = null;
            HighwayCatalog.Entry cycle = null;
            var tracks = new Dictionary<TrackTypes, HighwayCatalog.Entry>();
            float3 P(float x, float z = 650) => origin + new float3(x, 0, z);
            // West of the Move rows, inside the level practice pad.
            var westA = P(-486, 584);
            var atA = P(-422, 584);
            var eastA = P(-356, 584);
            var westB = P(-352, 660);
            var atB = P(-290, 660);
            var eastB = P(-226, 660);
            var returnA = P(-594, 466);
            var returnB = P(-594, 630);
            var arm = new float3(64, 0, 0);
            void Need(bool valid, string message)
            {
                if (!valid) throw new Exception(message + ". " + tool.BuildStatus + " " + tool.Design.Message);
            }
            void Mode(string name)
            {
                tool.Command(name);
                tool.Command("reset");
                tool.Command("defaults");
            }
            void Pick(float3 at, bool start = false)
            {
                var edge = GradeEdge(at, start);
                Need(HighwayPick.TryPick(em, edge, at, tool.Design.Mode, left, out var pick, out var why) &&
                    pick.First.Path, "Missing path pick " + why);
                tool.PickNetwork(pick);
            }

            editorChecks.Enqueue(("Stock paths are available and route through a shared node", 30, step =>
            {
                if (step == 0)
                {
                    Mode("connect");
                    foreach (var type in tool.Highways.Entries)
                    {
                        if (type.Rail && !type.Custom && type.Back == 0) tracks[type.Track] = type;
                        if (!type.Path || type.Custom) continue;
                        Mod.Log.Info($"Stock path {type.Name}, width {type.Width}");
                        if (type.Back == 0) cycle = type;
                        else if (path == null || type.Name == "Pavement Path") path = type;
                    }
                    Need(path != null, "No stock path in catalog");
                }
                if (step == 3)
                {
                    var courses = new List<NetCourse>();
                    void Line(float3 a, float3 b) => courses.Add(RoadPlan.Course(NetUtils.StraightCurve(a, b),
                        Entity.Null, Entity.Null, 0, 1));
                    Line(P(260), P(328));
                    Line(P(328), P(396));
                    Line(P(396), P(464));
                    Line(P(620), P(688));
                    Line(P(260, 710), P(328, 710));
                    Line(P(260, 738), P(328, 738));
                    var types = courses.ConvertAll(_ => path.Prefab);
                    foreach (var kind in new[] { TrackTypes.Tram, TrackTypes.Train })
                    {
                        int row = kind == TrackTypes.Tram ? 560 : 606;
                        Line(P(500, row), P(660, row));
                        types.Add(tracks[kind].Prefab);
                    }
                    Line(P(505, 484), P(585, 484));
                    types.Add(PracticeStreet(1, 1).Prefab);
                    Line(P(585, 484), P(670, 484));
                    types.Add(PracticeStreet(2, 2).Prefab);
                    var doubleTrack = tool.Highways.TrackVariant(TrackTypes.Train, true, 0);
                    Line(westA, atA);
                    Line(atA, eastA);
                    Line(westB, eastB);
                    // Explicit pick nodes keep the U aligned even if Cities II
                    // subdivides either line while generating the seed.
                    foreach (var at in new[] { returnA, returnB })
                    {
                        Line(at - arm, at);
                        Line(at, at + arm);
                    }
                    while (types.Count < courses.Count) types.Add(doubleTrack.Prefab);
                    tool.TestPlan = new RoadPlan(path.Prefab, courses.ToArray(), types: types.ToArray());
                }
                if (step == 16) Apply("Seed paths");
                if (step != 30) return;
                var first = GradeEdge(P(260), true);
                var node = em.GetComponentData<Edge>(first).m_End;
                Need(Pathway.Through(em, first, node, GradeEdge(P(396), false)), "No shared path route");
            }));

            editorChecks.Enqueue(("Two-way rail crossover from a node to a track interior", 34, step =>
            {
                if (step == 0)
                {
                    Mode("connect");
                    var node = em.GetComponentData<Edge>(GradeEdge(westA, true)).m_End;
                    Need(HighwayLanes.TryPick(em, node, atA, out var start, out _, true, left) &&
                        start.AtJunction && start.Rail, "Missing rail node");
                    Need(HighwayLanes.TryPick(em, GradeEdge(westB, true), atB, out var end, out _, false, left) &&
                        end.Along && end.Rail, "Missing rail interior");
                    // Flip just B to fit a short return after a long approach.
                    // Even when a node must sit inside the preferred track-bed
                    // margin, pass the curve on for native placement checks.
                    foreach (bool anarchy in new[] { false, true })
                    {
                        var trial = new ConnectSession();
                        trial.SetAnarchy(anarchy);
                        trial.Pick(start);
                        trial.Pick(end);
                        trial.Edit("curve");
                        trial.Edit("reverseB");
                        var message = RoadPlan.Prepare(em, World.GetExistingSystemManaged<Game.Simulation.TerrainSystem>(),
                            trial, tool.Highways, out var turn);
                        Need(turn?.Courses.Length > 0 && Core.ConnectSolver.Opposing(turn.Reference.At(0),
                            turn.Reference.At(turn.Reference.Length)), "No rail U for native preview. " + message);
                    }
                    tool.Session.Pick(start);
                    tool.Session.Pick(end);
                    tool.Command("curve");
                    Need(tool.Session.CanReverseA && tool.Session.CanReverseB, "Missing branch controls");
                }
                if (step == 16)
                {
                    var curve = tool.Pending?.Reference;
                    Need(tool.CanBuild && curve != null && curve.Length > math.distance(atA, atB) + 1 &&
                        tool.Pending.BuildType.Back > 0, "No curved two-way switch");
                    for (int i = 1; i < tool.Pending.Courses.Length; ++i)
                    {
                        float z = tool.Pending.Courses[i].m_Curve.a.z;
                        Need(math.min(math.abs(z - atA.z), math.abs(z - atB.z)) >= tool.Pending.BuildType.Width,
                            "An internal node overlaps a through track");
                    }
                    Apply("Two-way train crossover");
                }
                if (step != 34) return;
                var west = GradeEdge(westA, true);
                var east = GradeEdge(eastB, false);
                CheckTrackPaths("Train crossover", RouteProbe.Chain(em, west, east, track: true), true);
                CheckTrackPaths("Through track A", RouteProbe.Chain(em, west, GradeEdge(eastA, false), track: true), true);
                CheckTrackPaths("Through track B", RouteProbe.Chain(em, GradeEdge(westB, true), east, track: true), true);
            }));

            editorChecks.Enqueue(("U-turn between parallel two-way train lines", 49, step =>
            {
                if (step == 0)
                {
                    Mode("connect");
                    foreach (var at in new[] { returnA, returnB })
                    {
                        var node = em.GetComponentData<Edge>(GradeEdge(at, false)).m_End;
                        Need(HighwayLanes.TryPick(em, node, at, out var pick, out var why,
                            tool.Session.A == null, left) && pick.AtJunction && pick.Rail,
                            $"Expected a train junction at {at} on {node}. {why}");
                        tool.Session.Pick(pick);
                    }
                    tool.Command("curve");
                    SetTestAnarchy(true);
                }
                if (step == 16 || step == 31)
                {
                    var curve = tool.Pending?.Reference;
                    double side = step == 16 ? 1 : -1;
                    Need(curve != null && side * (curve.At(.5 * curve.Length).X - returnA.x) > 60 &&
                        Core.ConnectSolver.Opposing(curve.At(0), curve.At(curve.Length)), "Missing U-turn");
                    if (step == 16)
                    {
                        // The east arm can have a short 20 m section on Plains.
                        // Check Anarchy can place this side, then mirror the U
                        // onto the clear west side for the stock routing test.
                        bool ready = tool.CanBuild, enabled = tool.Session.Anarchy;
                        SetTestAnarchy(false);
                        if (enabled)
                        {
                            Need(ready, "No buildable rail U-turn with Anarchy on");
                            Mod.Log.Info("PASS U-turn on parallel tracks is buildable with Anarchy");
                        }
                        tool.Command("reverseA");
                        tool.Command("reverseB");
                        return;
                    }
                    Need(!tool.Session.Anarchy, "Expected a stock rail build");
                    Apply("Mirrored U-turn on double track");
                }
                if (step != 49) return;
                var a = GradeEdge(returnA + arm, false);
                var b = GradeEdge(returnB + arm, false);
                CheckTrackPaths("Train U-turn", RouteProbe.Chain(em, a, b, track: true), true);
                CheckTrackPaths("U through A", RouteProbe.Chain(em, a, GradeEdge(returnA - arm, true), track: true), true);
                CheckTrackPaths("U through B", RouteProbe.Chain(em, b, GradeEdge(returnB - arm, true), track: true), true);
            }));

            editorChecks.Enqueue(("One-way bicycle path directions", 46, step =>
            {
                if (step == 0)
                {
                    Need(cycle != null, "No one-way cycle path in catalog");
                    Mode("draw");
                    tool.Command("set-drawRoad:" + cycle.Index);
                    tool.Command("set-grade:0");
                    tool.PlaceDrawPoint(new DrawPoint(P(495, 708)));
                    tool.PlaceDrawPoint(new DrawPoint(P(650, 708)));
                    tool.Command("finish");
                }
                if (step == 14) Apply("One-way bicycle path");
                if (step == 30)
                {
                    var end = P(650, 708);
                    var edge = GradeEdge(end, false);
                    Need(HighwayLanes.TryPick(em, edge, end, out var pick, out var why, true) && pick.Path,
                        "No outgoing cycle path. " + why);
                    Need(pick.Opposite == 0 && !HighwayLanes.TryPick(em, edge, end, out _, out _, false),
                        "Cycle path accepted reverse travel");
                    var shared = tool.Highways.PathVariant(cycle.Prefab, 0, merge: true);
                    Need(shared?.CycleOnly == true && shared.Back == 1, "No two-way cycle path for a merge");
                    tool.TestRoadLimit = 0;
                    tool.TestLimits = true;
                    Mode("draw");
                    tool.Command("set-drawRoad:" + cycle.Index);
                    tool.Command("set-grade:2");
                    Need(tool.TryDrawEnd(edge, end, out var snap), "No bicycle path end");
                    tool.PlaceDrawPoint(snap);
                    tool.PlaceDrawPoint(new DrawPoint(P(698, 708)));
                    tool.Command("finish");
                }
                if (step == 46)
                {
                    Need(tool.CanBuild && tool.Pending?.BuildType?.Prefab == cycle.Prefab, "Cycle path extension");
                    tool.TestLimits = false;
                    tool.TestRoadLimit = NoodleSettings.RoadDefault;
                    tool.Command("reset");
                }
            }));

            editorChecks.Enqueue(("Path Draw creates a T-junction", 14, step =>
            {
                if (step == 0)
                {
                    Mode("draw");
                    tool.Command("set-drawRoad:" + path.Index);
                    tool.Command("intersections-on");
                    Need(tool.TryDrawJunction(GradeEdge(P(260), true), P(294), out var branch) &&
                        branch.Road.Path, "Draw missed the path surface");
                    tool.PlaceDrawPoint(new DrawPoint(P(294, 604)));
                    tool.PlaceDrawPoint(branch);
                }
                if (step == 14)
                {
                    Need(tool.CanBuild && tool.Pending?.Drawing?.Junctions.Count == 1, "No path junction");
                    tool.Command("reset");
                }
            }));

            editorChecks.Enqueue(("Draw a T at a lane change and pick it with Connect", 32, step =>
            {
                if (step == 0)
                {
                    Mode("draw");
                    tool.Command("set-drawRoad:" + PracticeStreet(1, 1).Index);
                    tool.Command("intersections-on");
                    tool.Command("set-grade:0");
                    var edge = GradeEdge(P(505, 484), true);
                    var node = em.GetComponentData<Edge>(edge).m_End;
                    var position = em.GetComponentData<Node>(node).m_Position;
                    Need(tool.TryDrawJunction(edge, position, out var pick) && pick.Node == node, "Draw missed the lane change");
                    tool.PlaceDrawPoint(pick);
                    tool.PlaceDrawPoint(new DrawPoint(P(585, 534)));
                    tool.Command("finish");
                }
                if (step == 15) Apply("Branch at lane change");
                if (step != 32) return;
                Mode("connect");
                var west = GradeEdge(P(505, 484), true);
                var centre = em.GetComponentData<Edge>(west).m_End;
                var at = em.GetComponentData<Node>(centre).m_Position;
                Need(HighwaySection.Degree(em, centre) == 3 &&
                    HighwayLanes.TryPick(em, centre, at, out var route, out _, true) && route.JunctionNode == centre &&
                    HighwayLanes.TryPick(em, west, at, out var end, out _, false) && end.JunctionNode == centre,
                    "Connect missed the new road junction");
            }));

            foreach (var kind in new[] { TrackTypes.Tram, TrackTypes.Train })
            {
                editorChecks.Enqueue(("Draw branches from a " + kind + " track interior", 16, step =>
                {
                    if (step == 0)
                    {
                        Mode("draw");
                        tool.Command("set-drawRoad:0");
                        tool.Command("intersections-on");
                        tool.Command("set-grade:0");
                        int row = kind == TrackTypes.Tram ? 560 : 606;
                        var host = GradeEdge(P(500, row), true);
                        Need(tool.TryDrawJunction(host, P(552, row), out var branch) &&
                            branch.Road.Track == kind && branch.Node == Entity.Null, "No track interior snap");
                        tool.PlaceDrawPoint(branch);
                        Need(!tool.TryDrawEnd(Entity.Null, P(464), out _) &&
                            !tool.TryDrawJunction(GradeEdge(P(260), true), P(294), out _), "Auto changed network family");
                        tool.PlaceDrawPoint(new DrawPoint(P(664, row + 24)));
                        tool.Command("finish");
                    }
                    if (step == 16)
                    {
                        Need(tool.CanBuild && tool.Pending?.Drawing?.Junctions.Count == 1 &&
                            tool.Pending.BuildType.Track == kind, "Track branch did not route");
                        tool.Command("reset");
                    }
                }));
            }

            foreach (var name in new[] { "draw", "move", "smooth", "slope", "parallel", "split", "divide", "merge", "connect" })
            {
                bool commit = name == "connect";
                bool align = name == "divide" || name == "merge";
                float turn = name == "divide" ? 2 : -2;
                editorChecks.Enqueue(("Path " + name + (commit ? " and apply" : " preview"), commit ? 29 : align ? 28 : 14, step =>
                {
                    if (step == 0)
                    {
                        Mode(name);
                        if (name == "draw")
                        {
                            tool.Command("set-drawRoad:" + path.Index);
                            // The eastern end is outside the level practice
                            // pad. Extend at the same grade as the seed.
                            tool.Command("set-grade:0");
                            Need(tool.TryDrawEnd(Entity.Null, P(464), out var snap) && snap.Road.Path, "Draw missed path end");
                            tool.PlaceDrawPoint(snap);
                            tool.PlaceDrawPoint(new DrawPoint(P(526)));
                            tool.Command("finish");
                        }
                        else if (commit)
                        {
                            Need(HighwayLanes.TryPick(em, GradeEdge(P(464), false), P(464), out var start, out _, true), "Connect A");
                            Need(HighwayLanes.TryPick(em, GradeEdge(P(620), true), P(620), out var end, out _, false), "Connect B");
                            tool.Session.Pick(start);
                            tool.Session.Pick(end);
                            tool.Command("straight");
                        }
                        else if (name == "move")
                        {
                            tool.Command("single");
                            Pick(P(328));
                            tool.PlaceNetwork(P(328, 655));
                        }
                        else if (name == "merge")
                        {
                            Pick(P(328, 710));
                            Pick(P(328, 738));
                        }
                        else if (name == "divide" || name == "split")
                        {
                            Pick(P(464));
                            tool.Command("set-taper:72");
                            tool.Command("set-run:36");
                        }
                        else
                        {
                            Pick(P(260), true);
                            Pick(P(464));
                            if (name == "smooth") tool.Command("set-bend:4");
                            if (name == "parallel") tool.Command("set-gap:10");
                        }
                    }
                    if (step == 5 && name == "slope")
                    {
                        tool.Command("slope-crest");
                        tool.Command("set-rise:2");
                    }
                    if (step == 14 || align && step == 28)
                    {
                        var plan = tool.Pending;
                        Need(tool.CanBuild && plan != null && plan.Courses.Length > 0, "Cannot build path " + name);
                        for (int i = 0; i < plan.Courses.Length; i++)
                            Need(plan.TypeAt(i) == path.Prefab, "Path prefab changed");
                        if (align && step == 14) { tool.TestAlignmentDrag(turn, 1.5f); return; }
                        if (align) tool.CheckAlignmentDrag(turn, 1.5f);
                        if (commit) Apply("Connect paths");
                        else
                        {
                            var design = tool.Design;
                            var start = design.Pick;
                            var end = design.EndPick;
                            bool undo = tool.CanUndo, redo = tool.CanRedo, snap = tool.Snap;
                            Need(tool.CanReset, "Missing reset for path " + name);
                            tool.Command("resetValues");
                            Need(!tool.CanReset && design.Pick == start && design.EndPick == end &&
                                tool.CanUndo == undo && tool.CanRedo == redo && tool.Snap == snap &&
                                (name != "draw" || tool.Draft.Count == 2 && tool.Draft.Review && tool.Draft.AutoGrade &&
                                    tool.Draft.First.Attached && tool.Draft.First.Road.Path) &&
                                (name != "move" || design.Placing && design.Spread && design.Across == 0),
                                "Reset lost the selection, history or defaults for path " + name);
                            tool.Command("reset");
                        }
                    }
                    if (step == 29)
                    {
                        var first = GradeEdge(P(464), true);
                        var approach = GradeEdge(P(464), false);
                        Need(em.GetComponentData<PrefabRef>(first).m_Prefab == path.Prefab &&
                            Pathway.Through(em, approach, em.GetComponentData<Edge>(first).m_Start, first),
                            "No connected path after Apply");
                    }
                }));
            }

            editorChecks.Enqueue(("Connect curves between path interiors and resets the grade on re-pick", 47, step =>
            {
                if (step == 0)
                {
                    Mode("connect");
                    foreach (int row in new[] { 650, 710 })
                    {
                        var edge = GradeEdge(P(260, row), true);
                        Need(HighwayLanes.TryPick(em, edge, P(294, row), out var pick, out var why, row == 650) &&
                            pick.Path && pick.Along, "No path interior. " + why);
                        tool.Session.Pick(pick);
                    }
                    tool.Command("straight");
                }
                if (step == 15)
                {
                    Need(tool.CanBuild && Math.Abs(tool.Pending.Reference.Length - 60) < .1,
                        "Straight missed the direct path connection");
                    var end = tool.Session.B;
                    tool.Command("set-grade:3");
                    tool.Command("curve");
                    Need(!tool.Session.AutoGrade && Math.Abs(tool.Session.Grade - 3) < .001,
                        "Shape change lost the manual grade");
                    tool.Command("back");
                    tool.Session.Pick(end);
                }
                if (step == 30)
                {
                    var plan = tool.Pending;
                    Need(tool.CanBuild && tool.Session.AutoGrade && Math.Abs(tool.Session.Grade) < .01,
                        "The next connection kept a manual grade");
                    Need(Core.ConnectSolver.Opposing(plan.Reference.At(0), plan.Reference.At(plan.Reference.Length)) &&
                        Math.Abs(plan.Reference.At(.5 * plan.Reference.Length).X - P(294).x) > 24 &&
                        Array.Exists(plan.Courses, c => Math.Abs(c.m_Curve.b.x - P(294).x) > 1),
                        "Curve did not turn back across the two paths");
                    Apply("U-turn between path interiors");
                }
                if (step != 47) return;
                foreach (int row in new[] { 650, 710 })
                {
                    var host = GradeEdge(P(260, row), true);
                    var node = em.GetComponentData<Edge>(host).m_End;
                    Need(HighwaySection.Degree(em, node) == 3 && math.distance(em.GetComponentData<Node>(node).m_Position,
                        P(294, row)) < .1f, "Missing new path junction");
                }
            }));

            editorChecks.Enqueue(("Draw uses an existing three-arm junction", 16, step =>
            {
                if (step == 0)
                {
                    Mode("draw");
                    tool.Command("set-drawRoad:0");
                    tool.Command("intersections-on");
                    tool.Command("set-grade:0");
                    var node = em.GetComponentData<Edge>(GradeEdge(P(260), true)).m_End;
                    Need(tool.TryDrawJunction(node, P(294), out var pick) && pick.Node == node, "Missing path junction");
                    tool.PlaceDrawPoint(pick);
                    tool.PlaceDrawPoint(new DrawPoint(P(294, 604)));
                    tool.Command("finish");
                }
                if (step != 16) return;
                Need(tool.CanBuild && tool.Pending?.Drawing?.Junctions.Count == 1, "Cannot extend junction");
                tool.Command("reset");
            }));

            editorChecks.Enqueue(("Connect starts at an existing three-arm junction", 16, step =>
            {
                if (step == 0)
                {
                    Mode("connect");
                    var node = em.GetComponentData<Edge>(GradeEdge(P(260, 710), true)).m_End;
                    Need(HighwayLanes.TryPick(em, node, P(294, 710), out var a, out _, true) &&
                        a.JunctionNode == node, "Missing Connect junction");
                    Need(HighwayLanes.TryPick(em, GradeEdge(P(260, 738), true), P(294, 738), out var b, out _, false),
                        "Missing interior destination");
                    tool.Session.Pick(a);
                    tool.Session.Pick(b);
                    tool.Command("straight");
                }
                if (step != 16) return;
                Need(tool.CanBuild && tool.Pending?.Start?.AtJunction == true, "Cannot connect at a junction");
                tool.Command("reset");
            }));
        }
    }
}
