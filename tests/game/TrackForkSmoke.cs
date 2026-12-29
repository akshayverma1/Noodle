// Each row has a divide/merge pair and two switches. Verify the
// resulting routes with the independent, live track pathfinder.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using NetGeometryData = Game.Prefabs.NetGeometryData;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private int forkFailures;
        private bool skipFork, skipMerge, entryTowardStart;
        private float3 outbound, inbound, branchEnd, mainEnd;

        private HighwayPick ForkEnd(Entity id, Entity node)
        {
            var em = EntityManager;
            var ends = em.GetComponentData<Edge>(id);
            var far = ends.m_Start == node ? ends.m_End : ends.m_Start;
            if (!HighwayPick.TryPick(em, id, em.GetComponentData<Node>(far).m_Position, WorkMode.Smooth,
                left, out var pick, out var why)) throw new Exception(why);
            return pick;
        }

        private void QueueMoveBesideFork()
        {
            var em = EntityManager;
            Entity sibling = Entity.Null;
            Bezier4x3 original = default;
            EdgeGeometry surface = default;
            float2 offset = default;
            editorChecks.Enqueue(("Move the first ramp node sideways without lifting the through road", 48, step =>
            {
                if (step == 0)
                {
                    SetTestAnarchy(true);
                    tool.Command("move");
                    tool.Command("reset");
                    tool.Command("single");
                    sibling = rampJoin.Second.Id;
                    original = em.GetComponentData<Curve>(sibling).m_Bezier;
                    surface = em.GetComponentData<EdgeGeometry>(sibling);
                    offset = ElevationProfile.Stored(em, sibling);
                    Entity grip = Entity.Null;
                    foreach (var link in em.GetBuffer<ConnectedEdge>(rampJoin.Node, true))
                    {
                        if (link.m_Edge == sibling || link.m_Edge == rampJoin.First.Id) continue;
                        var edge = em.GetComponentData<Edge>(link.m_Edge);
                        grip = edge.m_Start == rampJoin.Node ? edge.m_End : edge.m_Start;
                    }
                    var at = em.GetComponentData<Node>(grip).m_Position;
                    if (!HighwayPick.TryPick(em, grip, at, WorkMode.Move, left, out var pick, out var reason))
                        throw new Exception(reason);
                    MathUtils.Distance(original.xz, at.xz, out float t);
                    var away = math.normalize(at.xz - MathUtils.Position(original.xz, t));
                    tool.PickNetwork(pick);
                    tool.PlaceNetwork(at + new float3(away.x, 0, away.y) * 6f);
                }
                if (step == 16)
                {
                    if (tool.Pending?.Move == null || !tool.CanBuild) throw new Exception(tool.BuildStatus);
                    for (int i = 0; i < tool.Pending.Courses.Length; ++i)
                        if (tool.Pending.OriginalAt(i) == sibling) throw new Exception("Move selected the other arm");
                    Apply("Move away from the through road");
                }
                if (step != 32 && step != 48) return;
                var current = em.GetComponentData<Curve>(sibling).m_Bezier;
                if (math.cmax(math.abs(current.y.abcd - original.y.abcd)) > .001f ||
                    !ElevationProfile.Stored(em, sibling).Equals(offset))
                    throw new Exception("Sideways drag changed the neighbouring road's height");
                var geometry = em.GetComponentData<EdgeGeometry>(sibling);
                // The cut can move along a flat approach, but the surface must stay flat.
                void CheckSurface(Bezier4x3 before, Bezier4x3 after)
                {
                    if (math.cmax(math.abs(before.y.abcd - after.y.abcd)) > .05f)
                        throw new Exception("The fork surface rose despite an unchanged road profile");
                }
                CheckSurface(surface.m_Start.m_Left, geometry.m_Start.m_Left);
                CheckSurface(surface.m_Start.m_Right, geometry.m_Start.m_Right);
                CheckSurface(surface.m_End.m_Left, geometry.m_End.m_Left);
                CheckSurface(surface.m_End.m_Right, geometry.m_End.m_Right);
                if (step == 32) tool.Command("undoMove");
                else SetTestAnarchy(false);
            }));
        }

        private void QueueSmoothForkHistory()
        {
            var em = EntityManager;
            RunRecord record = null;
            RoadPlan proposed = null;
            foreach (bool offset in new[] { false, true })
            editorChecks.Enqueue((offset ? "Smooth across a fork with different approach heights, undo and redo" :
                "Apply, undo and redo Smooth across a three-lane highway fork", 64, step =>
            {
                if (step == 0)
                {
                    // This is the zero-degree split built at interaction 164
                    // with Anarchy enabled. Later checks switched it off.
                    SetTestAnarchy(true);
                    tool.Command("smooth");
                    tool.Command("reset");
                    if (offset)
                    {
                        // Keep the logical centre at the same height while
                        // the selected approaches meet it at different levels.
                        void RaiseMouth(Entity edge, float delta)
                        {
                            var curve = em.GetComponentData<Curve>(edge);
                            ref var c = ref curve.m_Bezier;
                            if (em.GetComponentData<Edge>(edge).m_Start == rampJoin.Node)
                            { c.a.y += delta; c.b.y += delta; }
                            else { c.d.y += delta; c.c.y += delta; }
                            curve.m_Length = MathUtils.Length(c);
                            em.SetComponentData(edge, curve);
                        }
                        RaiseMouth(rampJoin.First.Id, .125f);
                        RaiseMouth(rampJoin.Second.Id, -.125f);
                        tool.Command("preserve");
                    }
                    tool.PickNetwork(ForkEnd(rampJoin.First.Id, rampJoin.Node));
                    tool.PickNetwork(ForkEnd(rampJoin.Second.Id, rampJoin.Node));
                    tool.Command("set-bend:1");
                }
                if (step == 16)
                {
                    proposed = tool.Pending;
                    if (proposed?.Courses.Length != 3) throw new Exception("Incomplete fork preview " + tool.BuildStatus);
                    if (offset)
                    {
                        if (proposed.Design.Path == null) throw new Exception("Missing Smooth height chart");
                        for (int i = 0; i < proposed.Courses.Length; ++i)
                        {
                            var old = em.GetComponentData<Curve>(proposed.OriginalAt(i)).m_Bezier;
                            if (math.cmax(math.abs(old.y.abcd - proposed.Courses[i].m_Curve.y.abcd)) > .001f)
                                throw new Exception("Smooth changed the original approach heights");
                        }
                    }
                    record = new RunRecord(em, proposed);
                    Apply("Smooth highway fork");
                }
                if (step == 32 || step == 64)
                {
                    if (!tool.CanUndo || tool.MoveNote != "") throw new Exception("Missing fork history " + tool.MoveNote);
                    for (int i = 0; i < proposed.Courses.Length; ++i)
                        if (!JoinPoint.Same(em.GetComponentData<Curve>(proposed.OriginalAt(i)).m_Bezier, proposed.Courses[i].m_Curve))
                            throw new Exception("Built fork arm differs from the aligned preview " + i);
                    if (step == 32) tool.Command("undoMove");
                    else SetTestAnarchy(false);
                }
                if (step == 48)
                {
                    if (!tool.CanRedo || record.Read(em, false) == null || tool.Design.Chain?.Count != 2)
                        throw new Exception("Undo did not restore the fork and selection " + tool.MoveNote);
                    if (tool.Pending == null || !tool.CanBuild)
                        throw new Exception("Cannot reapply Smooth after undoing a fork edit " + tool.BuildStatus);
                    tool.Command("redoMove");
                }
            }));
        }

        // Exercise the live compositions without editing the fixture needed
        // by the following test. Both the main line and the other branch
        // must stay on their own lanes after a nonzero bend.
        private void CheckSmoothFork(Entity trunk, Entity node, Entity branch)
        {
            var em = EntityManager;
            var design = new NetworkDesign();
            design.Switch(WorkMode.Smooth);
            design.Select(ForkEnd(trunk, node));
            design.Select(ForkEnd(branch, node));
            design.Bend = 1;
            string message = design.Prepare(em, null, tool.Highways, out var plan);
            if (plan == null || plan.Courses.Length != 3 || plan.OriginalAt(0) != trunk || plan.OriginalAt(1) != branch)
                throw new Exception("Missing fork in Smooth " + message);
            var axis = plan.Courses[0].m_Curve;
            bool reverse = plan.Courses[0].m_StartPosition.m_Entity == node;
            if (reverse) axis = MathUtils.Invert(axis);
            var f = math.normalize(axis.d.xz - axis.c.xz);
            var normal = MathUtils.Right(f);
            var slots = new List<float>(RoadRun.LaneOffsets(em, design.Chain.Sections[0], reverse, tool.Highways));
            for (int i = 1; i <= 2; ++i)
            {
                var c = plan.Courses[i];
                bool invert = c.m_EndPosition.m_Entity == node;
                var arm = invert ? MathUtils.Invert(c.m_Curve) : c.m_Curve;
                var section = i == 1 ? design.Chain.Sections[1] : design.Chain.Branches[0];
                var expected = f;
                if (i == 2 && !section.Rail && !design.Chain.AdjustsBranch(section.Id))
                {
                    var prior = design.Chain.Axis(1);
                    var oldDir = math.normalize(prior.b.xz - prior.a.xz);
                    var original = invert ? MathUtils.Invert(section.Axis) : section.Axis;
                    var tangent = math.normalize(original.b.xz - original.a.xz);
                    expected = f * math.dot(tangent, oldDir) + normal * math.dot(tangent, MathUtils.Right(oldDir));
                }
                if (math.dot(expected, math.normalize(arm.b.xz - arm.a.xz)) < .99999f)
                    throw new Exception("Smooth changed the fork angle");
                foreach (var x in RoadRun.LaneOffsets(em, section, invert, tool.Highways))
                {
                    int slot = slots.FindIndex(y => math.distance(arm.a.xz + normal * x, axis.d.xz + normal * y) < .05f);
                    if (slot < 0) throw new Exception("Smooth missed a lane at the fork");
                    slots.RemoveAt(slot);
                }
            }
            if (slots.Count != 0) throw new Exception("Smooth left an unmatched lane");
            Mod.Log.Info("PASS Smooth fork preserves physical lanes and both tangents");
        }

        private void RunTrackForks()
        {
            int step = trackStep++;
            var em = EntityManager;
            bool Tunnel(int row) => trackTypes[row].Track == TrackTypes.Subway;
            float3 P(int row, float x, float z = 0) => origin + new float3(x, Tunnel(row) ? -20 : 0, -350 + row * 100 + z);
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 180;
                var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
                var courses = new List<NetCourse>();
                var types = new List<Entity>();
                foreach (var track in tool.Highways.Entries)
                {
                    if (!track.Rail || track.Custom) continue;
                    int row = trackTypes.Count;
                    trackTypes.Add(track);
                    void Add(float x, float y)
                    {
                        types.Add(track.Prefab);
                        var course = RoadPlan.Course(NetUtils.StraightCurve(P(row, x), P(row, y)), Entity.Null, Entity.Null, 0, 1);
                        ElevationProfile.SetOffsets(ref terrain, ref course, em.GetComponentData<NetGeometryData>(track.Prefab).m_ElevationLimit);
                        courses.Add(course);
                    }
                    if (track.Back > 0) Add(-584, -484);
                    Add(0, 100);
                    Add(382, 582);
                }
                if (trackTypes.Count != 8) throw new Exception("Expected eight track prefabs");
                tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
            }
            if (step == 12) Apply("Seed track junctions");
            if (step < 24) return;
            int n = (step - 24) / 36, phase = (step - 24) % 36;
            int i = n / 4, action = n % 4;
            if (i == trackTypes.Count)
            {
                tool.Command("cancel");
                if (forkFailures > 0) throw new Exception($"{forkFailures} track junction tests failed");
                Mod.Log.Info($"PASS track fork suite, {i} types, {trackPaths} routes, LHT {left}, Anarchy {Has("Anarchy")}");
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
                return;
            }
            if (phase != 0 && phase != 14 && phase != 32) return;
            var type = trackTypes[i];
            bool both = type.Back > 0;
            if (!both && action < 2 || action == 1 && skipMerge) return;
            var title = new[] { "Divide ", "Merge ", "Branch ", "Join " }[action] + type.Name;
            var d = tool.Design;
            bool entry = action == 3;
            void Pick(float3 at, bool first, float3? hit = null)
            {
                if (!HighwayPick.TryPick(em, GradeEdge(at, first), hit ?? at, d.Mode, left, out var picked,
                    out string why, entry) || picked.First.Track != type.Track)
                    throw new Exception("Pick failed " + why);
                tool.PickNetwork(picked);
            }
            try
            {
                if (phase == 0)
                {
                    skipFork = false;
                    skipMerge = false;
                    tool.Command(action == 0 ? "divide" : action == 1 ? "merge" : "split");
                    tool.Command("reset");
                    if (tool.Underground != Tunnel(i)) tool.Command("underground");
                    if (action == 0) Pick(P(i, -484), false);
                    else if (action == 1)
                    {
                        Pick(inbound, true);
                        Pick(outbound, false);
                        // Auto prefers double track. Also exercise an
                        // explicit return to a shared two-way track.
                        if (type.Offsets.Length == 1) tool.Command("set-firstRoad:" + type.Index);
                    }
                    else
                    {
                        tool.Command(entry ? "entry" : "exit");
                        if (entry)
                        {
                            Pick(P(i, 382), true, P(i, 482, left ? -1.5f : 1.5f));
                            tool.Command("exit");
                            if (d.Entry) throw new Exception("Could not switch to Branch off");
                            tool.Command("entry");
                            tool.Command("tangentRamp");
                            if (!d.Entry || d.TangentRamp) throw new Exception("Join and Tangent controls");
                        }
                        else Pick(P(i, 100), false);
                    }
                }
                if (skipFork) return;
                if (phase == 14)
                {
                    var plan = tool.Pending;
                    if (!tool.CanBuild || plan == null)
                    {
                        TracePreview();
                        throw new Exception("Rejected " + tool.BuildStatus + " " + d.Message);
                    }
                    if (plan.BuildType.Track != type.Track || action == 1 && plan.BuildType.Prefab != type.Prefab ||
                        action != 1 && plan.SecondType.Track != type.Track) throw new Exception("Wrong track family");
                    var path = plan.Courses;
                    if (action == 0)
                    {
                        outbound = path[d.SecondPart - 1].m_Curve.d;
                        inbound = path[d.SecondPart].m_Curve.a;
                    }
                    else if (action == 1) mainEnd = path[path.Length - 1].m_Curve.d;
                    else
                    {
                        if (d.LaneAction != 0 || d.Entry != entry || plan.BuildType.Prefab != type.Prefab ||
                            d.Pick.Interior != entry) throw new Exception("Changed the main track or branch direction");
                        branchEnd = entry ? path[d.SecondPart].m_Curve.a : path[path.Length - 1].m_Curve.d;
                        entryTowardStart = entry && d.Pick.FromEnd;
                        mainEnd = entry ? P(i, 582) : path[d.SecondPart - 1].m_Curve.d;
                    }
                    Apply(title);
                }
                if (phase == 32)
                {
                    void Verify(string part, Entity a, Entity b, bool returnTrip = false)
                    {
                        var chain = RouteProbe.Chain(em, a, b, track: true);
                        for (int k = 0; k < chain.Count; k += 2)
                        {
                            if (Tunnel(i) && !PreviewGeometry.Tunnel(em, chain[k]))
                                throw new Exception("Subway rose out of its tunnel at " + k);
                            if (TrackGeometry.Kind(em, em.GetComponentData<Game.Prefabs.PrefabRef>(chain[k]).m_Prefab) != type.Track)
                                throw new Exception("Unexpected track type in " + part);
                        }
                        CheckTrackPaths(title + " " + part, chain, returnTrip);
                    }
                    var first = GradeEdge(P(i, action < 2 ? -584 : entry ? 382 : 0), true);
                    if (action == 0)
                    {
                        Verify("out", first, GradeEdge(outbound, false));
                        Verify("back", GradeEdge(inbound, true), first);
                        if (type.Offsets.Length == 2)
                        {
                            var chain = RouteProbe.Chain(em, first, GradeEdge(outbound, false), track: true);
                            CheckSmoothFork(first, chain[1], chain[2]);
                        }
                    }
                    else
                    {
                        var last = GradeEdge(mainEnd, false);
                        if (action == 1)
                        {
                            Verify("out", GradeEdge(outbound, false), last);
                            Verify("back", last, GradeEdge(inbound, true));
                        }
                        else
                        {
                            Verify("through", first, last, both);
                            var side = GradeEdge(branchEnd, entry);
                            Verify("branch", entry ? side : first, entry ? entryTowardStart ? first : last : side);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ++forkFailures;
                skipMerge = action == 0;
                skipFork = true;
                Mod.Log.Warn($"Failed {title} at {phase} " + ex);
                tool.Command("reset");
            }
        }
    }
}
