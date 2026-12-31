using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Colossal.Mathematics;
using Game;
using Game.Net;
using Game.Prefabs;
using Game.SceneFlow;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private LocalMailbox mailbox;
        private CapturedView capturedView;
        private bool plannerOwnsTool, plannerCommand;
        private int validationNumber, applicationNumber;
        private RoadPlan layout;

        private void PlannerCommand(string command)
        {
            plannerCommand = true;
            try { Command(command); }
            finally { plannerCommand = false; }
        }

        private void ResetPlanner()
        {
            Design.Site.Clear();
            mailbox?.Finish("The city changed.");
            mailbox = null;
            pendingSupports = null;
            capturedView = null;
        }

        internal void PollPlanner()
        {
            if (m_ToolSystem.actionMode != GameMode.Game || Game.SceneFlow.GameManager.instance.isGameLoading) return;
#if NOODLE_SMOKE
            if (PreparingTestMap) return;
#endif
            (mailbox ??= new LocalMailbox()).Tick(RunPlanner);
        }

        private IEnumerator RunPlanner(JObject request)
        {
            var reply = mailbox.Result;
            switch ((string)request["action"])
            {
                case "survey": Survey(request, reply); yield break;
                case "locate": LocatePlace(request, reply); yield break;
                case "inspect_routes": InspectSite(request, reply); yield break;
                case "catalog": reply["items"] = Catalog(request); yield break;
                case "project":
                    if (capturedView == null || capturedView.Id != (string)request["view"])
                        throw new InvalidOperationException("The view changed. Capture a new image first.");
                    reply["points"] = capturedView.Project(terrain, (JArray)request["pixels"]);
                    yield break;
                case "capture":
                    if (request["center"] != null)
                    {
                        var centre = Ground(request["center"]);
                        var angles = new float2((float)request["yaw"], (float)request["pitch"]);
                        for (int i = 0; i < 36; ++i)
                        {
                            if (i == 0 || i == 15 || i == 23 || i == 30)
                                CapturedView.Frame(cameras, centre, angles, (float)request["width"], i == 0);
                            yield return null;
                        }
                    }
                    CapturedView view = null;
                    Exception captureError = null;
                    var destination = mailbox.CapturePath;
                    IEnumerator ReadFrame()
                    {
                        yield return new WaitForEndOfFrame();
                        try
                        {
                            var frame = new CapturedView(cameras.activeCamera);
                            (frame.Width, frame.Height) = CompactCapture(destination);
                            view = frame;
                        }
                        catch (Exception e) { captureError = e; }
                    }
                    // Photo mode suppresses the HUD only for the rendered
                    // frame. Restore its previous state, including on timeout.
                    var ui = GameManager.instance.userInterface?.view;
                    bool hide = (bool?)request["clean"] == true && ui != null && ui.enabled;
                    Coroutine capture = null;
                    try
                    {
                        if (hide) { ui.enabled = false; yield return null; }
                        capture = GameManager.instance.StartCoroutine(ReadFrame());
                        float stop = UnityEngine.Time.realtimeSinceStartup + 5;
                        while (view == null && captureError == null && UnityEngine.Time.realtimeSinceStartup < stop)
                            yield return null;
                        if (captureError != null) throw captureError;
                        if (view == null) throw new IOException("No image was rendered. Return to the city and try again.");
                    }
                    finally
                    {
                        if (hide && ui != null) ui.enabled = true;
                        if (capture != null && view == null && captureError == null && GameManager.instance != null)
                            GameManager.instance.StopCoroutine(capture);
                    }
                    capturedView = view;
                    reply["view"] = view.Id;
                    reply["width"] = view.Width;
                    reply["height"] = view.Height;
                    yield break;
                case "seatSupports":
                    while (cancelRequested) yield return null;
                    var placement = World.GetExistingSystemManaged<SupportPlacementSystem>();
                    SupportBatch batch = null;
                    Exception failure = null;
                    placement.Place = () =>
                    {
                        try { if (mailbox.Current) batch = MoveSupports(request); }
                        catch (Exception ex) { failure = ex; }
                    };
                    try { while (placement.Place != null) yield return null; }
                    finally { placement.Place = null; }
                    if (failure != null) throw failure;
                    if (batch == null) throw new OperationCanceledException("Support adjustment cancelled.");
                    yield return null;
                    reply["supports"] = LayoutSupports(batch.Roads, batch.Roads.Count, false, batch.NewOwners);
                    yield break;
                case "plan": pendingSupports = null; break;
                default: throw new InvalidOperationException("Unknown planner action.");
            }
            // Switching back to the default tool takes another system update.
            // A second client can have a complete plan waiting in the meantime.
            while (cancelRequested) yield return null;
            if (m_ToolSystem.activeTool != m_DefaultToolSystem || Session.A != null || Design.Pick != null || Design.Junction.Nodes.Count > 0 ||
                Draft.Count != 0 || Editing || MoveBusy)
                throw new InvalidOperationException("Finish the current edit and return to the default tool first.");
            bool apply = (bool)request["apply"];
            var results = new JArray();
            reply["steps"] = results;
            var previous = Design.Mode;
            var choice = drawChoice;
            var saved = Session.ConnectorChoices;
            Entity Prefab(int index) => Highways.At(index)?.Prefab ?? Entity.Null;
            int Restore(Entity id) => id == Entity.Null ? 0 : Highways.Find(id)?.Index ?? 0;
            var connector = (Prefab(saved.highway), Prefab(saved.street), Prefab(saved.pending));
            var design = (Prefab(Design.FirstChoice), Prefab(Design.SecondChoice), Design.Entry);
            var junction = (Design.Junction.Separate, Design.Junction.Level, Design.Junction.Gap);
            bool intersections = Draft.Intersections;
            try
            {
                plannerOwnsTool = true;
                ActivateEditor();
                yield return null;
                yield return null;
                reply["anarchy"] = Anarchy.Enabled;
                foreach (JObject op in request["steps"])
                {
                    EnsureControl();
                    var step = new JObject { ["kind"] = op["kind"], ["applied"] = false };
                    results.Add(step);
                    string kind = (string)op["kind"];
                    IEnumerable work = kind == "terrain" ? Sculpt(op, step, apply) :
                        kind == "objects" ? EditObjects(op, step, apply) : BuildRoad(op, step, apply, (bool?)request["map"] == true);
                    foreach (var frame in work)
                    {
                        yield return frame;
                        EnsureControl();
                    }
                    if (step["error"] != null) throw new InvalidOperationException((string)step["error"]);
                }
            }
            finally
            {
                siteEdit = null;
                layout = null;
                ClearDraft(previous);
                Session.ConnectorChoices = (Restore(connector.Item1), Restore(connector.Item2), Restore(connector.Item3));
                Design.FirstChoice = Restore(design.Item1);
                Design.SecondChoice = Restore(design.Item2);
                Design.Entry = design.Entry;
                (Design.Junction.Separate, Design.Junction.Level, Design.Junction.Gap) = junction;
                drawChoice = choice;
                Draft.Intersections = intersections;
                plannerOwnsTool = false;
                if (Active) Command("cancel");
            }
        }

        private void EnsureControl()
        {
            if (!plannerOwnsTool || !Active || cancelRequested || !mailbox.Current)
                throw new OperationCanceledException("Planner interrupted. Survey the city before retrying.");
        }

        // A 4K PNG can exceed the client's entire response budget. Keep the
        // viewport legible while leaving the player's resolution unchanged.
        private static (int width, int height) CompactCapture(string path)
        {
            Texture2D source = null;
            Texture2D compact = null;
            RenderTexture target = null;
            var previous = RenderTexture.active;
            try
            {
                // A loaded save can leave a 512 px asset preview bound as the
                // active target. Read the displayed frame, then restore it.
                RenderTexture.active = null;
                source = ScreenCapture.CaptureScreenshotAsTexture();
                if (source == null || source.width != Screen.width || source.height != Screen.height)
                    throw new IOException("The city view was unavailable. Wait for it to finish loading and try again.");
                int width = Math.Min(source.width, 1600);
                int height = Math.Max(1, width * source.height / source.width);
                // CaptureScreenshotAsTexture can return the display bytes
                // in a linear texture. Match its format during resampling
                // so the GPU doesn't apply the display gamma twice.
                target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                    source.isDataSRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                compact = new Texture2D(width, height, TextureFormat.RGB24, false);
                compact.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                compact.Apply();
                File.WriteAllBytes(path, compact.EncodeToJPG(90));
                return (width, height);
            }
            finally
            {
                RenderTexture.active = previous;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(compact);
                UnityEngine.Object.Destroy(source);
            }
        }

        private void ClearDraft(WorkMode mode)
        {
            Session.Reset();
            Session.ChooseConnector(null, null, null);
            Draft.Clear();
            Draft.Defaults();
            drawChoice = Entity.Null;
            Design.Switch(mode);
            ApplyPreferences();
            RefreshDesign();
        }

        private IEnumerable BuildRoad(JObject op, JObject step, bool apply, bool map)
        {
            int validation = validationNumber;
            ConfigureIntent(op, step);
            RefreshDesign();
            // Wait for the same stable temporary geometry and fork retries as a click.
            for (int i = 0; validation == validationNumber; ++i)
            {
                yield return null;
                if ((i > 2 && plan == null && !roadChanged && revision == Session.Revision) || i > 120)
                    throw new InvalidOperationException(FirstReason(BuildStatus, Draft.Message, Session.Error, Design.Message));
            }
            step["status"] = BuildStatus;
            step["warning"] = RoutingNote;
            step["cost"] = BuildCost;
            step["sections"] = plan?.NativeCount;
            if (plan?.Layout == true) step["modelDelta"] = ModelDelta(op);
            if (ExceedsGrade) step["maxGrade"] = Steepest;
            step["review"] = NeedsReview;
            if (NeedsReview)
            {
                var changes = new JArray();
                foreach (var change in impact.Changes)
                {
                    var item = new JObject { ["id"] = EntityKey(change.Id), ["change"] = change.Kind.ToString() };
                    if (EntityManager.HasComponent<PrefabRef>(change.Id))
                        item["name"] = AssetName(EntityManager.GetComponentData<PrefabRef>(change.Id).m_Prefab);
                    changes.Add(item);
                }
                step["affected"] = changes;
            }
            if (Session.Loop)
            {
                step["radius"] = Session.Radius;
                step["clearance"] = Session.Clearance;
            }
            if (!CanBuild)
            {
                InspectErrors(step);
                throw new InvalidOperationException(FirstReason(BuildStatus, Session.Error, Design.Message));
            }
            if (apply && NeedsReview && (bool?)op["allowSideEffects"] != true)
                throw new InvalidOperationException("Review the changes to nearby assets first. " + RoutingNote);
            var expected = new List<(Entity type, Bezier4x3 curve)>();
            for (int i = 0; i < geometry.Count; ++i)
            {
                var e = geometry.Roads[i];
                expected.Add((EntityManager.GetComponentData<PrefabRef>(e).m_Prefab,
                    EntityManager.GetComponentData<Curve>(e).m_Bezier));
            }
            if (expected.Count > 0)
            {
                if (map) step["alignment"] = PreviewCurves();
                if (map && plan.Layout) step["laneGeometry"] = LaneGeometry(geometry.Roads, geometry.Count);
                if (map && plan.Layout) step["supports"] = LayoutSupports(geometry.Roads, geometry.Count, true);
                InspectNetwork(step, geometry.Roads, geometry.Count, plan.Layout || plan.Junction);
                CheckBuildings(step);
                step["start"] = Position(expected[0].curve.a);
                step["end"] = Position(expected[expected.Count - 1].curve.d);
            }
            if (apply)
            {
                bool trace = plan.Layout || plan.Junction;
                var ends = step["supports"] == null ? null : NewEnds();
                int before = applicationNumber;
                PlannerCommand(NeedsReview ? "confirm-" + ReviewRevision : "build");
                yield return null;
                if (applicationNumber == before)
                    throw new InvalidOperationException("Preview changed before Apply. " + BuildStatus + " " + RoutingNote);
                step["applied"] = true;
                layout = null;
                for (int i = 0; i < 4; ++i) yield return null;
                var ids = expected.Count == 0 ? new List<Entity>() : MatchBuilt(expected);
                if ((string)op["kind"] == "remove")
                {
                    foreach (string key in op["edges"])
                    {
                        if (TryResolveSection(key))
                            throw new InvalidOperationException($"Section {key} is still present. Survey before continuing.");
                    }
                    step["removed"] = step["removing"];
                }
                step["edges"] = new JArray(ids.ConvertAll(EntityKey));
                if (ids.Count != expected.Count)
                    throw new InvalidOperationException($"Applied, but found {ids.Count} of {expected.Count} sections. Survey before retrying.");
                if (trace)
                {
                    var built = new JObject();
                    InspectNetwork(built, ids, ids.Count, true, true);
                    if (map && step["laneGeometry"] != null)
                    {
                        built["laneGeometry"] = LaneGeometry(ids, ids.Count);
                        step.Remove("laneGeometry");
                    }
                    if (ends != null) RecordSupports(built, ids, ends, (bool?)op["seatSupports"] == true);
                    step["built"] = built;
                }
            }
            layout = null;
        }

        private static string FirstReason(params string[] reasons) =>
            Array.Find(reasons, s => !string.IsNullOrWhiteSpace(s)) ?? "No buildable preview. Check the selected points.";

        // Compare against the game's actual preview, including its subdivisions.
        private List<Entity> MatchBuilt(List<(Entity type, Bezier4x3 curve)> expected)
        {
            var found = new List<Entity>();
            using var ids = networks.ToEntityArray(Allocator.Temp);
            var candidates = new PlacementIndex();
            foreach (var id in ids)
                candidates.Add(EntityManager.GetComponentData<Curve>(id).m_Bezier.a.xz, id);
            foreach (var target in expected)
            {
                var match = candidates.Take(target.curve.a.xz, id =>
                {
                    if (EntityManager.GetComponentData<PrefabRef>(id).m_Prefab != target.type) return false;
                    var actual = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                    return JoinPoint.SameHorizontal(actual, target.curve) &&
                        math.abs(actual.a.y - target.curve.a.y) < .3f && math.abs(actual.d.y - target.curve.d.y) < .3f;
                });
                if (match != Entity.Null) found.Add(match);
            }
            return found;
        }
    }
}
