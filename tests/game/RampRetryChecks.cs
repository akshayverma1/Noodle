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
                impact.Access = RoadAttachments.HasAccess(em, edge);
                impact.Finish();
                if (!impact.Message().Contains("lighting") || !impact.Access || impact.RequiresConsent)
                    throw new Exception("Upgrades and access must warn without a second click.");
                impact.Begin();
                impact.InspectDecoration(em, edge, preview, false, true);
                impact.Finish();
                if (impact.RequiresConsent || !impact.Message().Contains("copy") ||
                    !RoadAttachments.KeepsFunctionalUpgrades(em, edge, preview, false))
                    throw new Exception("A missing light on a parallel copy should only warn.");
                impact.Begin();
                impact.InspectDecoration(em, edge, preview, false, false);
                impact.Finish();
                int lightRevision = impact.Revision;
                if (!impact.RequiresConsent || !impact.Message().Contains("lighting"))
                    throw new Exception("Splitting a road without its lights requires consent.");
                em.SetComponentData(edge, new Upgraded { m_Flags = new CompositionFlags { m_Left = CompositionFlags.Side.PrimaryBeautification } });
                impact.Begin();
                impact.InspectDecoration(em, edge, preview, false, false);
                impact.Finish();
                if (!impact.RequiresConsent || !impact.Message().Contains("Tree") || impact.Revision == lightRevision)
                    throw new Exception("Consent for lost lighting carried over to planting.");
                em.SetComponentData(edge, new Upgraded { m_Flags = new CompositionFlags { m_Left = CompositionFlags.Side.SoundBarrier } });
                if (RoadAttachments.KeepsFunctionalUpgrades(em, edge, preview, false))
                    throw new Exception("A lost noise barrier is not a cosmetic change.");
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
