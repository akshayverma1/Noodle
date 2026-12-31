// Input, preview, commit and routing checks on the same disposable city.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Curve = Game.Net.Curve;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        internal void TestAim(HighwayLanes hover) => Aim(hover);
        // The disposable test map ignores saved preferences.
        internal bool TestCreateRoads { set => autoCreateRoads = value; }
    }

    public sealed partial class MapSmokeTest
    {
        // Use the game's network raycasts, not the identity of a node
        // supplied to the picker. No mouse or camera input is required.
        private void QueueHoverChecks(Action connect)
        {
            var raycasts = World.GetExistingSystemManaged<RaycastSystem>();
            var context = new object();
            var probes = new List<(float3 At, float3 Ray, Entity Node, int Delta, int Before, int After)>();
            bool done = false;
            editorChecks.Enqueue(("Connect hover over continuous highway and street nodes", 13, step =>
            {
                if (step == 0) { connect(); if (!tool.Snap) tool.Command("snap"); }
                if (step == 4)
                {
                    if (tool.Session.A != null || tool.Session.B != null) throw new Exception("Expected fresh Connect");
                    foreach (var (p, before, after) in new[] {
                        (EditorRow(2, 0), 2, 2), (origin + new float3(-560, 0, -315), 1, 1),
                        (origin + new float3(-180, 0, -535), 2, 3), (origin + new float3(15, 0, -652), 3, 2) })
                    {
                        var node = EntityManager.GetComponentData<Edge>(GradeEdge(p, false)).m_End;
                        foreach (var side in new[] { -2f, 2f })
                        foreach (var dx in new[] { -24, -11, -5, -1, 0, 1, 5, 11, 24 })
                        foreach (var ray in new[] { new float3(0, -1, 0), new float3(.6f, -1, -.35f) })
                        {
                            var at = p + new float3(dx, 0, side);
                            probes.Add((at, ray, node, dx, before, after));
                            raycasts.AddInput(context, new RaycastInput
                            {
                                m_Line = new Line3.Segment(at - ray * 120, at + ray * 40),
                                m_TypeMask = TypeMask.Net, m_NetLayerMask = Layer.Road,
                                m_CollisionMask = CollisionMask.OnGround | CollisionMask.Overground
                            });
                        }
                    }
                }
                if (done || step <= 4) return;
                var hits = raycasts.GetResult(context);
                if (hits.Length == 0 && step < 13) return;
                if (hits.Length != probes.Count) throw new Exception($"Received {hits.Length}/{probes.Count} hits");
                int caught = 0, edges = 0, checkedPoints = 0, missed = 0;
                string failure = null;
                for (int i = 0; i < probes.Count; ++i)
                {
                    var sample = probes[i];
                    var raw = hits[i];
                    var target = raw.m_Owner;
                    var hit = raw.m_Hit.m_HitPosition;
                    var eye = sample.At - 120 * sample.Ray;
                    if (EntityManager.HasComponent<Edge>(target)) ++edges;
                    foreach (bool first in new[] { true, false })
                    {
                        ++checkedPoints;
                        bool near = math.abs(sample.Delta) < 20;
                        bool found = tool.TryRoadHover(target, hit, eye, sample.Ray, 3, first, out var road, out var why);
                        int selected = first ? sample.Before : sample.After;
                        int through = first ? sample.After : sample.Before;
                        bool ok = found && (near ? road.Transition?.Node == sample.Node &&
                            road.Count == selected && road.Transition.Through == through &&
                            road.Transition.Shared == (selected <= through) &&
                            road.ChangedLanes == math.max(0, selected - through) &&
                            road.Transition.Exit == first && math.abs((float)road.Pose(road.NearestLane).X -
                                (sample.At.x - sample.Delta)) < .02f : road.Along && road.Transition == null);
                        if (found && first && near)
                        {
                            tool.TestAim(road);
                            ok &= tool.Hint.Contains(sample.Before == sample.After ? "Snapped to node" :
                                $"Snapped to {sample.Before} → {sample.After}") && tool.Session.A == null;
                        }
                        if (!ok)
                        {
                            ++missed;
                            failure ??= $"lanes {sample.Before}->{sample.After} dx {sample.Delta} A {first}, ray {sample.Ray}, " +
                                $"target {target.Index}, expected {sample.Node.Index}, hit {hit}, " +
                                $"node {road?.Transition?.Node.Index}, along {road?.Along}, {why}";
                        }
                        if (ok && near && (!HighwayLanes.TryPick(EntityManager, target, hit, out var fallback, out _, first, left) ||
                            fallback.Transition?.Node != sample.Node)) ++caught;
                    }
                }
                Mod.Log.Info($"Connect hover {checkedPoints} checks from {hits.Length} rays, {edges} edge hits, " +
                    $"{caught} node snaps outside lane-only detection, {missed} missed");
                if (failure != null) throw new Exception(failure);
                // A nearby point stays free when Snap is disabled.
                var probe = probes[2];
                tool.Command("snap");
                try
                {
                    if (!tool.TryRoadHover(hits[2].m_Owner, hits[2].m_Hit.m_HitPosition,
                        probe.At - 120 * probe.Ray, probe.Ray, 3, true, out var free, out _) || free.Transition != null)
                        throw new Exception("Snap off still took the node");
                }
                finally { tool.Command("snap"); }
                done = true;
            }));
        }

        private void QueueSelectionChecks(Action connect, Action<bool> anarchy)
        {
            float3 P(float x, float z) => origin + new float3(x, 0, z);
            var d = tool.Design;
            void Need(bool ok, string message)
            {
                if (!ok) throw new Exception(message + ". " + tool.BuildStatus + " " + d.Message);
            }
            HighwayPick At(float3 p, bool start = false)
            {
                var ends = EntityManager.GetComponentData<Edge>(GradeEdge(p, start));
                var node = start ? ends.m_Start : ends.m_End;
                Need(HighwayPick.TryPick(EntityManager, node, p, d.Mode, left, out var pick, out var why), why);
                return pick;
            }
            foreach (var mode in new[] { "slope", "parallel", "smooth" })
            {
                HighwayPick first = null, initial = null, further = null, elsewhere = null;
                editorChecks.Enqueue((mode + " replaces either endpoint without losing settings", 48, step =>
                {
                    if (step == 0)
                    {
                        anarchy(true);
                        tool.Command(mode);
                        tool.Command("reset");
                        tool.Command("defaults");
                        first = At(EditorRow(1, 0));
                        initial = At(EditorRow(3, 0));
                        further = At(EditorRow(5, 0));
                        elsewhere = At(EditorRow(4, 1));
                        tool.PickNetwork(first);
                        Need(!tool.CanEndRun(first) && !tool.CanEndRun(elsewhere) &&
                            tool.CanEndRun(initial) && tool.CanEndRun(further) &&
                            tool.CanEndRun(At(EditorRow(2, 0))) == (mode != "smooth"), "Wrong highlighted targets");
                        tool.PickNetwork(elsewhere);
                        Need(d.AwaitingEnd && d.Pick == first, "Accepted disconnected B");
                        tool.PickNetwork(initial);
                    }
                    if (step == 7)
                    {
                        Need(d.Chain?.Count == 2, "Initial range");
                        if (mode == "slope")
                        {
                            tool.Command("slope-crest");
                            tool.Command("nodes-slide");
                            tool.Command("set-rise:1");
                        }
                        else tool.Command(mode == "parallel" ? "set-gap:7" : "set-smoothing:70");
                        if (mode == "smooth") tool.Command("set-refit:75");
                    }
                    if (step == 12)
                    {
                        tool.PickNetwork(elsewhere);
                        Need(d.EndPick == initial, "Bad click cleared B");
                        tool.PickNetwork(further);
                    }
                    if (step == 20 || step == 33 || step == 48)
                    {
                        Need(d.Pick == first && d.EndPick == (step == 20 ? further : initial) &&
                            d.Chain?.Count == (step == 20 ? 4 : 2) && d.Path != null, "Wrong range after moving B");
                        Need(mode == "slope" ? d.SlideNodes && d.SlopeMode == Noodle.Core.SlopeShape.Crest :
                            mode == "parallel" ? d.Gap == 7 : d.Smoothing == 70 && d.Refit == 75, "Lost settings");
                        if (step == 20)
                        {
                            if (mode == "slope") tool.Command("set-peak:195");
                            tool.PickNetwork(initial);
                        }
                        else if (mode == "slope") Need(d.PeakMetres <= d.MaxPeak, "Peak outside the shorter route");
                    }
                    if (step == 33)
                    {
                        tool.Command("repickA");
                        Need(tool.Replacing == Repick.A && !tool.CanBuild && !tool.CanEndRun(initial) &&
                            tool.CanEndRun(further) && !tool.CanEndRun(elsewhere), "A did not target nodes from B");
                        tool.PickNetwork(further);
                    }
                    if (step == 40)
                    {
                        Need(tool.Replacing == Repick.None && d.Pick == further && d.EndPick == initial &&
                            d.Chain?.Start == further.Node && d.Chain.End == initial.Node, "Repicking A reversed the run");
                        tool.Command("repickB");
                        tool.Command("back");
                        Need(tool.Replacing == Repick.None && d.EndPick == initial, "Cancelling lost the held pair");
                        tool.Command("repickA");
                        tool.PickNetwork(first);
                        tool.Command("repickB");
                        tool.PickNetwork(further);
                        Need(d.Pick == first && d.EndPick == further, "Repicking B changed A");
                        tool.Command("repickB");
                        tool.PickNetwork(initial);
                    }
                }));
            }

            SlopeRoute prior = null;
            editorChecks.Enqueue(("Editable approach after a fixed edge and Slope draft refresh", 20, step =>
            {
                if (step == 0)
                {
                    tool.Command("slope");
                    tool.Command("reset");
                    var at = EditorRow(2, 0);
                    var node = At(at).Node;
                    var fixedEdge = EntityManager.GetBuffer<ConnectedEdge>(node, true)[0].m_Edge;
                    // On the disposable map, make the first approach read-only
                    // just for this hit test. The other approach is still usable.
                    Need(!EntityManager.HasComponent<Fixed>(fixedEdge), "Already fixed");
                    EntityManager.AddComponent<Fixed>(fixedEdge);
                    try
                    {
                        foreach (var mode in new[] { WorkMode.Smooth, WorkMode.Parallel, WorkMode.Slope })
                            Need(HighwayPick.TryPick(EntityManager, node, at, mode, left, out var pick, out _) &&
                                pick.First.Id != fixedEdge, "Skipped the editable approach for " + mode);
                    }
                    finally { EntityManager.RemoveComponent<Fixed>(fixedEdge); }
                    tool.PickNetwork(At(EditorRow(1, 0)));
                    tool.PickNetwork(At(EditorRow(3, 0)));
                    prior = d.Route;
                }
                if (step == 6) tool.Command("collapse");
                if (step == 12) tool.Command("slope");
                if (step == 20)
                    Need(prior != null && d.Route != prior && d.Chain?.Count == 2 &&
                        tool.CanEndRun(At(EditorRow(5, 0))), "Stale selection after resuming Slope");
            }));

            foreach (bool outside in new[] { true, false })
            {
                RoadPlan built = null;
                HighwayPick a = null, b = null;
                editorChecks.Enqueue(("Parallel " + (outside ? "outside" : "inside") + " a 90 degree corner", 35, step =>
                {
                    if (step == 0)
                    {
                        tool.Command("parallel");
                        tool.Command("reset");
                        tool.Command("defaults");
                        anarchy(false);
                        a = At(P(458, -55), true);
                        b = At(P(546, 33));
                        tool.PickNetwork(a);
                        tool.PickNetwork(b);
                        tool.Command(outside ? "right" : "left");
                        tool.Command("set-gap:8");
                    }
                    if (step == 15)
                    {
                        built = tool.Pending;
                        Need(built != null && built.Courses.Length == (outside ? 3 : 2) &&
                            built.Originals == null && d.Chain.Count == 2, "Wrong corner plan");
                        Apply("Parallel " + (outside ? "outside" : "inside") + " corner");
                    }
                    if (step == 35)
                    {
                        Need(a.Current(EntityManager) && b.Current(EntityManager), "Original changed");
                        Entity begin = GradeEdge(built.Courses[0].m_Curve.a, true);
                        Entity end = GradeEdge(built.Courses[built.Courses.Length - 1].m_Curve.d, false);
                        Need(RouteProbe.Check(EntityManager, begin, end, out var lanes), "Missing lane links " + lanes);
                        Need(PathProbe.Check(World, begin, end, out var path), "Missing route " + path);
                    }
                }));
            }

            // Face both selected carriageways east. Each first section has
            // room to pick its midpoint or snap to the existing through node.
            int zA = left ? -306 : -462, zB = left ? -462 : -306;
            editorChecks.Enqueue(("Seed parallel four-lane highways for Connect", 30, step =>
            {
                if (step == 0)
                {
                    connect();
                    anarchy(true);
                    var a = tool.Highways.Stock(4).Prefab;
                    var b = GalleryFourLaneHighway().Prefab;
                    NetCourse Line(int x, int to, int z) => RoadPlan.Course(NetUtils.StraightCurve(P(x,z), P(to,z)),
                        Entity.Null, Entity.Null, 0, 1);
                    tool.TestPlan = new RoadPlan(a, new[] { Line(425,565,zA), Line(565,615,zA),
                        Line(425,565,zB), Line(565,615,zB) }, types: new[] { a, a, b, b });
                }
                if (step == 16) Apply("Seed Connect highways");
            }));
            void BalancedPair(bool nodes, bool automatic = false)
            {
                connect();
                tool.Command("curve");
                if (automatic) tool.Command("road-0");
                foreach (int z in new[] { zA, zB })
                {
                    var edge = GradeEdge(P(425, z), true);
                    var hit = P(nodes ? 565 : 495, z + (z == -462 ? 6 : -6));
                    Need(HighwayLanes.TryPick(EntityManager, edge, hit, out var pick, out var why, z == zA, left) &&
                        (nodes ? pick.Transition?.Continuous == true : pick.Along), "Connect pick " + why);
                    tool.Session.Pick(pick);
                }
                tool.Command("balance");
                // Keep the four-to-three drop fixture and its undo coverage.
                tool.Command("set-changeA:" + (automatic ? "-2" : "-1"));
            }
            if (RoadBuilderBridge.Loaded)
            {
                float deadline = 0;
                editorChecks.Enqueue(("Connect Auto and Balance supply a 4+2 highway with Road Builder", 16, step =>
                {
                    if (step == 0)
                    {
                        Need(tool.Builder.Available, "Road Builder bridge unavailable");
                        BalancedPair(false, true);
                        Need(tool.Connector == tool.Highways.Stock(2), "Wrong Auto connector");
                        deadline = UnityEngine.Time.realtimeSinceStartup + 8;
                        tool.TestCreateRoads = true;
                    }
                    if (step != 16) return;
                    if (!tool.CanBuild && UnityEngine.Time.realtimeSinceStartup < deadline) { --editorTick; return; }
                    tool.TestCreateRoads = false;
                    var plan = tool.Pending;
                    Need(tool.CanBuild && plan?.Start.After?.Lanes == 2 && plan.End.After?.Lanes == 4 &&
                        plan.End.After.Back == 2, "Missing 4+2 preview. " + tool.RoadBuilderNote);
                    tool.Command("reset");
                }));
                // Keep these three open ends separate from the parallel and
                // intersection fixtures and from the two Connect main roads.
                int sameWay = left ? -120 : -208, otherWay = left ? -208 : -120;
                editorChecks.Enqueue(("Seed two pairs of four-lane approaches for Merge", 30, step =>
                {
                    if (step == 0)
                    {
                        connect();
                        NetCourse Arm(int from, int to, int z) => RoadPlan.Course(NetUtils.StraightCurve(P(from,z), P(to,z)),
                            Entity.Null, Entity.Null, 0, 1);
                        tool.TestPlan = new RoadPlan(tool.Highways.Stock(4).Prefab,
                            new[] { Arm(420,515,sameWay), Arm(420,515,-164), Arm(515,420,otherWay) });
                    }
                    if (step == 16) Apply("Seed Merge approaches");
                }));
                foreach (bool opposing in new[] { false, true })
                {
                    int forward = opposing ? 4 : 8, back = opposing ? 4 : 0;
                    editorChecks.Enqueue(($"Merge Auto supplies {forward}+{back} highway lanes with Road Builder", 18, step =>
                    {
                        if (step == 0)
                        {
                            tool.Command("merge");
                            tool.Command("reset");
                            tool.Command("defaults");
                            tool.TestCreateRoads = true;
                            var a = At(P(515, -164));
                            var b = At(P(515, opposing ? otherWay : sameWay), opposing);
                            tool.PickNetwork(a);
                            tool.PickNetwork(At(P(515, opposing ? sameWay : otherWay), !opposing));
                            tool.Command("repickB");
                            tool.PickNetwork(b);
                            Need(d.Pick == a && d.EndPick == b && tool.Replacing == Repick.None, "Merge lost A");
                            tool.Command("repickA");
                            tool.Command("repickA");
                            Need(d.Pick == a && d.EndPick == b && tool.Replacing == Repick.None, "Merge lost the pair on cancel");
                            tool.Command("set-taper:180");
                            deadline = UnityEngine.Time.realtimeSinceStartup + 8;
                        }
                        if (step != 18) return;
                        if (!tool.CanBuild && UnityEngine.Time.realtimeSinceStartup < deadline) { --editorTick; return; }
                        tool.TestCreateRoads = false;
                        Need(tool.CanBuild && tool.Pending?.BuildType?.Fits(forward, back) == true,
                            "Missing merged highway. " + tool.RoadBuilderNote);
                        tool.Command("reset");
                    }));
                }
            }
            foreach (bool nodes in new[] { true, false })
                editorChecks.Enqueue(("Connect Add before A and Remove before B " + (nodes ? "at nodes" : "between nodes"), 16, step =>
                {
                    if (step == 0)
                    {
                        BalancedPair(nodes);
                        tool.Command("repickA");
                        tool.Command("repickB");
                        Need(tool.Replacing == Repick.B && !tool.CanBuild, "Connect did not switch to replacing B");
                        tool.Command("back");
                        Need(tool.Replacing == Repick.None && tool.Session.B != null, "Connect lost B on cancel");
                        tool.Command("set-changeA:1");
                        tool.Command("set-changeB:-1");
                    }
                    if (step != 16) return;
                    var plan = tool.Pending;
                    Need(tool.CanBuild && plan?.Start.EntryCount == 5 && plan.Start.ExitCount == 4 &&
                        plan.End.EntryCount == 1 && plan.End.ExitCount == 2, "Incorrect upstream counts");
                    foreach (var join in new[] { plan.Start, plan.End })
                    {
                        var incoming = EntityManager.GetComponentData<Curve>(join.ApproachRoad).m_Bezier;
                        Need((incoming.a.x + incoming.d.x) * .5f < join.Position.x &&
                            EntityManager.GetComponentData<PrefabRef>(join.ApproachRoad).m_Prefab == join.After.Prefab,
                            "Wrong side at " + (join.Outgoing ? "A" : "B"));
                    }
                }));
            foreach (bool nodes in new[] { true, false })
            foreach (bool first in new[] { true, false })
                editorChecks.Enqueue(("Connect Flip " + (first ? "A" : "B") + (nodes ? " at nodes" : " between nodes"), 16, step =>
                {
                    if (step == 0)
                    {
                        BalancedPair(nodes);
                        tool.Command(first ? "reverseA" : "reverseB");
                    }
                    if (step != 16) return;
                    var plan = tool.Pending;
                    Need(tool.CanBuild && plan?.Start.After?.Lanes == 3 && plan.End.After?.Lanes == 3 &&
                        (plan.Start.Pose.Tx < 0) == first && (plan.End.Pose.Tx < 0) != first,
                        "Flip should change only the selected curve heading and still allow Build");
                    Need(!tool.RoutingNote.Contains("unsafe"), "Flip flagged an unrelated turn");
                }));
            editorChecks.Enqueue(("Connect balanced S-curve between nodes, undo and redo", 76, step =>
            {
                if (step == 0) BalancedPair(false);
                if (step == 16) Apply("Balanced 4 to 3 and 2 to 3");
                if (step != 36 && step != 56 && step != 76) return;
                bool undone = step == 56;
                Need(!tool.MoveBusy && tool.CanRedo == undone, "Wrong Connect history position");
                foreach (int z in new[] { zA, zB })
                {
                    var edge = GradeEdge(P(425, z), true);
                    var node = EntityManager.GetComponentData<Edge>(edge).m_End;
                    Need(undone ? edge == GradeEdge(P(565, z), false) : HighwaySection.Degree(EntityManager, node) == 3,
                        "Wrong through road after Connect at " + z);
                }
                if (step != 76) tool.Command(undone ? "redoMove" : "undoMove");
            }));

            double exitAngle = 0, entryAngle = 0;
            foreach (bool unrestricted in new[] { true, false })
            {
                HighwayLanes a = null, b = null;
                editorChecks.Enqueue(("Connect 2 to 3 at A and 3 to 2 at B, Anarchy " + unrestricted, 34, step =>
                {
                    if (step == 0)
                    {
                        connect();
                        anarchy(unrestricted);
                        tool.Command("curve");
                        var p = P(-180, -535);
                        var q = P(15, -652);
                        Need(HighwayLanes.TryPick(EntityManager, GradeEdge(p, false), p - new float3(0,0,3),
                            out a, out _, true, left), "Missed A");
                        Need(HighwayLanes.TryPick(EntityManager, GradeEdge(q, true), q + new float3(0,0,3),
                            out b, out _, false, left), "Missed B");
                        tool.Session.Pick(a);
                        tool.Session.Pick(b);
                    }
                    if (step == 16)
                    {
                        var plan = tool.Pending;
                        Mod.Log.Info($"Shared taper angles {tool.Session.AngleA:F1}/{tool.Session.AngleB:F1}, " +
                            $"Anarchy {tool.Anarchy.Enabled}, {tool.BuildStatus}");
                        Need(tool.CanBuild && plan.Start.Existing && plan.End.Existing && tool.Session.KeepA &&
                            tool.Session.KeepB && !plan.Start.Realigned && !plan.End.Realigned &&
                            plan.Start.EntryCount == 2 && plan.Start.ExitCount == 3 &&
                            plan.End.EntryCount == 3 && plan.End.ExitCount == 2, "Shared tapers");
                        if (unrestricted)
                        {
                            exitAngle = tool.Session.AngleA;
                            entryAngle = tool.Session.AngleB;
                        }
                        else
                        {
                            Need(exitAngle > 0 && entryAngle > 0 && exitAngle == tool.Session.AngleA &&
                                entryAngle == tool.Session.AngleB, "Anarchy changed a shared fork");
                            Apply("Shared tapers");
                        }
                    }
                    if (!unrestricted && step == 34)
                    {
                        var entry = GradeEdge(P(-260, -535), true);
                        var exit = GradeEdge(P(95, -652), false);
                        Need(PathProbe.Check(World, entry, exit, out var path), "Connector path " + path);
                        Need(PathProbe.Check(World, entry, GradeEdge(P(-100, -535), false), out _) &&
                            PathProbe.Check(World, GradeEdge(P(-65, -652), true), exit, out _), "Through paths lost");
                    }
                }));
            }
        }

        private void QueueSlopeChecks(Action<bool> anarchy)
        {
            float3 P(float x, float z) => origin + new float3(x, 0, z);
            HighwayPick Pick(float3 at, bool start, WorkMode mode = WorkMode.Slope)
            {
                var road = GradeEdge(at, start);
                var ends = EntityManager.GetComponentData<Edge>(road);
                var id = start ? ends.m_Start : ends.m_End;
                if (!HighwayPick.TryPick(EntityManager, id, at, mode, left, out var pick, out var why))
                    throw new Exception(mode + " pick failed at " + at + " " + why);
                return pick;
            }
            // The straight continuation used to hide the side street. Test
            // the same target set the overlay reads, then hover the near
            // half of the turning leg and confirm the click follows it.
            foreach (var mode in new[] { WorkMode.Smooth, WorkMode.Parallel })
            {
                Entity approach = default, tee = default, last = default, destination = default;
                void Need(bool ok, string why)
                {
                    if (!ok) throw new Exception(mode + " turning selection. " + why + " " + tool.BuildStatus);
                }
                void CheckChain(RoadRun run)
                {
                    Need(run != null && run.Count >= 2 && run.Sections[0].Id == approach &&
                        run.NodeAt(1) == tee && run.Sections[run.Count - 1].Id == last && run.End == destination,
                        "The route did not turn onto the selected arm.");
                }
                editorChecks.Enqueue((mode + " highlights and selects the turning arm of a T-junction", 8, step =>
                {
                    if (step == 0)
                    {
                        anarchy(false);
                        tool.Command(mode == WorkMode.Smooth ? "smooth" : "parallel");
                        tool.Command("reset");
                        tool.Command("defaults");
                        var a = Pick(P(-80, 520), true, mode);
                        var straight = Pick(P(45, 520), false, mode);
                        var turn = Pick(P(-10, 600), false, mode);
                        approach = GradeEdge(P(-80, 520), true);
                        tee = EntityManager.GetComponentData<Edge>(approach).m_End;
                        last = GradeEdge(P(-10, 600), false);
                        destination = turn.Node;
                        Need(HighwaySection.Degree(EntityManager, tee) == 3, "Missing test junction.");
                        tool.PickNetwork(a);
                        var targets = new HashSet<Entity>(tool.Design.Route.Targets(EntityManager));
                        Need(targets.Contains(straight.Node) && targets.Contains(turn.Node) &&
                            targets.Contains(tee) == (mode == WorkMode.Parallel) &&
                            tool.CanEndRun(straight) && tool.CanEndRun(turn) && !tool.CanEndRun(a),
                            "A reachable branch disappeared from the target set.");
                        var c = EntityManager.GetComponentData<Curve>(last).m_Bezier;
                        Need(HighwayPick.TryPick(EntityManager, last, c.a, mode, left, out var near, out _), "No edge pick.");
                        var hover = tool.SlopeEnd(last, near);
                        Need(hover?.Node == destination && hover.FollowEdge && tool.CanEndRun(hover), "Hover missed the turn.");
                        CheckChain(tool.Design.Route.Between(EntityManager, hover));
                        tool.PickNetwork(hover);
                    }
                    if (step != 8) return;
                    CheckChain(tool.Design.Chain);
                    Need(tool.Design.EndPick?.Node == destination, "Click changed the hovered target.");
                    tool.Command("reset");
                }));
            }

            // Preview only. The Slope checks below use these same streets.
            foreach (bool crossing in new[] { false, true })
            {
                editorChecks.Enqueue((crossing ? "Smooth through a four-way" : "Smooth a lane gain in reverse with all alignments", crossing ? 20 : 65, step =>
                {
                    void Need(bool ok, string why)
                    {
                        if (!ok) throw new Exception(why + ". " + tool.BuildStatus);
                    }
                    if (step == 0)
                    {
                        anarchy(false);
                        tool.Command("smooth");
                        tool.Command("reset");
                        tool.Command("defaults");
                        var west = Pick(crossing ? P(70, 520) : P(-620, -315), true, WorkMode.Smooth);
                        var east = Pick(crossing ? P(240, 520) : P(-260, -315), false, WorkMode.Smooth);
                        tool.PickNetwork(crossing ? west : east);
                        var target = crossing ? east : west;
                        Need(tool.CanEndRun(target), "Smooth hid the connected endpoint");
                        tool.PickNetwork(target);
                        tool.Command("set-bend:2");
                    }
                    if (step < 20 || (step - 20) % 15 != 0) return;
                    var chain = tool.Design.Chain;
                    var plan = tool.Pending;
                    int count = crossing ? 2 : 6;
                    int branches = crossing ? 2 : 0;
                    Need(tool.CanBuild && chain?.Count == count && plan?.Courses.Length == count + branches &&
                        (chain.Branches?.Count ?? 0) == branches, "Wrong Smooth preview or missing side arms");
                    if (!crossing)
                    {
                        int index = (step - 20) / 15;
                        Need(chain.MixedWidths && (int)tool.Design.Alignment == index &&
                            plan.TypeAt(0) != plan.TypeAt(count - 1), "Wrong Smooth alignment");
                        var alignment = tool.Design.Alignment;
                        for (int j = 1; j < count; ++j)
                        {
                            var before = plan.Courses[j-1].m_Curve;
                            var after = plan.Courses[j].m_Curve;
                            if (chain.Reverse[j-1]) before = MathUtils.Invert(before);
                            if (chain.Reverse[j]) after = MathUtils.Invert(after);
                            float Guide(int i) => RoadRun.GuideOffset(RoadRun.LaneOffsets(EntityManager, chain.Sections[i],
                                chain.Reverse[i], tool.Highways), alignment);
                            float expected = index == 0 ? RoadRun.Stagger(chain.Axis(j-1), chain.Axis(j)) : Guide(j) - Guide(j-1);
                            Need(math.abs(RoadRun.Stagger(before, after) - expected) < .02f, "Lost " + alignment + " alignment");
                        }
                        if (index < 3) { tool.Command("set-alignment:" + (index + 1)); return; }
                    }
                    for (int i = 0; i < plan.Courses.Length; ++i)
                    {
                        var old = i < count ? chain.Sections[i] : chain.Branches[i - count];
                        var c = plan.Courses[i];
                        Need(plan.TypeAt(i) == old.Type && plan.OriginalAt(i) == old.Id &&
                            c.m_StartPosition.m_Entity == old.Ends.m_Start && c.m_EndPosition.m_Entity == old.Ends.m_End &&
                            c.m_Curve.a.y == old.Axis.a.y && c.m_Curve.d.y == old.Axis.d.y,
                            "Smooth changed prefab, direction, height or attachment");
                        if (i < count) continue;
                        var a = c.m_Curve.a - old.Axis.a;
                        var b = c.m_Curve.d - old.Axis.d;
                        Need(math.max(math.length(a), math.length(b)) > .1f && math.min(math.length(a), math.length(b)) < .001f &&
                            math.distance(c.m_Curve.b - old.Axis.b, a) < .001f && math.distance(c.m_Curve.c - old.Axis.c, b) < .001f,
                            "Smooth moved the far end or rotated the crossing street");
                    }
                    tool.Command("reset");
                }));
            }
            void Check(string name, float3 west, float3 east, int count, int branches, bool reverse, bool slide, bool unrestricted,
                bool highway = false, bool turn = false, bool level = false)
            {
                RoadPlan applied = null;
                RoadRun chain = null;
                var d = tool.Design;
                Entity junction = Entity.Null;
                var turnEdges = new List<Entity>();
                void Need(bool ok, string reason)
                {
                    if (!ok) throw new Exception(name + ": " + reason + " " + tool.BuildStatus);
                }
                editorChecks.Enqueue(("Slope " + name, 44, step =>
                {
                    if (step == 0)
                    {
                        anarchy(unrestricted);
                        tool.Command("slope");
                        tool.Command("reset");
                        tool.Command("defaults");
                        var a = Pick(west, true);
                        var b = Pick(east, false);
                        if (turn)
                        {
                            // Draw may subdivide the leg. Read it back from its
                            // dead end to the known tee, independent of Slope.
                            var approach = GradeEdge(west, true);
                            junction = EntityManager.GetComponentData<Edge>(approach).m_End;
                            var node = b.Node;
                            var road = GradeEdge(east, false);
                            while (node != junction)
                            {
                                Need(!turnEdges.Contains(road), "Cycle in the test leg");
                                turnEdges.Insert(0, road);
                                var ends = EntityManager.GetComponentData<Edge>(road);
                                node = ends.m_Start == node ? ends.m_End : ends.m_Start;
                                if (node == junction) break;
                                Need(HighwaySection.Degree(EntityManager, node) == 2, "Test leg did not meet the tee");
                                var pair = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                                road = pair[pair[0].m_Edge == road ? 1 : 0].m_Edge;
                            }
                            turnEdges.Insert(0, approach);
                            count = turnEdges.Count;
                            Need(HighwaySection.Degree(EntityManager, junction) == 3 &&
                                math.distance(EntityManager.GetComponentData<Node>(junction).m_Position.xz, P(-10,520).xz) < .02f,
                                "Missing original tee");
                        }
                        tool.PickNetwork(reverse ? b : a);
                        var at = reverse ? west : east;
                        var id = GradeEdge(at, reverse);
                        var contact = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                        Need(HighwayPick.TryPick(EntityManager, id, reverse ? contact.d : contact.a,
                            WorkMode.Slope, left, out var near, out _), "Missing hover");
                        var hovered = tool.SlopeEnd(id, near);
                        var ghost = d.Candidate(hovered);
                        var result = ghost.Prepare(EntityManager, World.GetExistingSystemManaged<Game.Simulation.TerrainSystem>(),
                            tool.Highways, out _);
                        Need(hovered.Node == (reverse ? a : b).Node && ghost.Chain?.Count == count,
                            $"Preview ended at {hovered.Node.Index} after {ghost.Chain?.Count}/{count} sections. " + result);
                        if (turn)
                            for (int i = 0; i < count; ++i)
                                Need(ghost.Chain.Sections[i].Id == turnEdges[i], "Preview missed the turning leg");
                        tool.PickNetwork(hovered);
                    }
                    if (step == 8)
                    {
                        Need(d.Chain?.Count == count && d.Slope != null && !d.SlideNodes, "Keep default / profile");
                        if (level) tool.Command("slope-between");
                        else
                        {
                            tool.Command("slope-crest");
                            tool.Command("set-rise:1.25");
                        }
                        if (slide)
                        {
                            tool.Command("nodes-slide");
                            if (!level) tool.Command("set-peak:125");
                        }
                        else tool.Command("nodes-keep");
                    }
                    if (step == 24)
                    {
                        chain = d.Chain;
                        applied = tool.Pending;
                        Need(d.SlideNodes == slide && chain?.Count == count &&
                            (chain.Branches?.Count ?? 0) == branches && applied?.Courses.Length == count + branches,
                            "Unexpected route or branch count");
                        Need(applied.Heights != null && applied.Heights.Nodes.ContainsKey(chain.NodeAt(count / 2)),
                            "Interior node kept its old height");
                        if (branches == 0)
                            Need(applied.TypeAt(0) != applied.TypeAt(count - 1), "Road became a single type");
                        if (turn) Need(applied.Heights.Nodes.ContainsKey(junction), "The tee did not change height");
                        for (int i = 0; i < applied.Courses.Length; ++i)
                        {
                            var old = i < count ? chain.Sections[i] : chain.Branches[i - count];
                            var course = applied.Courses[i];
                            Need(applied.OriginalAt(i) == old.Id && applied.TypeAt(i) == old.Type, "Type or entity changed");
                            var c = course.m_Curve;
                            if (!slide) Need(c.xz.Equals(old.Axis.xz), "Keep changed the horizontal curve");
                            if (i < count) continue;
                            var before = old.Axis;
                            Need(math.abs((c.a.y - before.a.y) - (c.b.y - before.b.y)) < .001f &&
                                math.abs((c.d.y - before.d.y) - (c.c.y - before.c.y)) < .001f &&
                                (c.a.Equals(before.a) && c.b.Equals(before.b) || c.c.Equals(before.c) && c.d.Equals(before.d)),
                                "A branch changed at its far end or lost its tangent");
                        }
                        if (level)
                        {
                            var contact = applied.Heights.Nodes[chain.NodeAt(1)];
                            Need(math.abs(contact.m_Position.y - d.Pick.Position.y) < .02f &&
                                math.distance(contact.m_Position.xz, P(155, 520).xz) < .02f,
                                "Slide moved the intersection sideways or failed to level it");
                        }
                        else if (slide)
                        {
                            var transition = chain.NodeAt(3);
                            var pinned = EntityManager.GetComponentData<Node>(transition).m_Position;
                            Need(math.distance(applied.Heights.Nodes[transition].m_Position.xz, pinned.xz) < .01f &&
                                math.abs(d.Slope.LevelStart - 125) < .001 &&
                                math.distance(applied.Heights.Nodes[chain.NodeAt(2)].m_Position.xz,
                                    EntityManager.GetComponentData<Node>(chain.NodeAt(2)).m_Position.xz) > 3,
                                "Slide moved the boundary or failed to redistribute the ordinary nodes");
                        }
                        Apply(name);
                    }
                    if (step != 44) return;
                    for (int i = 0; i < applied.Courses.Length; ++i)
                    {
                        var id = applied.OriginalAt(i);
                        Need(EntityManager.GetComponentData<PrefabRef>(id).m_Prefab == applied.TypeAt(i) &&
                            JoinPoint.Same(EntityManager.GetComponentData<Curve>(id).m_Bezier, applied.Courses[i].m_Curve),
                            "Applied curve or prefab differs from preview at " + i);
                    }
                    foreach (var item in applied.Heights.Nodes)
                        Need(math.distance(EntityManager.GetComponentData<Node>(item.Key).m_Position,
                            item.Value.m_Position) < .02f, "Applied node moved off its preview");
                    for (int i = 1; i < count; ++i)
                    {
                        var node = chain.NodeAt(i);
                        Need(HighwaySection.Degree(EntityManager, node) == chain.Degrees[i], "Lost side road");
                        var arms = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                        for (int j = 0; j < arms.Length; ++j)
                        for (int k = 0; k < arms.Length; ++k)
                        {
                            Entity from = arms[j].m_Edge, to = arms[k].m_Edge;
                            if (from == to || highway && EntityManager.GetComponentData<Edge>(from).m_End != node) continue;
                            var corridor = new List<Entity> { from, node, to };
                            Need(PathProbe.Check(World, from, to, out var report, both: !highway, corridor: corridor),
                                "Lost route after applying slope " + report);
                        }
                    }
                }));
            }
            Check("3 to 2 highway, reverse selection, Keep", P(-620,-140), P(-260,-140), 6, 0, true, false, false, highway: true);
            Check("two to four lanes, opposing storage, Slide", P(-620,-315), P(-260,-315), 6, 0, false, true, false);
            Check("through a four-way intersection", P(70,520), P(240,520), 2, 2, false, false, false);
            Check("level the same four-way with Fixed ends and Slide", P(70,520), P(240,520), 2, 2, true, true, false, level: true);
            Check("through a T-junction in reverse", P(290,520), P(455,520), 2, 1, true, false, true);
            Check("turn through a T-junction", P(-80,520), P(-10,600), 0, 1, false, false, false, turn: true);
        }
    }
}
