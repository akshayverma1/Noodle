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
    }

    public sealed partial class MapSmokeTest
    {
        // Use the game's network raycasts, not the identity of a node
        // supplied to the picker. No mouse or camera input is required.
        private void QueueHoverChecks(Action connect)
        {
            var raycasts = World.GetExistingSystemManaged<RaycastSystem>();
            var context = new object();
            var probes = new List<(float3 At, float3 Ray, Entity Node, int Delta, bool Highway)>();
            bool done = false;
            editorChecks.Enqueue(("Connect hover over continuous highway and street nodes", 13, step =>
            {
                if (step == 0) { connect(); if (!tool.Snap) tool.Command("snap"); }
                if (step == 4)
                {
                    if (tool.Session.A != null || tool.Session.B != null) throw new Exception("Expected fresh Connect");
                    foreach (var highway in new[] { true, false })
                    {
                        float3 p = highway ? EditorRow(2, 0) : origin + new float3(-560, 0, -315);
                        var node = EntityManager.GetComponentData<Edge>(GradeEdge(p, false)).m_End;
                        foreach (var side in new[] { -2f, 2f })
                        foreach (var dx in new[] { -24, -11, -5, -1, 0, 1, 5, 11, 24 })
                        foreach (var ray in new[] { new float3(0, -1, 0), new float3(.6f, -1, -.35f) })
                        {
                            var at = p + new float3(dx, 0, side);
                            probes.Add((at, ray, node, dx, highway));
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
                        bool ok = found && (near ? road.Transition?.Node == sample.Node && road.Transition.Continuous &&
                            road.Transition.Exit == first && math.abs((float)road.Pose(road.NearestLane).X -
                                (sample.At.x - sample.Delta)) < .02f : road.Along && road.Transition == null);
                        if (found && first && near)
                        {
                            tool.TestAim(road);
                            ok &= tool.Hint.Contains("Snapped to node") && tool.Session.A == null;
                        }
                        if (!ok)
                        {
                            ++missed;
                            failure ??= $"highway {sample.Highway} dx {sample.Delta} A {first}, ray {sample.Ray}, " +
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

        private void QueueSlopeChecks(Action<bool> anarchy)
        {
            float3 P(float x, float z) => origin + new float3(x, 0, z);
            HighwayPick Pick(float3 at, bool start)
            {
                var road = GradeEdge(at, start);
                var ends = EntityManager.GetComponentData<Edge>(road);
                var id = start ? ends.m_Start : ends.m_End;
                if (!HighwayPick.TryPick(EntityManager, id, at, WorkMode.Slope, left, out var pick, out var why))
                    throw new Exception("Slope pick failed at " + at + " " + why);
                return pick;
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
