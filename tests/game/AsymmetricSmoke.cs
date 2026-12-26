// Build both directions of a five-lane highway. Read physical lane ends
// from the game after construction, independently of the tool preview.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Only compiled into Smoke. Ask the native tool to remove just the
    // four new Keep branches on this disposable test pad.
    public sealed partial class ConnectTool
    {
        internal List<HighwaySection> TestBranches;
        internal HashSet<Entity> TestThrough;
        private int removalStep;

        private JobHandle RemoveTestBranches(JobHandle deps)
        {
            if (++removalStep == 1)
            {
                applyMode = ApplyMode.Clear;
                deps = DestroyDefinitions(definitions, output, deps);
                var commands = output.CreateCommandBuffer();
                foreach (var arm in TestBranches)
                    RoadPlan.Define(commands, RoadPlan.Course(arm.Axis, arm.Ends.m_Start, arm.Ends.m_End, 0, 1),
                        Entity.Null, arm.Id, CreationFlags.Delete);
            }
            if (removalStep != 8) return deps;
            var removed = new HashSet<Entity>();
            using (var entities = temporary.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    if (!EntityManager.HasComponent<Edge>(e)) continue;
                    var temp = EntityManager.GetComponentData<Temp>(e);
                    if ((temp.m_Flags & TempFlags.Delete) == 0) continue;
                    var old = temp.m_Original;
                    if (!EntityManager.HasComponent<Road>(old)) continue;
                    removed.Add(old);
                    if (!TestThrough.Contains(old) && !TestBranches.Exists(x => x.Id == old))
                    {
                        var c = EntityManager.GetComponentData<Curve>(old).m_Bezier;
                        Mod.Log.Info($"Unexpected old road {old} {temp.m_Flags}, {c.a} to {c.d}");
                    }
                }
            // Removing the fork lets the game combine a section with its
            // neighbour. Limit that to the four known five-lane runs.
            // Check the full length, lane layout and routes afterwards.
            bool allowed = GetAllowApply();
            int missing = TestBranches.FindAll(b => !removed.Contains(b.Id)).Count;
            int changed = TestBranches.FindAll(b => !b.Current(EntityManager)).Count;
            foreach (var arm in TestBranches) removed.Remove(arm.Id);
            bool valid = allowed && missing == 0 && changed == 0 && removed.IsSubsetOf(TestThrough);
            applyMode = valid ? ApplyMode.Apply : ApplyMode.Clear;
            if (!valid)
            {
                Mod.Log.Warn($"Branch removal allowed {allowed}, missing {missing}, changed {changed}, other {removed.Count}");
                using (var errors = toolErrors.ToComponentDataArray<Game.Prefabs.PrefabRef>(Allocator.Temp))
                    foreach (var icon in errors)
                        if (EntityManager.HasComponent<Game.Prefabs.ToolErrorData>(icon.m_Prefab))
                            Mod.Log.Warn("Removal error " + EntityManager.GetComponentData<Game.Prefabs.ToolErrorData>(icon.m_Prefab).m_Error);
            }
            else Mod.Log.Info($"Removing {TestBranches.Count} branch sections, rebuilding {removed.Count} through sections");
            TestBranches = null;
            TestThrough = null;
            return DestroyDefinitions(definitions, output, deps);
        }
    }

    public sealed partial class MapSmokeTest
    {
        private int asymStep;
        private HighwayPick asymPick;
        private bool parentStartsAtFarEnd;
        private float minGap = float.PositiveInfinity;
        private float maxEdgeDrift, maxLaneDrift;
        private readonly List<HighwaySection> keepBranches = new List<HighwaySection>();
        private readonly HashSet<Entity> keepThrough = new HashSet<Entity>();
        private float3 keepEnd;
        private Entity fiveLaneType;
        private void RunAsymmetric()
        {
            int step = asymStep++;
            var em = EntityManager;
            var d = tool.Design;
            const int cases = 24;
            // Allow room for both dead-end caps between neighbouring cases.
            float3 Origin(int index) => origin + new float3(-400 + 400 * (index / 8), 0, -420 + 120 * (index % 8));
            bool AtNode(int index) => index >= 8 && index < 12 || index >= 20;
            var delta = new float3(90, 0, 0);
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 180;
                Entity five = Entity.Null, four = Entity.Null;
                foreach (var e in tool.Highways.Entries)
                {
                    if (!e.Highway || e.Custom || e.Back != 2) continue;
                    if (e.Width == 24 && e.Lanes == 3) five = e.Prefab;
                    if (e.Width == 20 && e.Lanes == 2) four = e.Prefab;
                }
                if (five == Entity.Null || four == Entity.Null) throw new Exception("Missing four- or five-lane highway");
                fiveLaneType = five;
                var courses = new List<NetCourse>();
                var types = new List<Entity>();
                // Each set of four exercises the two- and three-lane sides in
                // both directions. Test free and fixed straights and an
                // existing node with both neighbours attached. Repeat with
                // Keep and with Add widening four lanes to five.
                for (int k = 0; k < cases; k++)
                {
                    void Add(float3 a, float3 b)
                    {
                        courses.Add(RoadPlan.Course(NetUtils.StraightCurve(a, b), Entity.Null, Entity.Null, 0, 1));
                        types.Add(k < 16 ? five : four);
                    }
                    var p = Origin(k);
                    if (!AtNode(k)) Add(p - delta, p + delta);
                    else { Add(p - delta, p); Add(p, p + delta); }
                    if (k >= 4)
                    {
                        Add(p - 1.65f * delta, p - delta);
                        Add(p + delta, p + 1.65f * delta);
                    }
                }
                tool.TestPlan = new RoadPlan(five, courses.ToArray(), types: types.ToArray());
            }
            if (step == 12) Apply("Seed five-lane highways");
            if (step < 24) return;
            int i = (step - 24) / 32, phase = (step - 24) % 32;
            if (i == cases)
            {
                if (phase == 0)
                {
                    if (keepThrough.Count != 16 || keepBranches.Count < 4 || !keepBranches.TrueForAll(b => b.Current(em) &&
                        b.Forward == 1 && b.Backward == 0 && b.Width == 8))
                        throw new Exception("Unexpected Keep ramp fixture");
                    tool.TestBranches = keepBranches;
                    tool.TestThrough = keepThrough;
                }
                if (phase < 24) return;
                foreach (var branch in keepBranches)
                    if (em.Exists(branch.Id) && !em.HasComponent<Deleted>(branch.Id))
                        throw new Exception("A Keep branch still exists after removal");
                for (int k = 12; k < 16; ++k)
                {
                    var p = Origin(k);
                    var a = GradeEdge(p - 1.65f * delta, true);
                    var b = GradeEdge(p + 1.65f * delta, false);
                    var chain = RouteProbe.Chain(em, a, b);
                    float3 prev = p - 1.65f * delta;
                    for (int j = 0; j < chain.Count; j += 2)
                    {
                        var section = HighwaySection.Read(em, chain[j]);
                        var axis = section.Axis;
                        if (section.Type != fiveLaneType ||
                            math.distance(axis.a, prev) > .01f || axis.d.x <= axis.a.x ||
                            math.cmax(math.abs(new float4(axis.a.z, axis.b.z, axis.c.z, axis.d.z) - p.z)) > .01f ||
                            j > 0 && HighwaySection.Degree(em, chain[j - 1]) != 2)
                            throw new Exception($"Case {k} through road changed after removing the branch");
                        prev = axis.d;
                    }
                    Mod.Log.Info($"Keep {k} after removal: {(chain.Count + 1) / 2} sections, {prev.x - p.x + 1.65f * delta.x:F2} m");
                    if (!PathProbe.Check(World, a, b, out string why, both: true) ||
                        !PathProbe.Check(World, b, a, out why, both: true) ||
                        !RouteProbe.Check(em, a, b, out why, both: true) || !RouteProbe.Check(em, b, a, out why, both: true))
                        throw new Exception($"Case {k} no through route after branch removal. {why}");
                }
                Mod.Log.Info("PASS removed all four Keep branches, five-lane roads straight and connected in both directions");
                tool.Command("cancel");
                Mod.Log.Info($"PASS asymmetric suite, {cases} five-lane ramps, LHT {left}, Anarchy {Has("Anarchy")}, " +
                    $"minimum edge gap {minGap:F3} m, edge drift {maxEdgeDrift:F4} m, lane drift {maxLaneDrift:F4} m");
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
                return;
            }
            var centre = Origin(i);
            bool entry = (i & 2) != 0;
            bool keep = i >= 12 && i < 16, add = i >= 16;
            float side = ((i & 1) != 0) == left ? 1 : -1;
            if (phase == 0)
            {
                tool.Command("split");
                tool.Command(entry ? "entry" : "exit");
                var edge = GradeEdge(centre - delta, true);
                var hit = centre + new float3(0, 0, side * (add ? 6 : 8));
                if (!HighwayPick.TryPick(em, edge, hit, WorkMode.Split, left, out asymPick, out var reason, entry))
                    throw new Exception("Asymmetric ramp pick failed " + reason);
                if (asymPick.Right == left || asymPick.Entry != entry || asymPick.Interior == AtNode(i) ||
                    asymPick.Out != (add || i % 2 == 0 ? 2 : 3) || d.Anarchy != Has("Anarchy"))
                    throw new Exception($"Case {i} wrong side, out {asymPick.Out}, right {asymPick.Right}, entry {entry}");
                tool.PickNetwork(asymPick);
                tool.Command(keep ? "ramp-keep" : add ? "ramp-add" : "ramp-auto");
            }
            if (phase == 14)
            {
                if (!tool.CanBuild || tool.NeedsReview) { TracePreview(); throw new Exception($"Case {i} {tool.BuildStatus} {tool.RoutingNote}"); }
                if (d.LaneAction != (keep ? 0 : add ? 1 : -1) || d.First.Back != asymPick.In ||
                    d.First.Lanes != asymPick.Out - (keep || add ? 0 : 1) || add && d.Wider?.Lanes != 3 ||
                    math.distance(d.RampCentre, centre + new float3(0, 0, side * (add ? 10 : 8))) > .01f)
                    throw new Exception($"Case {i} wrong direction or ramp lane {d.RampCentre - centre}");
                parentStartsAtFarEnd = !d.ParentReversed;
                if (keep)
                {
                    var sections = tool.Pending.Courses;
                    keepEnd = entry ? sections[d.SecondPart].m_Curve.a : sections[sections.Length - 1].m_Curve.d;
                }
                var c = tool.Pending.Courses[entry ? tool.Pending.Courses.Length - 1 : d.SecondPart].m_Curve;
                var t = math.normalize((entry ? c.c - c.d : c.b - c.a).xz);
                if (math.abs(t.y - (d.Anarchy && !keep ? 0 : side * math.sin(math.radians(5f)))) > .001f)
                    throw new Exception($"Case {i} wrong ramp tangent {t}");
                Apply("Asymmetric " + i);
            }
            if (phase == 27)
            {
                var pick = asymPick;
                float parentShift = add ? 2 * side : 0;
                var parent = GradeEdge(pick.FarPosition + new float3(0, 0, parentShift), parentStartsAtFarEnd);
                var ends = em.GetComponentData<Edge>(parent);
                var node = parentStartsAtFarEnd ? ends.m_End : ends.m_Start;
                CheckLine(HighwaySection.Read(em, parent), parentShift);
                CheckNext(parent, parentStartsAtFarEnd ? ends.m_Start : ends.m_End);
                Entity through = Entity.Null, ramp = Entity.Null;
                float near = 0, far = 0;
                foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                {
                    var id = link.m_Edge;
                    if (id == parent) continue;
                    var road = HighwaySection.Read(em, id);
                    bool start = road.Ends.m_Start == node;
                    // Measure the game’s cut at the end of the junction,
                    // where the painted road surfaces must be separate.
                    var g = em.GetComponentData<EdgeGeometry>(id);
                    float l = side * ((start ? g.m_Start.m_Left.a : g.m_End.m_Left.d).z - centre.z);
                    float r = side * ((start ? g.m_Start.m_Right.a : g.m_End.m_Right.d).z - centre.z);
                    if (road.Width == 8)
                    {
                        near = math.min(l, r);
                        ramp = id;
                    }
                    else
                    {
                        CheckLine(road, add || keep ? 0 : -2 * side);
                        CheckNext(id, start ? road.Ends.m_End : road.Ends.m_Start);
                        far = math.max(l, r);
                        through = id;
                    }
                }
                void CheckNext(Entity id, Entity farNode)
                {
                    if (i < 4) return;
                    if (HighwaySection.Degree(em, farNode) != 2) throw new Exception($"Case {i} lost adjacent road");
                    foreach (var next in em.GetBuffer<ConnectedEdge>(farNode, true))
                    {
                        if (next.m_Edge == id) continue;
                        CheckLine(HighwaySection.Read(em, next.m_Edge), 0);
                        if (keep) keepThrough.Add(next.m_Edge);
                    }
                }
                void CheckLine(HighwaySection road, float offset)
                {
                    var c = road.Axis;
                    var z = new float4(c.a.z, c.b.z, c.c.z, c.d.z) - centre.z;
                    if (math.cmax(math.abs(z - offset)) > .01f)
                        throw new Exception($"Case {i} expected parallel shift {offset}, got {z}");

                    // A straight axis alone is not enough. Check the game's
                    // actual pavement boundaries and every directed car lane
                    // all the way from one junction cut to the other.
                    float Drift(Bezier4x3 line, float expected) => math.cmax(math.abs(
                        new float4(line.a.z, line.b.z, line.c.z, line.d.z) - expected));
                    var g = em.GetComponentData<EdgeGeometry>(road.Id);
                    void EdgeLine(Bezier4x3 line)
                    {
                        float mid = centre.z + offset;
                        float expected = mid + math.sign(line.a.z - mid) * road.Width * .5f;
                        maxEdgeDrift = math.max(maxEdgeDrift, Drift(line, expected));
                    }
                    EdgeLine(g.m_Start.m_Left);
                    EdgeLine(g.m_Start.m_Right);
                    EdgeLine(g.m_End.m_Left);
                    EdgeLine(g.m_End.m_Right);
                    foreach (var lane in road.Snapshot)
                        maxLaneDrift = math.max(maxLaneDrift, Drift(lane.Curve, lane.Curve.a.z));
                    if (!(maxEdgeDrift < .01f && maxLaneDrift < .01f))
                        throw new Exception($"Case {i} shifted {offset} m, edge drift {maxEdgeDrift:F4} m, lane drift {maxLaneDrift:F4} m");
                }
                if (ramp == Entity.Null || through == Entity.Null || !(near >= far - .01f))
                    throw new Exception($"Case {i} ramp overlaps the highway, edges {near} and {far}");
                minGap = math.min(minGap, near - far);
                if (keep)
                {
                    keepThrough.Add(parent);
                    keepThrough.Add(through);
                    var branch = RouteProbe.Chain(em, ramp, GradeEdge(keepEnd, entry));
                    for (int j = 0; j < branch.Count; j += 2) keepBranches.Add(HighwaySection.Read(em, branch[j]));
                }
                void Check(Entity a, Entity b, string lanes = null)
                {
                    if (!PathProbe.Check(World, a, b, out var result, both: true) ||
                        !RouteProbe.Check(em, a, b, out result, lanes, both: true))
                        throw new Exception($"Case {i} {result}");
                }
                int common = pick.Out + (add ? 1 : 0);
                int outer = left ? 1 : common;
                Check(entry ? ramp : parent, entry ? parent : ramp, entry ? $"A1->B{outer}" : $"A{outer}->B1");
                Check(entry ? parent : through, entry ? through : parent);
                for (int n = 1; n <= common - (keep ? 0 : 1); ++n)
                {
                    int wide = left && !keep ? n + 1 : n;
                    Check(entry ? through : parent, entry ? parent : through, entry ? $"A{n}->B{wide}" : $"A{wide}->B{n}");
                }
                tool.Command("reset");
            }
        }
    }
}
