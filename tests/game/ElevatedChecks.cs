// Stock road decks on the disposable interaction map. Exercise the real
// preview and Apply pipeline, then inspect the resulting network and lanes.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private void QueueElevatedChecks(Action<bool> anarchy)
        {
            var em = EntityManager;
            const float height = 12.5f;
            float3 P(float x, float z, float h = height) => origin + new float3(x, h, z);
            var street = PracticeStreet(1, 1);
            var highway = tool.Highways.Stock(2);
            var north = new float3(0, 0, 64);
            var east = new float3(64, 0, 0);
            var hosts = new[] { P(-682, -231), P(-682, 126), P(-682, -62) };
            var ground = P(-714, -215, 0);
            var quay = P(465, -683);
            var divide = P(674, -156);
            var west = P(-145, 128);
            var tunnel = P(-145, 128, -17.5f);
            // Leave space for the stock bridge supports and for a full
            // lane transition on each through road, away from the Draw sites.
            var approach = P(-470, 433);
            var receive = P(-269, 493);
            var span = new float3(148, 0, 0);
            var bend = new Bezier4x3(P(-569, 330, 11), P(-569, 351, 11.5f), P(-566, 372, 12), P(-560, 393));
            var shortA = P(-340, 190);
            var shortB = P(-235, 230);
            // Keep two lanes in line across a drop on the long straight.
            var wideStart = P(-686, -645, 0);
            var laneDrop = P(-586, -645, 0);
            var narrowEnd = P(-486, -641, 0);
            var kinkStart = P(-700, -582, 0);
            var kink = P(-595, -576, 0);
            var kinkEnd = P(-490, -582, 0);
            var design = tool.Design;
            void Need(bool ok, string why)
            {
                if (!ok) throw new Exception(why + ". " + tool.BuildStatus);
            }
            void Mode(string name, bool enabled)
            {
                tool.Command(name);
                tool.Command("reset");
                tool.Command("defaults");
                anarchy(enabled);
                Need(tool.Anarchy.Enabled == (enabled && Has("Anarchy")), "Unexpected Anarchy setting");
            }
            void Deck(Entity id)
            {
                var c = em.GetComponentData<Curve>(id).m_Bezier;
                Need(PreviewGeometry.OpenBridge(em, id) &&
                    math.cmax(math.abs(c.y.abcd - (origin.y + height))) < .035f,
                    $"Wrong bridge height or solid fill on {id} at {c.a}, {c.d}");
            }
            void Route(Entity a, Entity b, bool both = false)
            {
                Need(PathProbe.Check(World, a, b, out var report, both: both), "No lane path " + report);
            }
            void PickRun(float3 position, bool start)
            {
                var id = GradeEdge(position, start);
                Need(HighwayPick.TryPick(em, id, position, design.Mode, left, out var pick, out var reason), reason);
                tool.PickNetwork(pick);
            }
            void Seed()
            {
                var data = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
                var types = new List<Entity>();
                var courses = new List<NetCourse>();
                void Line(float3 a, float3 b, HighwayCatalog.Entry type, float3? logical = null)
                {
                    var course = RoadPlan.Course(NetUtils.StraightCurve(a, b), Entity.Null, Entity.Null, 0, 1);
                    if (logical.HasValue) course.m_StartPosition.m_Position = logical.Value;
                    ElevationProfile.SetOffsets(ref data, ref course, em.GetComponentData<NetGeometryData>(type.Prefab).m_ElevationLimit);
                    courses.Add(course);
                    types.Add(type.Prefab);
                }
                foreach (var a in hosts) Line(a, a + north, highway);
                Line(hosts[2] + north, hosts[2] + north * 2, highway);
                Line(ground, ground + east, highway);
                Line(wideStart, laneDrop, tool.Highways.Stock(4));
                Line(laneDrop + new float3(0, 0, 4), narrowEnd, highway, laneDrop);
                Line(kinkStart, kink, highway);
                Line(kink + new float3(0, 0, 1), kinkEnd, highway, kink);
                Line(divide, divide + north, street);
                Line(west, west + east, street);
                Line(tunnel, tunnel + east, street);
                Line(approach, approach + span, tool.Highways.Stock(3));
                Line(receive, receive + span, tool.Highways.Stock(3));
                var one = tool.Highways.Stock(1);
                Line(shortA - east, shortA, one);
                Line(shortB, shortB + east, one);
                var rising = RoadPlan.Course(bend, Entity.Null, Entity.Null, 0, 1);
                ElevationProfile.SetOffsets(ref data, ref rising, em.GetComponentData<NetGeometryData>(highway.Prefab).m_ElevationLimit);
                courses.Add(rising);
                types.Add(highway.Prefab);
                tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
            }
            HighwaySection lower = null;
            editorChecks.Enqueue(("Stock bridge spans over a separate highway", 34, step =>
            {
                if (step == 0) Mode("connect", false);
                if (step == 3) Seed();
                if (step == 16) Apply("Elevated fixture");
                if (step != 34) return;
                lower = HighwaySection.Read(em, GradeEdge(ground, true));
                Need(lower != null, "Missing highway below");
                foreach (var start in hosts)
                {
                    var id = GradeEdge(start, true);
                    var c = em.GetComponentData<Curve>(id).m_Bezier;
                    var h = em.HasComponent<Elevation>(id) ? em.GetComponentData<Elevation>(id).m_Elevation : default;
                    Mod.Log.Info($"Deck {c.a} to {c.d}, elevation {h}");
                    Deck(id);
                    Need(math.all(h > 0), "Expected a genuine elevated section");
                }
            }));

            editorChecks.Enqueue(("One-sided quay meeting a stock elevated street", 34, step =>
            {
                if (step == 0) Mode("connect", false);
                if (step == 3)
                {
                    // Build two copies of an unmodified street. Give the
                    // first a raised left side and the second an open deck
                    // before GenerateNodes resolves their shared transition.
                    var source = GradeEdge(west, true);
                    var wall = RoadPlan.Course(NetUtils.StraightCurve(quay, quay + east), Entity.Null, Entity.Null, 0, 1);
                    var deck = RoadPlan.Course(NetUtils.StraightCurve(quay + east, quay + 2 * east), Entity.Null, Entity.Null, 0, 1);
                    wall.m_Elevation = new float2(height, 0);
                    deck.m_Elevation = deck.m_EndPosition.m_Elevation = height;
                    tool.TestPlan = new RoadPlan(street.Prefab, new[] { wall, deck })
                        { CopySources = new[] { source, source } };
                }
                if (step == 16) Apply("Quay fixture");
                if (step != 34) return;
                var first = GradeEdge(quay, true);
                var data = em.GetComponentData<Composition>(first).m_Edge;
                var flags = em.GetComponentData<NetCompositionData>(data).m_Flags;
                Need((flags.m_Left & CompositionFlags.Side.Raised) != 0 &&
                    (flags.m_Right & CompositionFlags.Side.Raised) == 0 &&
                    (flags.m_General & CompositionFlags.General.Elevated) == 0,
                    $"Missing one-sided quay {flags.m_General} {flags.m_Left} {flags.m_Right}");
                Deck(GradeEdge(quay + 2 * east, false));
            }));

            foreach (bool seam in new[] { false, true })
            {
                editorChecks.Enqueue((seam ? "Smooth across a one-sided quay and an elevated street" :
                    "Smooth along two elevated spans", 20, step =>
                {
                    var start = seam ? quay : hosts[2];
                    var end = start + 2 * (seam ? east : north);
                    if (step == 0)
                    {
                        Mode("smooth", false);
                        Deck(GradeEdge(end, false));
                        if (!seam) Deck(GradeEdge(start, true));
                        PickRun(start, true);
                        PickRun(end, false);
                        tool.Command("set-bend:2");
                    }
                    if (step != 20) return;
                    Need(tool.CanBuild && tool.Pending?.Courses.Length == 2 &&
                        tool.Pending.OriginalAt(0) == GradeEdge(start, true) &&
                        tool.Pending.OriginalAt(1) == GradeEdge(end, false), "Smooth lost the selected spans");
                    tool.Command("reset");
                }));
            }

            // Use the same stock fixtures for a reversed two-to-four lane
            // copy and a raised deck. Leave both originals for later tests.
            foreach (var (name, start, end, count) in new[]
            {
                ("the two-to-four lane change and alternating storage", P(-620, -315, 0), P(-260, -315, 0), 6),
                ("both elevated spans", hosts[2], hosts[2] + 2 * north, 2),
                ("the physical quay side when traffic is reversed", quay, quay + 2 * east, 2)
            })
            {
                editorChecks.Enqueue(("Parallel keeps " + name, 20, step =>
                {
                    if (step == 0)
                    {
                        Mode("parallel", false);
                        PickRun(start, true);
                        PickRun(end, false);
                        tool.Command("copyOpposite");
                        tool.Command("left");
                        tool.Command("set-gap:8");
                    }
                    if (step != 20) return;
                    var copy = tool.Pending;
                    var run = design.Chain;
                    Need(tool.CanBuild && copy?.CopySources != null && copy.CopyFlipped &&
                        run?.Count == count && copy.Courses.Length == run.Count, "Missing source sections");
                    if (count == 6) Need(copy.TypeAt(0) != copy.TypeAt(5), "Copy lost the lane gain");
                    for (int i = 0; i < run.Count; ++i)
                    {
                        var source = run.Sections[i];
                        var c = copy.Courses[i];
                        Need(copy.TypeAt(i) == source.Type && copy.CopySources[i] == source.Id &&
                            design.CopyReverse[i] != run.Reverse[i] &&
                            math.all(c.m_Elevation == ElevationProfile.Stored(em, source.Id).yx) &&
                            math.all(c.m_StartPosition.m_Elevation == ElevationProfile.Stored(em, source.Ends.m_End).yx) &&
                            math.all(c.m_EndPosition.m_Elevation == ElevationProfile.Stored(em, source.Ends.m_Start).yx),
                            "Copy lost the source type, direction or side elevations at " + i);
                    }
                    tool.Command("reset");
                }));
            }

            foreach (bool change in new[] { false, true })
            {
                editorChecks.Enqueue(("Parallel across a same-width kink with Nodes " + (change ? "Change" : "Keep"), 20, step =>
                {
                    if (step == 0)
                    {
                        Mode("parallel", false);
                        PickRun(kinkStart, true);
                        PickRun(kinkEnd, false);
                        tool.Command(change ? "nodes-slide" : "nodes-keep");
                        tool.Command("copySame");
                        tool.Command("right");
                        tool.Command("set-gap:12.5");
                    }
                    if (step != 20) return;
                    var copy = tool.Pending;
                    Need(tool.CanBuild && copy?.CopySources != null && design.ChangeNodes == change &&
                        design.Chain.Count >= 2 && copy.Courses.Length >= 2, "Missing joined kink preview");
                    for (int i = 1; i < copy.Courses.Length; ++i)
                    {
                        var a = copy.Courses[i - 1];
                        var b = copy.Courses[i];
                        Need(a.m_EndPosition.m_Position.Equals(b.m_StartPosition.m_Position) &&
                            a.m_Curve.d.Equals(b.m_Curve.a), "Separated kink at " + i);
                    }
                    tool.Command("reset");
                }));
            }

            RoadRun original = null;
            int dropIndex = -1;
            RoadPlan staggered = null;
            editorChecks.Enqueue(("Parallel Keep preserves an off-centre four-to-two lane drop", 35, step =>
            {
                if (step == 0)
                {
                    Mode("parallel", false);
                    PickRun(wideStart, true);
                    PickRun(narrowEnd, false);
                    tool.Command("nodes-keep");
                    tool.Command("set-gap:8");
                }
                if (step != 16 && step != 35) return;
                if (step == 16)
                {
                    // Cities can subdivide the seed courses. Compare each copied section
                    // with the actual source, including every intermediate node.
                    original = design.Chain;
                    staggered = tool.Pending;
                    Need(original != null && !design.ChangeNodes && staggered?.Courses.Length == original.Count,
                        $"Parallel changed the section count {original?.Count} to {staggered?.Courses.Length}");
                    dropIndex = original.Sections.FindIndex(s => s.Type == highway.Prefab);
                    Need(dropIndex > 0 && original.Sections[dropIndex-1].Type == tool.Highways.Stock(4).Prefab,
                        "Missing four-to-two lane drop");
                    float offset = RoadRun.Stagger(original.Axis(dropIndex - 1), original.Axis(dropIndex));
                    Mod.Log.Info($"Parallel source has {original.Count} sections and {offset:F3} m stagger at {dropIndex}, " +
                        $"copy has {staggered.Courses.Length} planned and {staggered.NativeCount} native sections");
                    Need(math.abs(math.abs(offset) - 4) < .02f, "Missing source stagger");
                }
                float shift = staggered.Courses[0].m_Curve.a.z - wideStart.z;
                HighwaySection previous = null;
                for (int i = 0; i < original.Count; ++i)
                {
                    var source = original.Sections[i];
                    var c = staggered.Courses[i];
                    var actual = c.m_Curve;
                    if (step == 16)
                    {
                        Need(staggered.TypeAt(i) == source.Type && (i == 0 ||
                            staggered.Courses[i - 1].m_EndPosition.m_Position.Equals(c.m_StartPosition.m_Position)),
                            "Preview lost the road type or shared node at " + i);
                    }
                    else
                    {
                        var copy = HighwaySection.Read(em, GradeEdge(c.m_Curve.a, true));
                        Need(copy != null && copy.Type == source.Type && source.Current(em) &&
                            (i == 0 || previous.Ends.m_End == copy.Ends.m_Start), "Broken lane drop at " + i);
                        if (i == dropIndex) Route(previous.Id, copy.Id);
                        previous = copy;
                        actual = copy.Axis;
                    }
                    Need(math.cmax(math.abs(actual.z.abcd - source.Axis.a.z - shift)) < .02f &&
                        math.abs(actual.a.x - source.Axis.a.x) < .02f && math.abs(actual.d.x - source.Axis.d.x) < .02f,
                        $"Parallel moved a node or bent section {i} at step {step}, " +
                        $"wanted {c.m_Curve.a} to {c.m_Curve.d}, found {actual.a} to {actual.d}");
                }
                if (step == 16) Apply("Parallel across the lane drop");
            }));

            editorChecks.Enqueue(("Add a node on a one-sided quay and undo", 54, step =>
            {
                if (step == 0)
                {
                    Mode("move", false);
                    tool.Command("node-add");
                    var id = GradeEdge(quay, true);
                    World.GetOrCreateSystemManaged<Game.UI.NameSystem>().SetCustomName(
                        em.GetComponentData<Aggregated>(id).m_Aggregate, "Quay Drive");
                    var point = MathUtils.Position(em.GetComponentData<Curve>(id).m_Bezier, .5f);
                    Need(HighwayPick.TryPick(em, id, point, WorkMode.Move, left, out var pick, out _, snap: false) &&
                        pick.Interior, "Missing split position");
                    tool.PlaceNode(pick, NodeAction.Add, point);
                }
                if (step == 18)
                {
                    Need(tool.CanBuild && tool.Pending?.Move?.Added == 2, "Could not split quay");
                    Apply("Add a quay node");
                }
                if (step == 36 || step == 54)
                {
                    var id = GradeEdge(quay, true);
                    Need(World.GetOrCreateSystemManaged<Game.UI.NameSystem>().TryGetCustomName(
                        em.GetComponentData<Aggregated>(id).m_Aggregate, out var label) && label == "Quay Drive",
                        "Lost the custom street name after splitting or restoring the quay");
                    Need(!tool.MoveBusy && math.all(ElevationProfile.Stored(em, id) == new float2(height, 0)),
                        "Quay offsets changed");
                    if (step == 54) Need(tool.CanRedo, "Undo did not restore the original quay section");
                    tool.Command(step == 36 ? "undoMove" : "reset");
                }
            }));
            editorChecks.Enqueue(("Interior Move grip preserves both halves of a one-sided quay", 20, step =>
            {
                if (step == 0)
                {
                    Mode("move", false);
                    tool.Command("single");
                    var id = GradeEdge(quay, true);
                    var point = MathUtils.Position(em.GetComponentData<Curve>(id).m_Bezier, .5f);
                    Need(HighwayPick.TryPick(em, id, point, WorkMode.Move, left, out var pick, out var why) &&
                        pick.Interior, "Could not select the middle of the quay " + why);
                    tool.PickNetwork(pick);
                    tool.PlaceNetwork(point + new float3(0, 0, 2));
                }
                if (step != 20) return;
                var plan = tool.Pending;
                Need(tool.CanBuild && plan?.Move?.Added == 2 && plan.Courses.Length == 2, "Could not move quay grip");
                foreach (var course in plan.Courses)
                    Need(math.all(course.m_Elevation == new float2(height, 0)) &&
                        math.cmax(math.abs(course.m_Curve.y.abcd - quay.y)) < .035f,
                        "Moving the grip changed the quay side or height");
                tool.Command("reset");
            }));

            editorChecks.Enqueue(("Keep a hand-set ramp gap even on a rejected bridge preview", 16, step =>
            {
                if (step == 0)
                {
                    Mode("split", false);
                    var host = GradeEdge(hosts[0], true);
                    Need(HighwayPick.TryPick(em, host, hosts[0] + north * .5f, WorkMode.Split, left,
                        out var pick, out var issue), issue);
                    tool.PickNetwork(pick);
                    tool.Command("ramp-auto");
                    tool.Command("right");
                    tool.Command("set-run:40");
                    tool.Command("set-gap:0.5");
                }
                if (step != 16) return;
                Need(design.Gap == .5 && !design.TryWiderRamp(), "The selected gap was overridden");
                tool.Command("reset");
            }));

            for (int k = 0; k < hosts.Length; k++)
            {
                int index = k;
                bool join = index == 2;
                var start = hosts[k];
                RoadPlan fork = null;
                int branch = 0;
                editorChecks.Enqueue((join ? "Widen at an existing elevated node" :
                    "Split an elevated span for an off-ramp, Anarchy " + (index == 1 && Has("Anarchy") ? "on" : "off"), 35, step =>
                {
                    if (step == 0)
                    {
                        Mode("split", index != 0);
                        var host = GradeEdge(start, true);
                        var target = join ? em.GetComponentData<Edge>(host).m_End : host;
                        var hit = start + north * (join ? 1 : .5f);
                        Need(HighwayPick.TryPick(em, target, hit, WorkMode.Split, left, out var pick, out var issue), issue);
                        Need(join ? pick.Second != null : pick.Interior, "Wrong bridge pick");
                        tool.PickNetwork(pick);
                        tool.Command(join ? "ramp-add" : "ramp-auto");
                        tool.Command("right");
                        tool.Command("set-run:40");
                    }
                    if (step == 16)
                    {
                        fork = tool.Pending;
                        branch = design.SecondPart;
                        Need(design.LaneAction == 1, "Bridge did not gain an exit lane");
                        Need(design.Gap >= .5 && design.Gap <= 2, "The automatic ramp left a wide gap");
                        Mod.Log.Info($"Elevated ramp {index} gap {design.Gap} m");
                        Apply("Elevated ramp " + index);
                    }
                    if (step != 35) return;
                    var a = GradeEdge(fork.Courses[0].m_Curve.a, true);
                    var b = GradeEdge(fork.Courses[branch - 1].m_Curve.d, false);
                    var side = GradeEdge(fork.Courses[fork.Courses.Length - 1].m_Curve.d, false);
                    Deck(a); Deck(b); Deck(side);
                    Need(HighwaySection.Read(em, a).Forward == 3 && HighwaySection.Read(em, b).Forward == 2 &&
                         HighwaySection.Read(em, side).Forward == 1, "Incorrect lane counts");
                    Route(a, b); Route(a, side);
                    Need(lower != null && lower.Current(em), "The highway below the bridge changed");
                }));
            }

            RoadPlan entry = null;
            int rampStart = -1;
            editorChecks.Enqueue(("On-ramp on a curved, rising bridge keeps the through profile", 35, step =>
            {
                if (step == 0)
                {
                    Mode("split", true);
                    var host = GradeEdge(bend.a, true);
                    Need(HighwayPick.TryPick(em, host, MathUtils.Position(bend, .5f), WorkMode.Split, left,
                        out var pick, out var issue, entry: true), issue);
                    tool.PickNetwork(pick);
                    tool.Command("ramp-keep");
                    tool.Command("set-run:40");
                }
                if (step == 16)
                {
                    entry = tool.Pending;
                    rampStart = design.SecondPart;
                    Need(design.Entry && design.LaneAction == 0 && design.Pick.Interior, "Lost the on-ramp");
                    Apply("On-ramp on a curved rising deck");
                }
                if (step != 35) return;
                var a = GradeEdge(bend.a, true);
                var b = GradeEdge(bend.d, false);
                var side = GradeEdge(entry.Courses[rampStart].m_Curve.a, true);
                var u = em.GetComponentData<Curve>(a).m_Bezier;
                var v = em.GetComponentData<Curve>(b).m_Bezier;
                MathUtils.Distance(bend.xz, u.d.xz, out var cut);
                Need(JoinPoint.Same(u, MathUtils.Cut(bend, new float2(0, cut))) &&
                    JoinPoint.Same(v, MathUtils.Cut(bend, new float2(cut, 1))) &&
                    PreviewGeometry.OpenBridge(em, a) && PreviewGeometry.OpenBridge(em, b),
                    "The main road changed shape or lost its bridge");
                Route(a, b); Route(side, b);
            }));

            editorChecks.Enqueue(("An elevated loop can slide along both open approaches", 41, step =>
            {
                if (step == 0)
                {
                    Mode("connect", true);
                    tool.Command("loop");
                    tool.Command("over");
                    tool.Command("slide");
                    tool.Command("road-" + tool.Highways.Stock(1).Index);
                    Need(HighwayLanes.TryPick(em, GradeEdge(shortA, false), shortA, out var a, out var errA), errA);
                    Need(HighwayLanes.TryPick(em, GradeEdge(shortB, true), shortB, out var b, out var errB), errB);
                    tool.Session.Pick(a);
                    tool.Session.Pick(b);
                }
                if (step == 22)
                {
                    Mod.Log.Info($"Elevated loop shifts {tool.Session.ShiftA:F2} m and {tool.Session.ShiftB:F2} m");
                    Need(tool.Session.ShiftA > 1 && tool.Session.ShiftB > 1, "Approaches did not slide");
                    Apply("Slide elevated loop approaches");
                }
                if (step != 41) return;
                var a0 = GradeEdge(shortA - east, true);
                var b0 = GradeEdge(shortB + east, false);
                Deck(a0); Deck(b0);
                Route(a0, b0);
            }));

            RoadPlan divided = null;
            editorChecks.Enqueue(("Divide an elevated street in both directions", 35, step =>
            {
                if (step == 0)
                {
                    Mode("divide", false);
                    var road = GradeEdge(divide, true);
                    Deck(road);
                    Need(HighwayPick.TryPick(em, road, divide + north, WorkMode.Divide, left, out var pick, out var issue), issue);
                    tool.PickNetwork(pick);
                }
                if (step == 16)
                {
                    divided = tool.Pending;
                    Apply("Divide elevated street");
                }
                if (step != 35) return;
                var parent = GradeEdge(divide, true);
                var outgoing = GradeEdge(divided.Courses[0].m_Curve.a, true);
                var incoming = GradeEdge(divided.Courses[divided.Courses.Length - 1].m_Curve.d, false);
                Deck(parent); Deck(outgoing); Deck(incoming);
                Route(parent, outgoing, true); Route(incoming, parent, true);
            }));

            float3 widenedApproach = default;
            editorChecks.Enqueue(("Balanced connector between two bridge decks", 45, step =>
            {
                if (step == 0)
                {
                    Mode("connect", true);
                    tool.Command("curve");
                    tool.Command("road-" + tool.Highways.Stock(1).Index);
                    void Pick(float3 p, bool first)
                    {
                        // The game can subdivide a long deck. Pick inside the
                        // built section so the test actually balances the lanes.
                        var id = GradeEdge(p, true);
                        var curve = em.GetComponentData<Curve>(id).m_Bezier;
                        var hit = MathUtils.Position(curve, .5f) + new float3(0, 0, first ? 6 : -6);
                        Need(HighwayLanes.TryPick(em, id, hit, out var lanes, out var issue, first, left), issue);
                        tool.Session.Pick(lanes);
                        tool.Command(first ? "set-a:1" : "set-b:3");
                    }
                    Pick(approach, true);
                    Pick(receive, false);
                }
                if (step == 23)
                {
                    Need(tool.Session.ChangeA == 1 && tool.Session.ChangeB == 1, "Auto missed the exit or merge lane on the decks");
                    widenedApproach = em.GetComponentData<Curve>(tool.Pending.Start.ApproachRoad).m_Bezier.a;
                    Apply("Balance elevated highway lanes");
                }
                if (step != 45) return;
                var a = GradeEdge(widenedApproach, true);
                var b = GradeEdge(receive, true);
                var endA = em.GetComponentData<Edge>(a).m_End;
                var endB = em.GetComponentData<Edge>(b).m_End;
                Entity Through(Entity node, int count)
                {
                    foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                    {
                        var section = HighwaySection.Read(em, link.m_Edge);
                        if (section?.Forward == count && section.Ends.m_Start == node) return section.Id;
                    }
                    throw new Exception("Missing through road with " + count + " lanes");
                }
                Need(HighwaySection.Read(em, a).Forward == 4 && HighwaySection.Read(em, b).Forward == 3,
                    "Exit lane was not added before A or the approach to B changed");
                var afterA = Through(endA, 3);
                var afterB = Through(endB, 4);
                Deck(a); Deck(b); Deck(afterA); Deck(afterB);
                Route(a, afterA); Route(b, afterB); Route(a, afterB);
            }));

            editorChecks.Enqueue(("Draw joins a deck at its height and passes underneath at ground level", 88, step =>
            {
                var centre = west + east * .5f;
                var basePoint = centre - new float3(0, height, 0);
                if (step == 0)
                {
                    Mode("draw", false);
                    tool.Command("set-drawRoad:" + street.Index);
                    tool.Command("intersections-on");
                    var host = GradeEdge(west, true);
                    Deck(host);
                    Need(tool.TryDrawJunction(host, centre, out _), "Could not start on the deck");
                    tool.PlaceDrawPoint(new DrawPoint(basePoint - north));
                    Need(!tool.TryDrawJunction(host, centre, out _), "Ground route snapped up to a bridge");
                    tool.PlaceDrawPoint(new DrawPoint(basePoint + north));
                }
                if (step == 13)
                {
                    Need(tool.CanBuild && tool.Pending.Drawing.Junctions.Count == 0, "Ground route cut the bridge");
                    tool.Command("reset");
                    tool.Command("set-height:12.5");
                    var host = GradeEdge(west, true);
                    Need(tool.TryDrawJunction(host, centre, out var pick) &&
                         tool.TryDrawJunction(host, basePoint, out _), "Elevated T did not snap at deck level");
                    tool.PlaceDrawPoint(new DrawPoint(basePoint - north));
                    tool.PlaceDrawPoint(pick);
                }
                if (step == 27)
                {
                    Need(tool.CanBuild && tool.Pending.Drawing.Junctions.Count == 1, "Elevated T-junction did not preview");
                    tool.Command("intersections-off");
                    Need(!tool.Draft.Last.Attached && !tool.TryDrawJunction(GradeEdge(west, true), centre, out _),
                        "Disabling intersections kept a T-junction");
                }
                if (step == 40)
                {
                    var path = tool.Draft.Path;
                    Need(path != null && Math.Abs(path.At(path.Length / 2).Z - centre.y) < .05,
                        "Detaching the elevated end lowered the approach");
                    tool.Command("move");
                    tool.Command("draw");
                    Need(!tool.Draft.Intersections, "Switching tools restored intersections");
                    anarchy(true);
                    tool.Command("set-height:12.5");
                    tool.PlaceDrawPoint(new DrawPoint(basePoint - north));
                    tool.PlaceDrawPoint(new DrawPoint(basePoint + north));
                }
                if (step == 54)
                {
                    Need(tool.Draft.Count == 2 && (tool.Pending == null ? !tool.CanBuild : tool.Pending.Drawing.Junctions.Count == 0),
                        "The unchecked option still added a crossing");
                    tool.Command("intersections-on");
                    anarchy(false);
                }
                if (step == 69)
                {
                    Need(tool.Pending?.Drawing?.Junctions.Count == 1, "No elevated intersection");
                    Apply("Four-way elevated intersection");
                }
                if (step != 88) return;
                var a = GradeEdge(west, true);
                var b = GradeEdge(west + east, false);
                Deck(a); Deck(b);
                var node = em.GetComponentData<Edge>(a).m_End;
                Need(HighwaySection.Degree(em, node) == 4, "Missing deck junction");
                Route(a, b, true); Route(b, a, true);
                foreach (var linked in em.GetBuffer<ConnectedEdge>(node, true))
                    if (linked.m_Edge != a && linked.m_Edge != b)
                    {
                        Deck(linked.m_Edge);
                        Route(linked.m_Edge, a, true); Route(a, linked.m_Edge, true);
                    }
            }));

            editorChecks.Enqueue(("Draw over a tunnel, then build T and four-way junctions at tunnel depth", 79, step =>
            {
                var centre = tunnel + east * .5f;
                var groundPoint = centre + new float3(0, 17.5f, 0);
                var host = step <= 29 ? GradeEdge(tunnel, true) : Entity.Null;
                if (step == 0)
                {
                    Mode("draw", false);
                    tool.Command("set-drawRoad:" + street.Index);
                    tool.Command("intersections-on");
                    Need(PreviewGeometry.Tunnel(em, host), "The test street is not a tunnel");
                    tool.PlaceDrawPoint(new DrawPoint(groundPoint - north));
                    tool.PlaceDrawPoint(new DrawPoint(groundPoint + north));
                }
                if (step == 13)
                {
                    Need(tool.Pending?.Drawing.Junctions.Count == 0, "A different level cut the tunnel");
                    tool.Command("reset");
                    tool.Command("set-height:-17.5");
                    Need(tool.Underground, "Missing underground view");
                    if (tool.Snap) tool.Command("snap");
                    Need(tool.TryDrawJunction(host, centre, out var pick) && pick.Junction,
                        "The tunnel did not snap with intersection creation enabled and end snapping off");
                    tool.PlaceDrawPoint(new DrawPoint(groundPoint - north));
                    tool.PlaceDrawPoint(pick);
                }
                if (step == 29)
                {
                    Need(tool.CanBuild && !tool.NeedsReview && tool.Pending.Drawing.Junctions.Count == 1, "Tunnel T preview");
                    tool.Command("intersections-off");
                    Need(!tool.Draft.Last.Attached && !tool.TryDrawJunction(host, centre, out _), "Disabled tunnel T still snapped");
                    tool.Command("reset");
                    tool.Command("set-height:-17.5");
                    tool.PlaceDrawPoint(new DrawPoint(groundPoint - north));
                    tool.PlaceDrawPoint(new DrawPoint(groundPoint + north));
                }
                if (step == 43)
                {
                    Need(tool.Pending?.Drawing?.Junctions.Count == 0, "Disabled tunnel crossing created a junction");
                    tool.Command("intersections-on");
                }
                if (step == 59)
                {
                    Need(tool.CanBuild && tool.Pending.Drawing.Junctions.Count == 1, "Underground intersection was rejected");
                    tool.Command("buildDraw");
                }
                if (step != 79) return;
                var a = GradeEdge(tunnel, true);
                var b = GradeEdge(tunnel + east, false);
                var node = em.GetComponentData<Edge>(a).m_End;
                Need(HighwaySection.Degree(em, node) == 4 && tool.Draft.Count == 0, "No four-way tunnel junction");
                Route(a, b, true);
                Route(b, a, true);
                foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                {
                    Need(PreviewGeometry.Tunnel(em, link.m_Edge), "A branch surfaced at the junction");
                    if (link.m_Edge == a || link.m_Edge == b) continue;
                    Route(a, link.m_Edge, true);
                    Route(link.m_Edge, a, true);
                }
                if (!tool.Snap) tool.Command("snap");
                Mod.Log.Info("PASS at-depth T preview and two-way four-arm tunnel routing, separate surface and deck");
            }));
        }
    }
}
