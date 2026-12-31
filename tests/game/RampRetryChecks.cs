// Disposable practice city only. Replace the narrowed arm with the stock
// highway using the same creation flags as the game's Replace tool.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using ConnectedBuilding = Game.Buildings.ConnectedBuilding;
using SubLane = Game.Net.SubLane;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        internal HighwaySection TestRestore;
        private int restoreStep;

        private JobHandle RestoreTestSection(JobHandle deps)
        {
            var section = TestRestore;
            var prefab = Highways.Stock(2).Prefab;
            if (++restoreStep == 1)
            {
                applyMode = ApplyMode.Clear;
                deps = DestroyDefinitions(definitions, output, deps);
                var course = RoadPlan.Course(section.Axis, section.Ends.m_Start, section.Ends.m_End, 0, 1);
                RoadPlan.Define(output.CreateCommandBuffer(), course, prefab, section.Id, CreationFlags.Align);
            }
            if (restoreStep != 8) return deps;
            bool valid = GetAllowApply() && section.Current(EntityManager);
            bool found = false;
            using (var entities = temporary.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    if (EntityManager.HasComponent<Game.Buildings.Building>(e)) valid = false;
                    if (!EntityManager.HasComponent<Edge>(e)) continue;
                    var temp = EntityManager.GetComponentData<Temp>(e);
                    if (temp.m_Original == section.Id &&
                        EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == prefab) found = true;
                    else if ((temp.m_Flags & (TempFlags.Create | TempFlags.Delete | TempFlags.Replace)) != 0)
                        valid = false;
                }
            applyMode = valid && found ? ApplyMode.Apply : ApplyMode.Clear;
            Mod.Log.Info($"Restore two-lane highway, valid {valid}, replacement {found}");
            restoreStep = 0;
            TestRestore = null;
            return DestroyDefinitions(definitions, output, deps);
        }
    }

    public sealed partial class MapSmokeTest
    {
        private Bezier4x3 retryBend;
        private Bezier4x3 followBend;
        private float3 followFirst, followLast;

        // Test transient links without waiting for a real city's cleanup pass.
        private void CheckReplacementData()
        {
            var em = EntityManager;
            var edge = em.CreateEntity();
            var other = em.CreateEntity();
            var branch = em.CreateEntity();
            var preview = em.CreateEntity();
            var impact = new PreviewImpact();
            try
            {
                em.AddComponentData(edge, default(Upgraded));
                em.AddBuffer<SubReplacement>(edge);
                em.AddBuffer<ConnectedNode>(edge);
                em.AddBuffer<ConnectedBuilding>(edge);
                if (RoadAttachments.HasAccess(em, edge) || RoadAttachments.UpgradeWarning(em, edge, preview, false) != null)
                    throw new Exception("An empty buffer produced a warning.");
                em.SetComponentData(edge, new Upgraded { m_Flags = new CompositionFlags { m_General = CompositionFlags.General.Lighting } });
                em.GetBuffer<ConnectedBuilding>(edge).Add(new ConnectedBuilding { m_Building = other });
                impact.Begin();
                impact.UpgradeNote = RoadAttachments.UpgradeWarning(em, edge, preview, false);
                impact.Finish();
                if (!impact.Message().Contains("lighting") || !RoadAttachments.HasAccess(em, edge) ||
                    impact.Message().Contains("Nearby buildings") || impact.RequiresConsent)
                    throw new Exception("Only missing upgrades should warn here.");
                impact.Begin();
                impact.UpgradeNote = RoadAttachments.UpgradeWarning(em, edge, preview, false, true);
                impact.Finish();
                if (impact.RequiresConsent || !impact.Message().Contains("copy") || !RoadAttachments.HasUpgrades(em, edge))
                    throw new Exception("A missing light on a parallel copy should only warn.");
                em.SetComponentData(edge, new Upgraded { m_Flags = new CompositionFlags { m_Left = CompositionFlags.Side.SoundBarrier } });
                if (!RoadAttachments.HasUpgrades(em, edge))
                    throw new Exception("Carry a noise barrier from the upgraded side of a removed node.");
                em.SetComponentData(edge, default(Upgraded));
                var item = new SubReplacement { m_Prefab = other, m_Side = SubReplacementSide.Left };
                em.GetBuffer<SubReplacement>(edge).Add(item);
                if (RoadAttachments.UpgradeWarning(em, edge, preview, false) == null) throw new Exception("Missing custom object warning");
                item.m_Side = SubReplacementSide.Right;
                em.AddBuffer<SubReplacement>(preview).Add(item);
                if (RoadAttachments.UpgradeWarning(em, edge, preview, true) != null) throw new Exception("Reversed custom object on wrong side");

                em.AddComponentData(other, default(Node));
                em.AddComponentData(branch, default(Road));
                em.AddBuffer<ConnectedEdge>(other).Add(new ConnectedEdge { m_Edge = branch });
                em.GetBuffer<ConnectedNode>(edge).Add(new ConnectedNode { m_Node = other });
                if (RoadAttachments.KeepsBranches(em, edge, preview, Entity.Null)) throw new Exception("Lost a live road");
                em.AddComponentData(preview, new Edge { m_Start = other });
                if (!RoadAttachments.KeepsBranches(em, edge, preview, Entity.Null)) throw new Exception("Reattached road refused");
                em.AddComponent<Deleted>(other);
                if (RoadAttachments.HasAccess(em, edge) || !RoadAttachments.KeepsBranches(em, edge, Entity.Null, Entity.Null))
                    throw new Exception("A deleted connection blocked the edit");
                if (em.GetBuffer<ConnectedNode>(edge).Length != 1) throw new Exception("Modified game-owned connection data");

                em.AddComponentData(branch, default(Edge));
                var lanes = em.AddBuffer<SubLane>(branch);
                lanes.Add(new SubLane { m_SubLane = other });
                foreach (var link in em.GetBuffer<SubLane>(GradeEdge(retryBend.a, true), true)) lanes.Add(link);
                var live = new List<HighwayLanes.Piece>();
                if (!HighwayLanes.ReadLanes(em, branch, live, null) || !HighwayLanes.ReadLanes(em, branch, null, live))
                    throw new Exception("Deleted auxiliary lanes blocked a live highway.");
                lanes.Clear();
                lanes.Add(new SubLane { m_SubLane = other });
                if (HighwayLanes.ReadLanes(em, branch, null, live))
                    throw new Exception("A missing selection survived lane revalidation.");

                impact.Begin();
                impact.Note(Entity.Null, PreviewImpact.Change.RemoveSection);
                impact.Finish();
                if (impact.RequiresConsent) throw new Exception("A discarded preview requested confirmation.");
                impact.Begin();
                impact.Note(edge, PreviewImpact.Change.ChangeSection);
                impact.Finish();
                int token = impact.Revision;
                if (!impact.RequiresConsent || !impact.Message().Contains("extra section")) throw new Exception("Missing extra road notice");
                impact.Begin();
                impact.Note(edge, PreviewImpact.Change.ChangeSection);
                impact.Finish();
                if (impact.Revision != token) throw new Exception("Unchanged preview consumed confirmation.");
                impact.Begin();
                impact.Note(branch, PreviewImpact.Change.RemoveSection);
                impact.Finish();
                if (impact.Revision == token) throw new Exception("Consent carried over to a different road.");
                Mod.Log.Info("PASS nonblocking access and upgrades, live and stale branches, consent scoped to affected originals");
            }
            finally
            {
                em.DestroyEntity(preview);
                em.DestroyEntity(branch);
                em.DestroyEntity(edge);
                em.DestroyEntity(other);
            }
        }

        private void QueueRampRetry(Action<bool> anarchy)
        {
            var em = EntityManager;
            var d = tool.Design;
            RoadPlan fork = null;
            int branch = 0;
            var removed = new List<HighwaySection>();
            Entity first = Entity.Null, restoredId = Entity.Null;
            var lighting = new Upgraded { m_Flags = new CompositionFlags { m_General = CompositionFlags.General.Lighting } };
            void Light(Entity id)
            {
                if (em.HasComponent<Upgraded>(id)) em.SetComponentData(id, lighting);
                else em.AddComponentData(id, lighting);
            }
            bool Lit(Entity id) => em.HasComponent<Upgraded>(id) &&
                (em.GetComponentData<Upgraded>(id).m_Flags.m_General & CompositionFlags.General.Lighting) != 0;
            bool warned = false;
            HighwaySection Through() => HighwaySection.Read(em, GradeEdge(fork.Courses[branch - 1].m_Curve.d, false));

            void Pick(Entity id, float3 position)
            {
                if (!HighwayPick.TryPick(em, id, position, WorkMode.Split, left, out var pick, out var reason))
                    throw new Exception("Ramp retry pick " + reason);
                tool.PickNetwork(pick);
                tool.Command(pick.OutsideOnBend == true ? "right" : "left");
                tool.Command("set-run:40");
            }
            void VerifyFork()
            {
                first = GradeEdge(retryBend.a, true);
                var through = Through();
                var last = GradeEdge(fork.Courses[fork.Courses.Length - 1].m_Curve.d, false);
                if (through.Forward != 1 || !PathProbe.Check(World, first, through.Id, out _) ||
                    !PathProbe.Check(World, first, last, out _)) throw new Exception("Missing ramp or through path");
            }

            editorChecks.Enqueue(("Empty upgrade data and live attachments", 0, step => CheckReplacementData()));
            foreach (var road in new[] { "straight", "bend", "chain" })
            {
                bool bend = road == "bend", chain = road == "chain";
                float3 end = default;
                float2 direction = default;
                editorChecks.Enqueue((chain ? "Follow three turning sections across two changes in heading" :
                    bend ? "Follow a highway bend to an interior B with a 0.5 m gap" :
                    "Follow a highway across three sections to an interior B", 33, step =>
                {
                    if (step == 0)
                    {
                        tool.Command("split");
                        tool.Command("reset");
                        tool.Command("defaults");
                        anarchy(true);
                        var edge = GradeEdge(chain ? followFirst : bend ? retryBend.a : EditorRow(0, 0), true);
                        var target = bend ? edge : GradeEdge(chain ? followLast : EditorRow(3, 0), false);
                        var c = em.GetComponentData<Game.Net.Curve>(target).m_Bezier;
                        end = MathUtils.Position(c, .88f);
                        direction = math.normalize(MathUtils.Tangent(c.xz, .88f));
                        Pick(edge, MathUtils.Position(em.GetComponentData<Game.Net.Curve>(edge).m_Bezier, .18f));
                        tool.Command("followRoad");
                        if (!d.AwaitingEnd || !d.FollowRamp) throw new Exception("Follow did not ask for B");
                        if (!d.TryFollowPoint(em, target, end, false, out var pick, out var reason))
                            throw new Exception(reason);
                        tool.PickNetwork(pick);
                        tool.Command("set-gap:0.5");
                        tool.Command("set-taper:68");
                    }
                    if (step == 17)
                    {
                        if (!d.FollowRamp || d.LaneAction != 1 || d.Path == null || tool.Pending == null || !tool.CanBuild)
                            throw new Exception(d.Message + " " + tool.BuildStatus);
                        var p = d.Path.At(d.Path.Length);
                        var offset = (d.Right ? 1 : -1) * (.5f * (d.First.Width + d.Second.Width) + .5f);
                        var desired = end.xz + MathUtils.Right(direction) * (float)offset;
                        if (math.distance(desired, new float2((float)p.X, -(float)p.Y)) > .04f ||
                            p.Tx * direction.x - p.Ty * direction.y < .99999)
                            throw new Exception("The ramp missed its chosen gap or the tangent at B");
                        if (!d.FollowHeight || Math.Abs(p.Z-end.y) > .05)
                            throw new Exception("The ramp did not match the height at B");
                        tool.CheckFollowGrip(desired, direction);
                        tool.Command("set-grade:4");
                    }
                    if (step == 33)
                    {
                        if (!tool.CanBuild || d.FollowHeight || !d.FollowRamp || Math.Abs(d.Grade-4)>.01 ||
                            d.Rise<=0 || d.Path == null)
                            throw new Exception("The rising ramp lost its guide or grade. " + tool.BuildStatus);
                        tool.Command("followHeight");
                        if (!d.FollowHeight) throw new Exception("Could not return to matching height");
                        tool.Command("freeRamp");
                        if (d.Pair || d.FollowHeight || d.EndPick != null || d.Pick == null)
                            throw new Exception("Free ramp lost A or retained B");
                        tool.Command("reset");
                    }
                }));
            }
            editorChecks.Enqueue(("Build a rising Follow ramp on a bend, verify both traffic paths", 42, step =>
            {
                if (step == 0)
                {
                    tool.Command("split");
                    tool.Command("reset");
                    tool.Command("defaults");
                    anarchy(true);
                    var edge = GradeEdge(followBend.a, true);
                    Pick(edge, MathUtils.Position(followBend, .2f));
                    tool.Command("followRoad");
                    if (!d.TryFollowPoint(em, edge, MathUtils.Position(followBend,.9f), false, out var pick, out var reason))
                        throw new Exception(reason);
                    tool.PickNetwork(pick);
                    tool.Command("set-gap:0.5");
                    tool.Command("set-taper:70");
                    tool.Command("set-grade:4");
                }
                if (step == 18)
                {
                    fork = tool.Pending;
                    if (fork == null || !d.FollowRamp || d.EndPick == null || d.Rise <= 0 || d.LaneAction != 1)
                        throw new Exception("No rising Follow ramp. " + tool.BuildStatus);
                    Apply("Commit a curved Follow ramp");
                }
                if (step == 42)
                {
                    // The original two-lane axis is not the centre of the
                    // widened approach. Inspect the actual placed road too.
                    var a = GradeEdge(fork.Courses[0].m_Curve.a, true);
                    var through = GradeEdge(followBend.d, false);
                    var end = GradeEdge(fork.Courses[fork.Courses.Length - 1].m_Curve.d, false);
                    if (HighwaySection.Read(em, a).Forward != 3 || HighwaySection.Read(em, through).Forward != 2 ||
                        HighwaySection.Read(em, end).Forward != 1)
                        throw new Exception("Expected three lanes to feed two through lanes and one exit lane");
                    if (end == through || !PathProbe.Check(World, a, through, out _) || !PathProbe.Check(World, a, end, out _))
                        throw new Exception("Through or ramp path missing after Follow");
                    tool.Command("reset");
                }
            }));
            editorChecks.Enqueue(("Two-lane one-way bend, build, remove, replace, rebuild", 150, step =>
            {
                if (step == 0)
                {
                    Light(GradeEdge(retryBend.a, true));
                    tool.Command("split");
                    tool.Command("reset");
                    tool.Command("defaults");
                    anarchy(true);
                    Pick(GradeEdge(retryBend.a, true), MathUtils.Position(retryBend, .5f));
                    tool.Command("ramp-remove");
                }
                if (step == 15)
                {
                    fork = tool.Pending;
                    branch = d.SecondPart;
                    if (d.LaneAction != -1 || branch != 2 || !d.Pick.Interior) throw new Exception("Initial lane drop");
                    warned = tool.RoutingNote.Contains("lighting");
                    if (tool.NeedsReview) throw new Exception("Lighting interrupted the split.");
                    Apply("Build off-ramp on two-lane bend");
                }
                if (step == 31)
                {
                    VerifyFork();
                    bool copied = Lit(first) && Lit(Through().Id);
                    if (!copied && !warned) throw new Exception("Lighting disappeared without warning");
                    if (Lit(GradeEdge(fork.Courses[fork.Courses.Length - 1].m_Curve.d, false)))
                        throw new Exception("The new branch inherited through-road lighting.");
                    Mod.Log.Info($"PASS lit highway split, both halves lit {copied}, warning {warned}");
                    for (int i = branch; i < fork.Courses.Length; ++i)
                        removed.Add(HighwaySection.Read(em, GradeEdge(fork.Courses[i].m_Curve.d, false)));
                    tool.TestBranches = removed;
                    tool.TestThrough = new HashSet<Entity> { first, Through().Id };
                }
                if (step == 48)
                {
                    foreach (var arm in removed)
                        if (em.Exists(arm.Id) && !em.HasComponent<Deleted>(arm.Id))
                            throw new Exception("Branch survived removal");
                    tool.TestRestore = Through();
                }
                if (step == 67)
                {
                    first = GradeEdge(retryBend.a, true);
                    var node = em.GetComponentData<Edge>(first).m_End;
                    var links = em.GetBuffer<ConnectedEdge>(node, true);
                    if (links.Length != 2) throw new Exception("Unexpected degree after restoring the road");
                    var id = links[links[0].m_Edge == first ? 1 : 0].m_Edge;
                    restoredId = id;
                    var restored = HighwaySection.Read(em, id);
                    if (restored.Type != tool.Highways.Stock(2).Prefab) throw new Exception("Highway was not restored");
                    int Count<T>() where T : unmanaged, IBufferElementData =>
                        em.HasBuffer<T>(id) ? em.GetBuffer<T>(id, true).Length : -1;
                    var flags = em.HasComponent<Upgraded>(id) ? em.GetComponentData<Upgraded>(id).m_Flags : default;
                    var elevation = em.HasComponent<Elevation>(id) ? em.GetComponentData<Elevation>(id).m_Elevation : default;
                    Mod.Log.Info($"Restored bend {id} upgraded {em.HasComponent<Upgraded>(id)} {flags.m_General} " +
                        $"{flags.m_Left}/{flags.m_Right}, elevation {em.HasComponent<Elevation>(id)} {elevation}, " +
                        $"objects {Count<SubReplacement>()}, nodes {Count<ConnectedNode>()}, buildings {Count<ConnectedBuilding>()}");
                    anarchy(false);
                    Pick(node, em.GetComponentData<Node>(node).m_Position);
                    tool.Command("ramp-remove");
                }
                if (step == 84)
                {
                    if (!tool.CanBuild) throw new Exception("Restored ramp with Anarchy off. " + tool.BuildStatus);
                    anarchy(true);
                    tool.Command("set-rampAngle:16.25");
                    tool.Command("rampAngle+");
                }
                if (step == 92)
                {
                    if (!tool.CanBuild || d.Path == null || d.RampAngle != 16.5)
                        throw new Exception("Rotated ramp preview. " + tool.BuildStatus);
                    var tip = d.Path.At(d.Path.Length);
                    var heading = new float2((float)tip.Tx, -(float)tip.Ty);
                    float expected = math.sin(math.radians(16.5f)) * (d.Right != d.Entry ? 1 : -1);
                    if (math.abs(math.dot(heading, MathUtils.Right(d.Pick.Direction)) - expected) > .0001f)
                        throw new Exception("Wrong exit heading on the rotated ramp.");
                    tool.Command("tangentRamp");
                    if (d.RampAngle != 0) throw new Exception("Tangent left an angled departure.");
                    tool.Command("tangentRamp");
                    if (d.RampAngle != 16.5) throw new Exception("Lost departure angle leaving tangent mode.");
                    tool.Command("set-rampAngle:0");
                    Mod.Log.Info("PASS rotated ramp preview, step and tangent reset on a restored bend");
                }
                if (step == 101)
                {
                    if (!tool.CanBuild || d.Pick.Second?.Id != restoredId)
                        throw new Exception("Restored ramp preview. " + tool.BuildStatus);
                    // Add lighting after preview, immediately before Build.
                    fork = tool.Pending;
                    branch = d.SecondPart;
                    if (d.LaneAction != -1 || branch != 1 || tool.NeedsReview)
                        throw new Exception("Retry at restored node. " + tool.BuildStatus);
                    Light(restoredId);
                    tool.Command("build");
                }
                if (step == 130)
                {
                    if (d.Pick != null) throw new Exception("Late upgrade consumed Build. " + tool.BuildStatus);
                    VerifyFork();
                    Mod.Log.Info("PASS rebuilt restored two-lane highway with a late upgrade in one click");
                }
            }));
        }
    }
}
