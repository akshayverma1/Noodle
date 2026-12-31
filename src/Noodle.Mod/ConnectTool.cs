using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.InputSystem;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool : ToolBaseSystem
    {
        public override string toolID => "Noodle.Connect";
        // A selected construction type belongs to the panel. Publishing it as
        // the active vanilla prefab opens the road palette over the map.
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab)
        {
            if (!Active || !(prefab is RoadPrefab || prefab is TrackPrefab || prefab is PathwayPrefab) ||
                !prefabs.TryGetEntity(prefab, out var entity)) return false;
            if (Drawing && Highways.Find(entity) != null)
            {
                drawChoice = entity;
                FollowDrawDepth();
                RefreshDesign();
                return true;
            }
            var choice = Highways.Find(entity);
            if (Design.Active || choice == null || choice.Track != (Session.A?.Track ?? TrackTypes.None) ||
                choice.Path != (Session.A?.Path == true)) return false;
            if (choice.Path && (Session.A.Count != choice.Lanes || Session.A.Opposite != choice.Back)) return false;
            ChooseConnector(choice);
            return true;
        }
        internal readonly HighwayCatalog Highways = new HighwayCatalog();
        private PrefabSystem prefabs;
        private EntityQuery roadTypes;
        private PrefabBase priorSelection;
        private bool roadChanged, resume;
        internal readonly ConnectSession Session = new ConnectSession(fitAtContacts: true);
        internal readonly NetworkDesign Design = new NetworkDesign();
        internal Repick Replacing { get; private set; }
        private bool ReplacingStart => Replacing == Repick.A;
        private HighwayPick Anchor => ReplacingStart ? Design.EndPick : Design.Pick;
        private bool PickStart => ReplacingStart || Session.A == null;
        internal bool Active => m_ToolSystem.activeTool == this;
        // Take over the map and restore the draft only after a tool is chosen.
        internal bool ToolbarOnly { get; private set; }
        internal bool Visible => ToolbarOnly || Active;
        internal bool Editing;
        internal int AboutToken;
        internal string Hint { get; private set; } = "";
        internal bool Comb { get; private set; }
        private float CombHeight(ConnectPath path)
        {
            if (!Comb || path == null) return 0;
            var p = path.At(path.Length / 2);
            return math.clamp(GripSize(new float3((float)p.X, (float)p.Z, -(float)p.Y)) * 6.5f, 22f, 84f);
        }
        internal bool Advanced { get; private set; }
        internal bool Profiles { get; private set; }
        internal bool Snap { get; private set; } = true;
        internal bool SnapAxis { get; private set; } = true;
        private HighwayLanes magnet;
        internal readonly AnarchyBridge Anarchy = new AnarchyBridge();
        internal void RefreshAnarchy()
        {
            if (Anarchy.Refresh()) SyncAnarchy();
        }
        private void SyncAnarchy()
        {
            Session.SetAnarchy(Anarchy.Enabled);
            Design.Anarchy = Anarchy.Enabled;
            Design.ResetAutomaticGap();
            RefreshDesign();
        }
        private OverlayRenderSystem overlay;
        private ToolOutputBarrier output;
        private TerrainSystem terrain;
        private EntityQuery definitions, temporary, previewSurfaces, toolErrors, rejectedSupports;
        private float? revealStarted;
        private CitySystem city;
        private Game.City.CityConfigurationSystem config;
        private ConnectPath preview;
        private ConnectPath guide;
        private ConnectSession aimSession;
        private HighwayCatalog.Entry guideType;
        private NetworkDesign aimDesign;
        private RoadPlan hoverPlan;
        private bool hoverSubmitted;
        private int stillFrames;
        private HighwayLanes aimed;
        private string aimHint;
        private RoadPlan plan;
        internal RoadPlan Submitted => Active ? plan ?? (hoverSubmitted ? hoverPlan : null) : null;
        private readonly PreviewGeometry geometry = new PreviewGeometry();
        private readonly PreviewLinks links = new PreviewLinks();
        internal string RoutingNote { get; private set; } = "";
        private readonly PreviewImpact impact = new PreviewImpact();
        internal bool NeedsReview => CanBuild && impact.RequiresConsent;
        internal int HistoryReview => replay != null && CanBuild && !commitOnValidation ? (replayForward ? 1 : -1) : 0;
        internal int ReviewRevision => NeedsReview || HistoryReview != 0 ? impact.Revision : 0;
        private int confirmedRevision;
        internal ConnectPath DisplayPath => Drawing ? Draft.Path : Design.Active ? Design.Path :
            plan?.Reference != null && preview == Session.Path ? plan.Reference : Session.Path;
        internal HighwayCatalog.Entry SourceType(HighwayLanes road) => road != null && EntityManager.HasComponent<PrefabRef>(road.Edge)
            ? Highways.Find(EntityManager.GetComponentData<PrefabRef>(road.Edge).m_Prefab) : null;
        internal HighwayCatalog.Entry Connector => Highways.Connector(Session, SourceType(Session.A), SourceType(Session.B));
        internal int ExitLane => plan?.Start?.RampLane ?? 0;
        internal int MergeLane => plan?.End?.RampLane ?? 0;
        internal int FirstLaneA => plan?.Start?.OpenGroup + 1 ?? 0;
        internal int FirstLaneB => plan?.End?.OpenGroup + 1 ?? 0;
        // The live step is shared. Leave it alone when resetting a tool
        // without an elevation control, such as Smooth or Parallel.
        private bool StepEdited => Draft.Step != DefaultElevationStep && (Design.Mode switch
        {
            WorkMode.Connect => Session.Loop || Session.B != null && Session.ByHeight,
            WorkMode.Draw => Draft.AutoGrade || !Draft.First.Attached || Draft.ByHeight,
            WorkMode.Move => Design.Pick != null && !Design.Adjusting,
            WorkMode.Slope => Design.SlopeMode != SlopeShape.Between && (Design.ByHeight || Design.LimitActive),
            WorkMode.Split or WorkMode.Divide or WorkMode.Merge => Design.Pick != null && !Design.AwaitingEnd && Design.ByHeight,
            _ => false
        });
        internal bool CanReset => !MoveBusy && (StepEdited ||
            (Drawing ? Draft.CanResetValues : Design.Active ? Design.CanResetValues : Session.CanResetValues));
        private bool buildRequested, cancelRequested, initialClear;
        // Only a deliberate action can commit a not-yet-submitted shape.
        // This flag travels through exactly one preparation and validation.
        private bool commitOnValidation;
        private int frames, revision;
        public string BuildStatus { get; private set; } = "";
        public int BuildCost { get; private set; } = -1;
        public bool CanBuild { get; private set; }
        public float CursorFraction { get; set; } = -1;

#if NOODLE_SMOKE
        internal System.Action<string> Practice;
        internal System.Action ContinueBatch;
        internal bool PreparingTestMap;
        internal bool Examples { get; private set; }
        internal RoadPlan TestPlan;
        internal bool NativeAllowed => GetAllowApply();
        internal RoadPlan Pending => plan;
        internal bool HasPreviewSurface => plan != null && PreviewGeometry.HasSurface(EntityManager, previewSurfaces, plan);
        internal bool ReceivedShiftClick => pressed && shiftedPress;
        internal bool ReceivedAltClick => pressed && altPress;
#endif

        internal RoadNames StreetNames { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            StreetNames = new RoadNames(World.GetOrCreateSystemManaged<Game.UI.NameSystem>());
            overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            output = World.GetOrCreateSystemManaged<ToolOutputBarrier>();
            terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            roadTypes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<NetGeometryData>(), ComponentType.ReadOnly<PlaceableNetData>() },
                Any = new[] { ComponentType.ReadOnly<RoadData>(), ComponentType.ReadOnly<TrackData>(),
                    ComponentType.ReadOnly<PathwayData>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() }
            });
            definitions = GetDefinitionQuery();
            temporary = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
            previewSurfaces = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(),
                ComponentType.ReadOnly<EdgeGeometry>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>());
            rejectedSupports = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Tools.Error>(),
                ComponentType.ReadOnly<Game.Objects.Pillar>(), ComponentType.Exclude<Deleted>());
            toolErrors = GetEntityQuery(ComponentType.ReadOnly<Game.Notifications.Icon>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Owner>(), ComponentType.Exclude<Deleted>());
            city = World.GetOrCreateSystemManaged<CitySystem>();
            config = World.GetOrCreateSystemManaged<Game.City.CityConfigurationSystem>();
            CreateModifiedClick();
            CreateSlopeOverlay();
            CreateSurvey();
        }

        private void ActivateEditor()
        {
            ToolbarOnly = false;
            if (Active) return;
            priorSelection = m_ToolSystem.activePrefab;
            m_ToolSystem.activeTool = this;
        }

        // Only recognised tool commands can activate the editor from the toolbar.
        private static WorkMode? ToolMode(string command) => command switch
        {
            "connect" => WorkMode.Connect,
            "split" => WorkMode.Split,
            "divide" => WorkMode.Divide,
            "move" => WorkMode.Move,
            "draw" => WorkMode.Draw,
            "smooth" => WorkMode.Smooth,
            "merge" => WorkMode.Merge,
            "slope" => WorkMode.Slope,
            "parallel" => WorkMode.Parallel,
            "supernode" => WorkMode.SuperNode,
            "site" => WorkMode.Site,
            _ => null
        };

        internal void Command(string command)
        {
            if (plannerOwnsTool && !plannerCommand && command != "cancel") return;
            if (m_ToolSystem.actionMode != GameMode.Game) return;
            if (command == "open")
            {
                if (!Active) ToolbarOnly = true;
                return;
            }
            var nextMode = ToolMode(command);
            if (ToolbarOnly && nextMode.HasValue) ActivateEditor();
            if (command == "cancel") ToolbarOnly = false;
            if (!Active || cancelRequested) return;
            if (command == "pickHeight")
            {
                if (Design.Mode == WorkMode.Move && Design.Pick != null && Design.NodeEdit == NodeAction.Move &&
                    !Design.Adjusting && !MoveBusy && !Dragging && !buildRequested)
                {
                    PickingHeight = !PickingHeight;
                    Hint = "";
                }
                return;
            }
            if (PickingHeight && command != "underground")
            {
                PickingHeight = false;
                Hint = "";
                if (command == "back") return;
            }
            if (replay != null && command != "cancel" && command != "collapse")
            {
                if (command == "back" || command == "cancelHistory") { RefreshDesign(); return; }
                if (HistoryReview == 0 || !command.StartsWith("confirm-")) return;
            }
            if (command == "collapse")
            {
                ToolbarOnly = true;
                command = "cancel";
            }
            if (EditGrades(command)) return;
            if (EditPreferences(command)) return;
            if (command == "repickA" || command == "repickB")
            {
                if (Dragging || commitOnValidation) return;
                var point = command == "repickA" ? Repick.A : Repick.B;
                bool selected = Design.Active
                    ? Design.Pair && (point == Repick.A ? Design.Pick : Design.EndPick) != null
                    : point == Repick.A ? Session.A != null && !Session.PickingSource : Session.B != null || Session.PickingSource;
                if (!selected) return;
                Replacing = Replacing == point ? Repick.None : point;
                MoveNote = "";
                RefreshDesign();
                return;
            }
            if (Replacing != Repick.None && (command == "back" || command == "reset" || command == "cancel" ||
                command == "swapEnds" || command == "flipSlope" || nextMode.HasValue || command.StartsWith("visit-")))
            {
                Replacing = Repick.None;
                RefreshDesign();
                if (command == "back") return;
            }
            if (Design.Mode == WorkMode.Move && command.StartsWith("node-"))
            {
                nodeMode = command == "node-add" ? NodeAction.Add : command == "node-remove" ? NodeAction.Remove :
                    command == "node-slide" ? NodeAction.Slide : NodeAction.Move;
                nodePress = nodeHover = hoverMove = null;
                dragging = default;
                Design.Clear();
                retuneLast = false;
                MoveNote = "";
                RefreshDesign();
                return;
            }
            if (command == "resetValues")
            {
                if (!CanReset || Dragging) return;
                bool resetStep = StepEdited;
                if (Drawing) Draft.ResetValues();
                else if (!Design.Active) Session.ResetValues();
                else
                {
                    Design.ResetValues(Highways);
                    if (Design.Mode == WorkMode.Move) { retuneLast = false; hoverMove = null; }
                    MoveNote = "";
                }
                // Restoring automatic elevation or leaving Move adjustment
                // can make the step field visible again.
                if (resetStep || StepEdited) Draft.Step = Session.ElevationStep = Design.ElevationStep = DefaultElevationStep;
                RefreshDesign();
                return;
            }
            if (command == "discardMove" && Design.Mode == WorkMode.Move)
            {
                if (!MoveBusy && (Design.Placed || Dragging)) DiscardMove();
                return;
            }
            if (command == "swapEnds" && !Design.Active && Session.B != null)
            {
                // Reverse the role of an endpoint without moving the pick.
                // At a two-way end use the lanes facing the new direction.
                HighwayLanes As(HighwayLanes pick, bool exit)
                {
                    if (pick.Along || pick.OpenOneWay) return pick;
                    var node = pick.Attachment(EntityManager, !exit);
                    return EntityManager.HasComponent<Node>(node) &&
                        HighwayLanes.TryPick(EntityManager, node, EntityManager.GetComponentData<Node>(node).m_Position,
                            out var other, out _, exit, config.leftHandTraffic) ? other : pick;
                }
                Session.SwapEnds(As(Session.B, true), As(Session.A, false));
                RefreshDesign();
                return;
            }
            if (command == "undoMove" || command == "redoMove")
            {
                ReplayEdit(command == "redoMove");
                return;
            }
            if (DesignValue.EditStep(command, "step", Draft.Step, out var step))
            {
                Session.ElevationStep = Design.ElevationStep = Draft.Step = step;
                return;
            }
            // Pause a live span before stepping back through placed points.
            if (command == "back" && Drawing && Draft.Count >= 2 && !Draft.Review) command = "finish";
            if (command == "finish" && (!Drawing || Draft.Count < 2 || Draft.Review || Dragging || Editing)) return;
            if (command == "finish" || command == "extend") lastPointTime = -1;
#if NOODLE_SMOKE
            if (Drawing && !PreparingTestMap && (command == "finish" || command == "extend" || command == "back"))
                Mod.Log.Info($"Draw input {command}, {Draft.Count} points");
#endif
            if (command == "back" || command == "cancel" || command == "reset" || nextMode.HasValue || command.StartsWith("visit-"))
            {
                nodePress = nodeHover = null;
                if (nextMode.HasValue && nextMode != Design.Mode) nodeMode = NodeAction.Move;
                dragging = default;
                drawGrip = -1;
                lastPointTime = -1;
            }
#if NOODLE_SMOKE
            if (ContinueBatch != null && command == "continueBatch") { Examples = false; ContinueBatch(); return; }
            if (Practice != null && command == "examples") { Examples = !Examples; return; }
            if (Practice != null && command.StartsWith("visit-"))
            {
                Examples = false;
                Session.Reset();
                Draft.Clear();
                Design.Switch(WorkMode.Connect);
                ApplyPreferences();
                RefreshDesign();
                Practice(command.Substring(6));
                return;
            }
#endif
            bool confirm = command.StartsWith("confirm-");
            if (confirm)
            {
                if ((!NeedsReview && HistoryReview == 0) || !int.TryParse(command.Substring(8), out int revisionShown) || revisionShown != ReviewRevision) return;
                command = Drawing && !Draft.Review ? "buildDraw" : "build";
            }
            if (command == "buildDraw")
            {
                if (!Drawing || Draft.Review || Draft.Count < 2 || Dragging || Editing) return;
                // Only the placed points are in the validated plan. The
                // cursor extension is an overlay, never part of Apply.
                if (plan?.Drawing == null || plan.Reference != Draft.Path) return;
                command = "build";
            }
            if (command == "build")
            {
                if (CanBuild && !Dragging && preview == Session.Path && plan != null && (confirm || !NeedsReview))
                {
                    confirmedRevision = confirm ? ReviewRevision : 0;
                    buildRequested = true;
                }
            }
            else if (command == "balance" && !Design.Active && Session.B != null && Connector != null)
            {
                Session.Balance(Connector.Lanes);
                Invalidate();
            }
            else if (command == "keep" && !Design.Active)
            {
                Session.Balance(0);
                Invalidate();
            }
            else if (nextMode is WorkMode mode)
            {
                if (Design.Mode == mode) return;
                retuneLast = false;
                hoverMove = null;
                MoveNote = "";
                bool wasDrawing = Drawing;
                Design.Switch(mode);
                // During placement the game normally maps lower/raise to
                // tunnel view on non-network tools. Draw owns elevation.
                allowUnderground = !Drawing && mode != WorkMode.Site;
                if (wasDrawing || !allowUnderground) ChangeView(false);
                Session.Reset();
                Draft.Clear();
                Draft.Defaults(keepIntersections: true);
                ApplyPreferences();
                RefreshDesign();
            }
            else if (!Design.Active && command.StartsWith("road-"))
            {
                if (int.TryParse(command.Substring(5), out int index) && index >= 0 && index <= Highways.Entries.Count)
                    ChooseConnector(Highways.At(index));
            }
            else if (command == "cancel" || command == "back" && !(Drawing ? Draft.Back() : Design.Active ? Design.Back() : Session.StepBack()))
            {
                if (command == "back") ToolbarOnly = true;
                cancelRequested = true;
                buildRequested = false;
            }
            else if (command == "back")
            {
                if (Drawing) FollowDrawDepth();
                RefreshDesign();
            }
            else if (command == "comb") Comb = !Comb;
            else if (command == "underground") ChangeView(!Underground);
            else if (command == "snap")
            {
                // Level handles can snap independently of road and endpoint picking.
                if (Design.Mode == WorkMode.Slope) { Design.SnapSlope = !Design.SnapSlope; return; }
                Snap = !Snap;
                Design.FreePointer = !Snap;
                magnet = null;
                drawMagnet = default;
                if (Drawing && Draft.Intersections) RefreshDesign();
            }
            else if (command == "snapAxis") { SnapAxis = !SnapAxis; drawAim = null; }
            else if (command == "advanced") Advanced = !Advanced;
            else if (command == "profiles") { Profiles = !Profiles; CursorFraction = -1; }
            else if (Drawing)
            {
                if (DesignValue.Read(command, out var field, out double number) && field == "drawRoad")
                    drawChoice = Highways.At(DesignValue.Whole(number, 0, Highways.Entries.Count))?.Prefab ?? Entity.Null;
                else if (command == "intersections-off")
                {
                    var heights = terrain.GetHeightData(true);
                    Draft.Edit(command, at => TerrainUtils.SampleHeight(ref heights, at));
                }
                else Draft.Edit(command);
                if (command == "defaults") ApplyPreferences();
                if (command.StartsWith("height") || command.StartsWith("set-height:") ||
                    command.StartsWith("set-drawRoad:") || command == "defaults") FollowDrawDepth();
                RefreshDesign();
            }
            else if (Design.Active)
            {
                if (Design.Mode == WorkMode.Move)
                {
                    if (command.StartsWith("set-stiffness:") || command.StartsWith("stiffness")) StartRetune();
                    else if (command == "spread" || command == "single" || command == "whole" ||
                             command == "defaults" || command.StartsWith("set-reach:") || command.StartsWith("reach"))
                    {
                        if (Design.Adjusting) Design.DiscardMove();
                        retuneLast = false;
                    }
                }
                if (command == "reset")
                {
                    if (Design.Adjusting) Design.DiscardMove();
                    Design.Clear();
                    retuneLast = false;
                    MoveNote = "";
                }
                else Design.Edit(command, Highways);
                if (command == "defaults") ApplyPreferences();
                if (Design.Adjusting && Design.Stiffness == Design.Recent.Stiffness) Design.DiscardMove();
                RefreshDesign();
            }
            else
            {
                Session.Edit(command, DisplayPath);
                if (command == "reset") MoveNote = "";
                if (command == "defaults" || command == "reset") ApplyPreferences();
                Invalidate();
            }
        }

        private void ChooseConnector(HighwayCatalog.Entry choice)
        {
            Session.ChooseConnector(choice, SourceType(Session.A), SourceType(Session.B));
            if (Connector is HighwayCatalog.Entry connector) Session.ResizeLaneChanges(connector.Lanes);
            RefreshDesign();
        }

        private void RefreshDesign()
        {
            PickingHeight = false;
            Hint = "";
            roadChanged = true;
            Invalidate();
        }

        internal void PickNetwork(HighwayPick selected)
        {
            if (!CanEndRun(selected)) return;
            int held = Design.Mode == WorkMode.Move && !selected.Interior ?
                System.Array.FindIndex(Design.Selection, p => p.Node == selected.Node) : -1;
            if (held >= 0 && Design.Selection.Length > 1)
            {
                var nodes = (HighwayPick[])Design.Selection.Clone();
                nodes[held] = nodes[0];
                nodes[0] = selected;
                Design.SelectNodes(nodes);
            }
            else Design.Select(selected, ReplacingStart);
            Replacing = Repick.None;
            Design.FreePointer = !Snap;
            retuneLast = false;
            MoveNote = "";
            RefreshDesign();
        }

        internal void ToggleMoveNode(HighwayPick selected)
        {
            if (Design.Mode != WorkMode.Move || Design.Placed || Editing || MoveBusy || Dragging) return;
            if (selected.Interior)
            {
                MoveNote = "Shift-click an existing node. Drag between nodes to create a new one.";
                return;
            }
            var nodes = new System.Collections.Generic.List<HighwayPick>(Design.Selection);
            int index = nodes.FindIndex(p => p.Node == selected.Node);
            if (index < 0) nodes.Insert(0, selected);
            else nodes.RemoveAt(index);
            Design.SelectNodes(nodes.ToArray());
            Design.FreePointer = !Snap;
            retuneLast = false;
            MoveNote = "";
            hoverMove = null;
            RefreshDesign();
        }

        internal void PlaceNetwork(float3 point)
        {
            Design.Place(point);
            RefreshDesign();
        }

        private void Invalidate()
        {
            handleCount = 0;
            magnet = null;
            aimed = null;
            aimSession = null;
            aimDesign = null;
            drawAim = null;
            hoverPlan = null;
            stillFrames = 0;
            guide = null;
            CanBuild = buildRequested = commitOnValidation = false;
            confirmedRevision = 0;
            impact.Begin();
            impact.Finish();
            replay = null;
            links.Reset();
            ResetGradeCheck();
            BuildStatus = "";
            BuildCost = -1;
            RoutingNote = "";
            CursorFraction = -1;
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            ResetPlanner();
            StreetNames.Clear();
            ChangeView(false);
            // An ECS entity is only meaningful in the city that supplied it.
            ClearHistory();
            Replacing = Repick.None;
            nodeMode = NodeAction.Move;
            nodePress = nodeHover = null;
            ToolbarOnly = false;
            Session.Reset();
            Design.Switch(WorkMode.Connect);
            Draft.Clear();
            Draft.Defaults();
            drawChoice = Entity.Null;
            Session.ChooseConnector(null, null, null);
            priorSelection = null;
            Comb = Profiles = Advanced = resume = false;
            Invalidate();
        }

        private void RefreshCatalog()
        {
            // New unlocks and Road Builder edits may reorder the picker.
            // Restore explicit choices by prefab, never by an old list index.
            var old = new Entity[Highways.Entries.Count + 1];
            foreach (var road in Highways.Entries) old[road.Index] = road.Prefab;
            int Remap(int id) => id > 0 && id < old.Length ? Highways.Find(old[id])?.Index ?? 0 : 0;
            Highways.Refresh(EntityManager, prefabs, roadTypes, GetBufferLookup<NetSubSection>(true),
                GetBufferLookup<NetSectionPiece>(true), GetComponentLookup<NetPieceData>(true),
                GetComponentLookup<NetVertexMatchData>(true), config.leftHandTraffic);
            Session.RemapChoices(Remap);
            Design.FirstChoice = Remap(Design.FirstChoice);
            Design.SecondChoice = Remap(Design.SecondChoice);
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            ToolbarOnly = false;
            ApplyPreferences();
            allowUnderground = !Drawing;
            Anarchy.Enter(World, toolID);
            SyncAnarchy();
            Builder.Enter(World);
            RefreshCatalog();
            // A paused draft can outlive road edits made with other tools.
            // Recompute reachability when the player comes back to the draft.
            if (Design.EditingRun && Design.Pick != null)
            {
                Design.ClearRoutes();
                targetStart = null;
            }
            if (!resume && Drawing) TrySetPrefab(priorSelection);
            priorSelection = null;
            roadChanged = true;
            initialClear = true;
            hoverSubmitted = false;
            applyMode = ApplyMode.Clear;
            doublePressEvent = false;
            lastPointTime = -1;
            pressEvent = releaseEvent = null;
            modifiedEvent = null;
            modifiedClick.Enable();
            applyAction.onInteraction += RecordPointer;
            applyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;
            Mod.Log.Info("Noodle editor active");
        }

        protected override void OnStopRunning()
        {
            plannerOwnsTool = false;
            Replacing = Repick.None;
            ReleaseTargets();
            FlushSettings();
            applyAction.onInteraction -= RecordPointer;
            modifiedClick.Disable();
            nodePress = nodeHover = null;
            modifiedEvent = null;
            pressEvent = releaseEvent = null;
            hoverMove = null;
            applyMode = ApplyMode.Clear;
            cancelRequested = false;
            Editing = false;
            PickingHeight = false;
            AboutToken = 0;
            preview = null;
            dragging = default;
            drawGrip = -1;
            drawMagnet = default;
            // Keep only the editable draft. Native preview entities, costs,
            // pressed buttons and pending builds must never survive dismissal.
            resume = true;
            plan = null;
            hoverSubmitted = false;
            MoveNote = "";
            Invalidate();
            Hint = "";
            base.OnStopRunning();
            Mod.Log.Info("Noodle preview cleared");
        }

        protected override void OnDestroy()
        {
            ReleaseTargets();
            modifiedClick?.Dispose();
            base.OnDestroy();
        }

        internal bool Underground { get; private set; }

        public override void SetUnderground(bool underground)
        {
            if (!Drawing) ChangeView(underground);
        }

        private void ChangeView(bool underground)
        {
            Underground = underground;
            requireUnderground = underground;
            magnet = null;
            drawMagnet = default;
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = Design.Mode == WorkMode.Site ? TypeMask.Terrain :
                Drawing ? TypeMask.Terrain | (Snap || Draft.Intersections ? TypeMask.Net : 0) :
                PickingHeight ? TypeMask.Net | TypeMask.StaticObjects : TypeMask.Net;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.TrainTrack | Layer.SubwayTrack | Layer.TramTrack | Layer.Pathway;
            if (Underground) m_ToolRaycastSystem.collisionMask = Game.Common.CollisionMask.Underground;
        }

        // Return true when a pending edit consumed the key and the tool
        // should refresh its preview without handling another map click.
        internal bool HandleCancel(bool escape)
        {
            if (!Active || Editing || cancelRequested || escape && AboutToken != 0) return false;
            if (plannerOwnsTool) { Command("cancel"); return false; }
            if (PickingHeight && (escape || m_HasFocus)) Command("back");
            else if (replay != null && (escape || m_HasFocus)) RefreshDesign();
            else if (Replacing != Repick.None && (escape || m_HasFocus)) Command("back");
            else if (Design.Mode == WorkMode.Move && (Dragging || Design.Placed)) DiscardMove();
            else if (Design.Mode == WorkMode.Move && nodeMode != NodeAction.Move) Command("node-move");
            else
            {
                if (escape) Command("collapse");
                else if (m_HasFocus) Command("back");
                return false;
            }
            pressed = false;
            return true;
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            applyMode = ApplyMode.None;
            handleCount = 0;
            if (!Active) return inputDeps;
            ConfirmEdit();
            CheckSettings();
            RefreshAnarchy();
            SamplePointer();
            bool escape = !Editing && Keyboard.current?.escapeKey.wasPressedThisFrame == true &&
                          !Game.Input.InputManager.instance.hasInputFieldFocus;
            if ((escape || cancelAction.WasPressedThisFrame()) && HandleCancel(escape))
                return UpdatePlan(inputDeps);
            if (cancelRequested)
            {
                Invalidate();
                applyMode = ApplyMode.Clear;
                m_ToolSystem.activeTool = m_DefaultToolSystem;
                return DestroyDefinitions(definitions, output, inputDeps);
            }
            if (initialClear)
            {
                initialClear = false;
                applyMode = ApplyMode.Clear;
                return DestroyDefinitions(definitions, output, inputDeps);
            }
            if (plannerOwnsTool)
            {
                if (!mailbox.Current) { buildRequested = commitOnValidation = false; return inputDeps; }
                return siteEdit != null ? UpdateSiteEdit(inputDeps) : UpdatePlan(inputDeps);
            }
            // Panel edits can arrive while the map is unfocused.
            // Drop stale picks before either path can prepare a preview.
            if (Design.Active && !Drawing && replay == null && !commitOnValidation) RefreshSelection();
#if NOODLE_SMOKE
            if (PreparingTestMap)
            {
                if (TestBranches != null) return RemoveTestBranches(inputDeps);
                if (TestRestore != null) return RestoreTestSection(inputDeps);
                inputDeps = UpdatePlan(inputDeps);
                if (ShowTestPreview) DrawTestPreview();
                return inputDeps;
            }
#endif
            if (!m_HasFocus)
            {
                if (nodePress != null) DiscardMove();
                magnet = null;
                hoverMove = null;
                dragging = default;
                drawGrip = -1;
                // A panel edit already accepted by the tool still needs its
                // preview. Ignore map input while unfocused, including any
                // outstanding click. Only an accepted action may apply a plan.
                pressed = false;
                inputDeps = UpdatePlan(inputDeps);
                if (Design.Mode == WorkMode.Slope && replay == null) CollectHandles();
                return inputDeps;
            }

            if (commitOnValidation || replay != null) return UpdatePlan(inputDeps);
            if (Design.Mode == WorkMode.Site) return UpdateSiteBrush(inputDeps);
            if (Design.Mode == WorkMode.SuperNode) return UpdateJunction(inputDeps);
            if (Drawing) return UpdateDrawing(inputDeps);
            if (Design.Active) return UpdateNetwork(inputDeps);
            if (Session.A?.IsCurrent(EntityManager) == false)
            {
                Replacing = Repick.None;
                Session.Reset("The road at A changed. Pick a new start.");
                ApplyPreferences();
            }
            else if (Session.B?.IsCurrent(EntityManager) == false)
            {
                Replacing = Repick.None;
                Session.StepBack("The road at B changed. Pick another end.");
            }

            HighwayLanes hover = null;
            Hint = "";
            if (!UpdateHandles() && (Session.B == null || Replacing != Repick.None) && OverMap)
            {
                if (TryHover(out hover, out var error))
                {
                    // The pointer is normally still over A just after
                    // selecting it. Do not draw a second target or show
                    // an error for B on top of the selection.
                    if (Replacing != Repick.None && Session.DestinationError(hover, Replacing) is string issue)
                    {
                        hover = null;
                        Hint = issue;
                    }
                    else if (Replacing == Repick.None && Session.UsesStart(hover))
                    {
                        hover = null;
                        Hint = Session.PickingSource ? "B · Selected destination" : Session.A.AtJunction ? "A · Selected junction" :
                            Session.A.Path ? "A · Selected path point" : Session.A.Rail ? "A · Selected track point" : "A · Selected exit";
                    }
                    else
                    {
                        Aim(hover);
                        if (pressed)
                        {
                            MoveNote = "";
                            Session.Pick(hover, Replacing);
                            Replacing = Repick.None;
                            roadChanged = true;
                            Invalidate();
                            hover = null;
                            Hint = "";
                        }
                    }
                }
                else Hint = error;
            }
            magnet = Snap && hover != null && !hover.Along &&
                hover.Attachment(EntityManager, PickAsExit(hover, PickStart)) != Entity.Null ? hover : null;

            inputDeps = UpdatePlan(inputDeps);
            inputDeps = HoverPreview(inputDeps, hover != null && guide != null);
            if (Session.A == null && hover == null) return inputDeps;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            if (hover != null) PreviewOverlay.NodeTargets(buffer, EntityManager, hover.Edge, hover);
            PreviewOverlay.Draw(buffer, Session, hover, CombHeight(DisplayPath), CursorFraction,
                Replacing == Repick.None ? DisplayPath : null, hover != null ? guide : null,
                Connector, guideType, NativeBlend(hover != null), plan, Replacing);
            DrawHandles(buffer);
            return inputDeps;
        }

        private static bool PickAsExit(HighwayLanes road, bool first) =>
            road.OpenOneWay ? !road.DestinationEnd : first;

        private bool TryHover(out HighwayLanes road, out string error)
        {
            bool first = PickStart;
            if (GetRaycastResult(out Entity entity, out RaycastHit hit) && entity != Entity.Null &&
                EntityManager.Exists(entity) && !EntityManager.HasComponent<Temp>(entity))
            {
                if (!EntityManager.HasComponent<Edge>(entity) && !EntityManager.HasComponent<Node>(entity) &&
                    EntityManager.HasComponent<Edge>(hit.m_HitEntity)) entity = hit.m_HitEntity;
                if (cameras.TryGetViewer(out var view))
                {
                    var camera = view.camera;
                    var pointer = camera.ScreenPointToRay(pressed ? pressScreen : cursorScreen);
                    float radius = camera.orthographic ? .03f * camera.orthographicSize :
                        .03f * math.tan(math.radians(.5f * camera.fieldOfView)) *
                        math.distance((float3)pointer.origin, hit.m_HitPosition);
                    return TryRoadHover(entity, hit.m_HitPosition, pointer.origin, pointer.direction, radius,
                        first, out road, out error);
                }
                return HighwayLanes.TryPick(EntityManager, entity, hit.m_HitPosition,
                    out road, out error, first, config.leftHandTraffic, Snap);
            }

            // Carry a highlighted open end or taper across a small miss
            // at the edge of the pavement. A direct road hit always wins.
            error = "";
            road = null;
            if (!Snap) return false;
            if (magnet != null && magnet.IsCurrent(EntityManager) && magnet.Attachment(EntityManager, PickAsExit(magnet, first)) != Entity.Null &&
                CursorAt(pressed ? pressScreen : cursorScreen, At(magnet.Pose(magnet.NearestLane)), out var at) &&
                magnet.SnapDistance(at, PickAsExit(magnet, first)) <= HighwayLanes.SnapMetres)
            {
                road = magnet;
                return true;
            }

            // If the cursor approached from grass, there is no previous
            // highlight. Keep the normal network raycast for direct hits.
            if (!cameras.TryGetViewer(out var viewer)) return false;
            var data = terrain.GetHeightData(true);
            var line = ToolRaycastSystem.CalculateRaycastLine(viewer.camera);
            if (!TerrainUtils.Raycast(ref data, line, false, out float t, out _, out _)) return false;
            return TryNearContact(math.lerp(line.a, line.b, t), first, out road);
        }

        // A continuous road usually raycasts as an edge right up to the
        // seam. Test its node centres on the pointer ray before accepting
        // a free point on the lane. Respect the hit road and its level.
        internal bool TryRoadHover(Entity entity, float3 hit, float3 origin, float3 direction,
            float radius, bool first, out HighwayLanes road, out string error)
        {
            var em = EntityManager;
            float3 Project(float y)
            {
                if (math.abs(direction.y) < .0001f) return hit;
                float t = (y - origin.y) / direction.y;
                return t > 0 ? origin + direction * t : hit;
            }
            if (em.HasComponent<Node>(entity)) hit = Project(em.GetComponentData<Node>(entity).m_Position.y);
            else if (Snap && em.HasComponent<Edge>(entity) &&
                HighwaySection.TryNearestEnd(em, entity, hit, out var node, out var centre, out var far))
            {
                var projected = Project(centre.y);
                if (HighwayLanes.InNodeRange(centre, far, hit, projected, radius) &&
                    HighwayLanes.TryConnectNode(em, node, projected, first, config.leftHandTraffic, out road))
                {
                    error = "";
                    return true;
                }
            }
            return HighwayLanes.TryPick(em, entity, hit, out road, out error, first, config.leftHandTraffic, Snap);
        }

        internal bool TryNearContact(float3 hit, bool first, out HighwayLanes road)
        {
            HighwayLanes nearest = null;
            float best = HighwayLanes.SnapMetres;
            NearbyRoads(hit, edge =>
            {
                if (!HighwayLanes.TryPick(EntityManager, edge, hit, out var candidate, out _, first, config.leftHandTraffic) ||
                    candidate.Along || candidate.Attachment(EntityManager, PickAsExit(candidate, first)) == Entity.Null ||
                    (!first || Replacing != Repick.None) && Session.DestinationError(candidate, Replacing) != null) return;
                float distance = candidate.SnapDistance(hit, PickAsExit(candidate, first));
                if (!(distance <= best)) return;
                best = distance;
                nearest = candidate;
            });
            road = nearest;
            return road != null;
        }

        private void NearbyRoads(float3 at, System.Action<Entity> visit, float3? far = null)
        {
            if (!math.all(math.isfinite(at))) return;
            var tree = World.GetExistingSystemManaged<Game.Net.SearchSystem>().GetNetSearchTree(true, out var writer);
            writer.Complete();
            using (var list = new NativeList<Entity>(Allocator.Temp))
            {
                float2 other = (far ?? at).xz;
                var box = new Colossal.Mathematics.Bounds2(math.min(at.xz, other) - HighwayLanes.SnapMetres,
                    math.max(at.xz, other) + HighwayLanes.SnapMetres);
                var query = new ElevationProfile.Nearby { Box = box, Roads = list };
                tree.Iterate(ref query);
                foreach (var edge in list)
                    if (EntityManager.HasComponent<Edge>(edge) &&
                        (EntityManager.HasComponent<Road>(edge) || Pathway.IsEdge(EntityManager, edge) || EntityManager.HasComponent<PrefabRef>(edge) &&
                         TrackGeometry.Supported(TrackGeometry.Kind(EntityManager, EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab))) &&
                        !EntityManager.HasComponent<Temp>(edge) && !EntityManager.HasComponent<Deleted>(edge)) visit(edge);
            }
        }

        private void Aim(HighwayLanes road)
        {
            if (Session.A == null || Replacing != Repick.None && Session.B == null)
            {
                if (Replacing != Repick.None) { Hint = $"Click to move {Replacing} here."; return; }
                string location = road.Transition?.Continuous == true ? "Snapped to node" :
                    road.Transition != null ? $"Snapped to {road.Count} → {road.Transition.Through} lanes" :
                    road.Station != 0 && road.Station != 1
                    ? road.NearestLane > 1 && road.NearestLane < road.Count ? "Use an outside lane for a ramp" : "Along road"
                    : road.DestinationEnd ? "Open destination" : road.FreeNode(EntityManager, true) != Entity.Null ? "Open exit" : "Pick the exit end for A";
                guide = null;
                Hint = road.AtJunction ? "Start at this junction" : road.Path ? "Start here on the path" : road.Rail ? "Start here on the track" :
                    $"Lane {road.NearestLane} of {road.Count} · {location}";
                return;
            }
            if (aimed != null && aimed.Edge == road.Edge && aimed.NearestLane == road.NearestLane &&
                aimed.JunctionNode == road.JunctionNode &&
                aimed.Transition?.Node == road.Transition?.Node &&
                math.abs(aimed.Station - road.Station) < .001f &&
                aimed.Curve(aimed.NearestLane).Equals(road.Curve(road.NearestLane)))
            {
                Hint = aimHint;
                return;
            }
            aimed = road;
            stillFrames = 0;
            hoverPlan = null;
            var trial = Session.Candidate(road, Replacing);
            trial.AutoGradeLimit = road.Path ? double.PositiveInfinity : GradeLimit(road.Rail);
            guide = null;
            string error = !trial.CanAlign ? trial.Error :
                RoadPlan.Align(EntityManager, trial, Highways, out guideType, out _, out _, out guide);
            aimSession = string.IsNullOrEmpty(error) ? trial : null;
            string target = road.AtJunction ? "Junction" : road.Path ? "Path point" : road.Rail ? "Track point" : road.Transition?.Continuous == true ?
                $"Snapped to node · Lane {road.NearestLane}" : road.Transition == null ? $"Lane {road.NearestLane}" :
                $"Snapped to {road.Transition.Through} → {road.Count} lanes · Lane {road.NearestLane}";
            Hint = aimHint = aimSession == null ? error :
                $"{target} · {guide.Length:F0} m long · {guideType.Width:0.#} m wide";
        }

        private void SubmitPreview(RoadPlan next)
        {
            revealStarted = null;
            next.Submit(EntityManager, output.CreateCommandBuffer());
        }

        // A placed draft can coexist with a cursor extension that has no
        // game mesh of its own. Only reveal the surface for the visible plan.
        private float NativeBlend(bool hover = false)
        {
            var visible = hover ? (hoverSubmitted ? hoverPlan : null) : plan;
            int age = hover ? stillFrames - 4 : frames - 2;
            if (visible == null || age < 0) return 0;
            if (previewSurfaces.IsEmptyIgnoreFilter)
            {
                revealStarted = null;
                return 0;
            }
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (!revealStarted.HasValue)
            {
                // Retry an unmatched draft at the same interval as validation.
                // A failed fit can leave only the old junction's arms on screen.
                if (visible.NativeCount == 0 && (age % 8 != 0 ||
                    !PreviewGeometry.HasSurface(EntityManager, previewSurfaces, visible))) return 0;
                revealStarted = now;
            }
            return math.smoothstep(0, .15f, now - revealStarted.Value);
        }

        // The transient mesh uses real temporary road definitions. Keep it
        // entirely separate from the validated plan that Build may consume.
        private JobHandle HoverPreview(JobHandle deps, bool show)
        {
            if (plan != null) { hoverSubmitted = false; return deps; }
#if NOODLE_SMOKE
            if (PreparingTestMap) show = false;
#endif
            if (!show || stillFrames == 0)
            {
                if (hoverSubmitted)
                {
                    applyMode = ApplyMode.Clear;
                    deps = DestroyDefinitions(definitions, output, deps);
                    hoverSubmitted = false;
                }
                if (!show) { stillFrames = 0; return deps; }
            }
            if (++stillFrames != 2) return deps;
            if (!Design.Active && aimSession != null)
                RoadPlan.Prepare(EntityManager, terrain, aimSession, Highways, out hoverPlan);
            if (Drawing && drawAim != null)
                DrawPlan.Prepare(EntityManager, terrain, drawAim, DrawType(drawAim), out hoverPlan, Snap);
            if (hoverPlan != null)
            {
                SubmitPreview(hoverPlan);
                hoverSubmitted = true;
            }
            return deps;
        }

        internal void PressNetwork(HighwayPick chosen)
        {
            if (Design.Mode == WorkMode.Move && altPress)
            {
                if (Design.Placed || Editing || MoveBusy || Dragging) return;
                if (chosen.Interior || chosen.Second == null)
                {
                    MoveNote = "Alt-click a node between two sections of the same road or track.";
                    return;
                }
                if (Design.Whole)
                {
                    MoveNote = "Switch to Elastic or Single to change a corner.";
                    return;
                }
                Design.SelectNodes(new[] { chosen });
                retuneLast = false;
                MoveNote = "";
                Design.Edit("corner", Highways);
                RefreshDesign();
                ReleaseMove(true, true);
                return;
            }
            if (Design.Mode == WorkMode.Move && shiftedPress)
            {
                ToggleMoveNode(chosen);
                return;
            }
            PickNetwork(chosen);
            if (Design.Mode == WorkMode.Move) BeginMove();
        }

        private void RefreshSelection()
        {
            if (Design.EndPick?.Current(EntityManager) == false)
            {
                Replacing = Repick.None;
                Design.Back();
                RefreshDesign();
            }
            if (Design.Pick?.Current(EntityManager) == false || !Design.SelectionCurrent(EntityManager))
            {
                Replacing = Repick.None;
                retuneLast = false;
                if (Design.Mode == WorkMode.Move && Design.Selection.Length > 1)
                {
                    var kept = System.Array.FindAll(Design.Selection, node => node.Current(EntityManager));
                    Design.SelectNodes(kept);
                    MoveNote = kept.Length == 0 ? "The selected roads changed. Select the nodes again." :
                        "A selected road changed. The remaining nodes are still selected.";
                    dragging = default;
                }
                else Design.Clear("This section changed. Pick it again.");
                RefreshDesign();
            }
        }

        private JobHandle UpdateNetwork(JobHandle inputDeps)
        {
            HighwayPick hover = null;
            Hint = "";
            if (!PickingHeight && Design.Mode == WorkMode.Move && NodeInputActive)
                return UpdateNodeInput(inputDeps);
            nodeHover = null;
            float3? sample = null;
            bool handle = PickingHeight;
            if (handle) sample = PickMoveHeight();
            else handle = UpdateHandles();
            // A short flick can end over terrain before the next net
            // raycast. Use the highlighted node if the press was on it.
            if (!handle && pressed && OverMap && Design.Mode == WorkMode.Move && (Design.Pick == null || Design.Placing) &&
                hoverMove != null && hoverMove.Current(EntityManager) &&
                CursorAt(pressScreen, hoverMove.Position, out var down) &&
                math.distance(down.xz, hoverMove.Position.xz) <= math.max(5f, hoverMove.First.Width * .5f))
            {
                PressNetwork(hoverMove);
                handle = true;
            }
            bool run = Design.EditingRun;
            if (!handle && (Design.Pick == null || Design.Placing || Design.AwaitingEnd || run || Replacing != Repick.None) && OverMap &&
                GetRaycastResult(out Entity entity, out RaycastHit hit))
            {
                string message;
                if (Design.FollowRamp && !ReplacingStart)
                    Design.TryFollowPoint(EntityManager, entity, hit.m_HitPosition, Snap, out hover, out message);
                else HighwayPick.TryPick(EntityManager, entity, hit.m_HitPosition, Design.Mode,
                    config.leftHandTraffic, out hover, out message, Design.Entry, Snap, Anchor?.First.Track,
                    Anchor?.First.Path);
                if (hover != null && run && Anchor != null)
                {
                    hover = SlopeEnd(entity, hover);
                    if (!CanEndRun(hover))
                    {
                        message = Design.RouteFromAnchor(ReplacingStart).TooLong(hover?.Node ?? Entity.Null) ?
                            $"Select up to {Noodle.Core.NativeFit.MaxSegments} sections at a time." :
                            Design.Mode == WorkMode.Slope ? $"Choose a highlighted node connected to {(ReplacingStart ? "B" : "A")}." :
                            Design.CopyBeside ? "Choose a highlighted node on the same road, track or path." :
                            "Choose a highlighted node. Leave at least one node between A and B.";
                        hover = null;
                    }
                    else message = ReplacingStart ? "Click to move A here." :
                        Design.AwaitingEnd ? "Click to set B." : "Click to move B here.";
                }
                if (hover != null && Design.Mode == WorkMode.Merge && Anchor != null && !hover.First.SameNetwork(Anchor.First))
                {
                    hover = null;
                    message = Anchor.First.NextHint;
                }
                if (hover != null && Design.Pair && !Design.FollowRamp && hover.Node == Anchor?.Node)
                {
                    hover = null;
                    message = pressed ? "Choose a different node for the other end." :
                        Design.Mode == WorkMode.Merge ? "Select the other approach." : "Select the other end of the stretch.";
                }
                Hint = message;
                if (hover != null && pressed) PressNetwork(hover);
            }
            hoverMove = Design.Mode == WorkMode.Move && (Design.Pick == null || Design.Placing) ? hover : null;
            inputDeps = UpdatePlan(inputDeps);
            bool slope = Design.Mode == WorkMode.Slope;
            bool chooseEnd = Design.Pair && Anchor != null;
            bool ghost = hover != null && Design.Mode != WorkMode.Move &&
                (Replacing != Repick.None || !run && Design.Pick == null ||
                chooseEnd && (Design.FollowRamp || hover.Node != Design.Pick.Node && hover.Node != Design.EndPick?.Node));
            var lastHover = chooseEnd && !ReplacingStart ? aimDesign?.EndPick : aimDesign?.Pick;
            if (ghost && (lastHover == null || lastHover.First.Id != hover.First.Id ||
                hover.FollowEdge != lastHover.FollowEdge || hover.Node != lastHover.Node ||
                !slope && (hover.Right != lastHover.Right || hover.Entry != lastHover.Entry) ||
                math.distancesq(hover.Position, lastHover.Position) > .04f))
            {
                aimDesign = Design.Candidate(hover, ReplacingStart);
                string message = aimDesign.Prepare(EntityManager, terrain, Highways, out hoverPlan);
                if (chooseEnd && hoverPlan == null && message.Length != 0) Hint = message;
                stillFrames = 0;
            }
            inputDeps = HoverPreview(inputDeps, ghost && Design.Mode != WorkMode.Smooth);
            var pick = (Design.Placing || ReplacingStart) && hover != null ? hover : Design.Pick ?? hover;
            bool moving = Design.Mode == WorkMode.Move;
            if (pick == null && !run && !moving) return inputDeps;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            if (moving && pick == null) return ShowSlopeNodes(buffer, inputDeps, null);
            if (Replacing != Repick.None && !ghost)
            {
                DrawHandles(buffer);
                return run ? ShowSlopeNodes(buffer, inputDeps, hover) : inputDeps;
            }
            var display = ghost ? aimDesign : Design;
            if (run && ghost && display.Path != null)
                Hint = $"{display.Path.Length:0.#} m · {display.Chain.Count} sections. Click to set {(ReplacingStart ? "A" : "B")}.";
            if (hover != null && Design.Mode == WorkMode.Split)
                PreviewOverlay.NodeTargets(buffer, EntityManager, hover.First.Id, node: hover.Node);
            if (run)
            {
                PreviewOverlay.DrawSelection(buffer, display, display.CopyBeside ? null : ghost ? hoverPlan : plan, hover, ghost,
                    CombHeight(display.Path), CursorFraction);
                if (display.CopyBeside && display.Path != null)
                    PreviewOverlay.DrawNetwork(buffer, display, display.Pick, CombHeight(display.Path), CursorFraction,
                        Highways, NativeBlend(ghost), copy: ghost ? hoverPlan : plan);
                DrawHandles(buffer);
                return ShowSlopeNodes(buffer, inputDeps, hover);
            }
            PreviewOverlay.DrawNetwork(buffer, display, pick, CombHeight(display.Path), CursorFraction,
                Highways, Design.Mode == WorkMode.Move ? 0 : NativeBlend(ghost), Design.Pick == null);
            if (sample.HasValue)
                buffer.DrawCircle(UnityEngine.Color.white, sample.Value + new float3(0, .5f, 0), GripSize(sample.Value));
            DrawHandles(buffer);
            return moving ? ShowSlopeNodes(buffer, inputDeps, hover) : inputDeps;
        }

        // Definitions create real temporary roads through the normal tool barrier.
        // Apply consumes exactly that validated preview, once, on the tool thread.
        private JobHandle UpdatePlan(JobHandle inputDeps)
        {
            if (!commitOnValidation && replay == null) CheckNewRoad();
            bool changed = revision != Session.Revision || roadChanged;
            revision = Session.Revision;
            roadChanged = false;
#if NOODLE_SMOKE
            changed |= TestPlan != null && TestPlan != plan;
#endif
            if (changed)
            {
                hoverSubmitted = false;
                applyMode = ApplyMode.Clear;
                inputDeps = DestroyDefinitions(definitions, output, inputDeps);
                bool commit = commitOnValidation;
                var recorded = replay;
                Invalidate();
                RoadBuilderNote = null;
                plan = null;
                frames = 0;
                // Keep the draft intact for cancellation. While choosing a
                // replacement only the hover preview belongs on the map.
                if (Replacing != Repick.None) return inputDeps;
                if (plannerOwnsTool && layout != null) plan = layout;
                else if (recorded != null)
                {
                    BuildStatus = recorded.Prepare(EntityManager, replayForward, Anarchy.Enabled, out plan);
                    if (plan != null) replay = recorded;
                    else MoveNote = BuildStatus;
                }
                else if (Drawing)
                {
                    SolveDraw(Draft);
                    if (Draft.Count >= 2)
                        BuildStatus = DrawPlan.Prepare(EntityManager, terrain, Draft, DrawRoad, out plan, Snap);
                }
                else if (!plannerOwnsTool && !commit && Design.Mode != WorkMode.SuperNode && Design.Mode != WorkMode.Site && autoCreateRoads &&
                    Builder.Available && RequestMissingRoad())
                {
                    BuildStatus = RoadBuilderNote;
                    return inputDeps;
                }
                else if (Design.Active) BuildStatus = Design.Prepare(EntityManager, terrain, Highways, out plan);
                else if (Session.CanAlign)
                {
                    Session.AutoGradeLimit = Session.A?.Path == true ? double.PositiveInfinity : GradeLimit(Session.A?.Rail == true);
                    BuildStatus = RoadPlan.Prepare(EntityManager, terrain, Session, Highways, out plan);
                    if (plan == null && Session.UseOriginalPicks())
                    {
                        BuildStatus = RoadPlan.Prepare(EntityManager, terrain, Session, Highways, out plan);
                        revision = Session.Revision;
                    }
                }
                preview = Session.Path;
#if NOODLE_SMOKE
                if (TestPlan != null) plan = TestPlan;
#endif
                if (plan != null) SubmitPreview(plan);
                if (commit && plan == null && Design.Mode == WorkMode.Move)
                    Mod.Log.Info($"Move declined before preview: {BuildStatus}");
                commitOnValidation = commit && plan != null;
                return inputDeps;
            }
            if (plan == null) { commitOnValidation = false; return inputDeps; }
            if (++frames < 3) return inputDeps;
            // A stable preview needs only occasional refreshes. Always recheck
            // on the frame of a Build request, including cash and side effects.
            if (!buildRequested && !commitOnValidation && (frames - 3) % 8 != 0)
            {
                if (HistoryReview != 0) HighlightHistory();
                return inputDeps;
            }
            bool request = buildRequested;
            int approved = confirmedRevision;
            confirmedRevision = 0;
            bool deferred = commitOnValidation;
            buildRequested = commitOnValidation = false;
            impact.Begin();
            CanBuild = Validate(out var status, out int cost, out bool retryGeometry, out bool invalidFork);
            impact.Finish();
            if (!CanBuild && invalidFork && plan.Design == Design && Design.TryWiderRamp())
            {
                RefreshDesign();
                return inputDeps;
            }
            if (RetryFork(retryGeometry, invalidFork))
            {
#if NOODLE_SMOKE
                Mod.Log.Info($"Checking connection again at {Session.Angle:F1}°, radius {Session.Radius:F1} m, original ends {Session.HoldingPicks}. " +
                    (CanBuild ? "Kept lane needs more room at the fork." : status));
#endif
                // A revised preview needs a fresh, deliberate Build press.
                // Invalidate also clears any request queued on this frame.
                Invalidate();
                return inputDeps;
            }
            BuildCost = cost;
            BuildStatus = status;
            ++validationNumber;
            if (replay != null && CanBuild &&
                (deferred ? NeedsReview : !request || approved != ReviewRevision))
            {
                // Keep this exact snapshot and its effects alive until the
                // player accepts the current revision or cancels the replay.
                if (deferred) FrameHistoryEdit(plan);
                HighlightHistory();
                return inputDeps;
            }
            // Advisory text can change on this frame without eating a click.
            // Only consent for exactly these extra changes may authorize them.
            if (!CanBuild || !(request || deferred) || NeedsReview && (!request || approved != ReviewRevision))
            {
                if ((request || deferred) && plan.Move != null)
                    Mod.Log.Info($"Move awaiting review: {status} {RoutingNote}");
                if (replay != null)
                {
                    MoveNote = status;
                    RefreshDesign();
                }
                return inputDeps;
            }

            StreetNames.Capture(EntityManager, temporary, plan, geometry);
            ++applicationNumber;
            applyMode = ApplyMode.Apply;
            Mod.Log.Info($"Apply {plan.NativeCount} courses, cost {cost}");
            inputDeps = DestroyDefinitions(definitions, output, inputDeps);
            bool graded = plan.Design?.Mode == WorkMode.Slope;
            bool smoothed = plan.Design?.Mode == WorkMode.Smooth;
            bool moving = plan.Design?.Mode == WorkMode.Move && plan.Originals != null;
            string kind = plan.BuildType?.Path == true || plan.Design?.Pick?.First.Path == true ? "path" :
                plan.BuildType?.Rail == true || plan.Design?.Pick?.First.Rail == true ? "track" : "road";
            string notice = impact.Upgrades || links.Warning != null ? RoutingNote : "";
            bool replaying = replay != null;
            bool connection = plan.Start != null || replay is ConnectRecord;
            if (moving || graded || smoothed || connection || plan.Junction || replay is JunctionRecord)
            {
                RecordEdit();
                MoveNote = impact.Upgrades || links.NeedsUnsafe ? RoutingNote : "";
            }
            Session.Reset();
            Design.Clear();
            Draft.Clear();
            ApplyPreferences();
            drawMagnet = default;
            revision = Session.Revision;
            Invalidate();
            // ConfirmEdit reports the result once the game has accepted the edit.
            BuildStatus = replaying ? "" :
                moving ? "" : graded ? "Built the new slope." : smoothed ? "Built the smoothed curve." :
                $"Built {plan.NativeCount} {kind} " + (plan.NativeCount == 1 ? "section." : "sections.");
            if (!moving && notice.Length > 0) BuildStatus += " " + notice;
#if NOODLE_SMOKE
            TestPlan = null;
#endif
            plan = null;
            preview = null;
            return inputDeps;
        }

        private bool RetryFork(bool retryGeometry, bool invalidFork)
        {
            if (Design.Active || Drawing || plan.Start == null || plan.End == null) return false;
            if (!CanBuild && retryGeometry && !rejectedSupports.IsEmptyIgnoreFilter && Session.TrySpaceSupports())
                return true;
            if (!Session.Loop && !Session.SharedTaper) return false;
            if (!CanBuild)
            {
                // Try the original ends first if a shortened section collapsed.
                if (!retryGeometry) return false;
                if (Session.UseOriginalPicks()) return true;
                return invalidFork && (plan.Start.Interior || plan.End.Interior || Session.SharedTaper) && Session.TryWiderBranch();
            }
            // Anarchy can hide the native shape error. Use the same bounded
            // retry if a shared fork still overlaps the next through node.
            return Session.Anarchy && Session.CanWidenBranch &&
                (Session.KeepA && plan.Start.CrowdedFork() || Session.KeepB && plan.End.CrowdedFork()) &&
                Session.TryWiderBranch();
        }

        private bool Validate(out string status, out int cost, out bool retryGeometry, out bool invalidFork)
        {
            invalidFork = false;
            retryGeometry = true;
            RoutingNote = "";
            cost = -1;
            // An early grade or game rejection produces no native sections.
            // The planner still inspects this attempt, including failed ones.
            geometry.Reset();
            plan.NativeCount = 0;
            ResetGradeCheck();
            if (!CheckGrades(false, out status)) { retryGeometry = false; return false; }
            if (!GetAllowApply())
            {
                status = ExplainError(out retryGeometry, out invalidFork);
                return false;
            }
            status = "The selected section changed. Pick it again.";
            if (plan.Junction && plan.Remove.Exists(part => !part.Current(EntityManager))) return false;
            if (plan.Courses.Length == 0 && plan.Restore == null)
            { status = "There’s no section to build. Move a point to lengthen the route."; return false; }
            if (plan.Drawing != null)
            {
                if (plan.Reference != Draft.Path || !plan.Drawing.Current(EntityManager))
                {
                    roadChanged = true;
                    status = "A road in the drawing changed. Updating the intersections…";
                    return false;
                }
                if (!HighwayCatalog.Available(EntityManager, plan.Prefab, plan.BuildType.Rail))
                { status = "The selected network is unavailable. Choose another type for this drawing."; return false; }
                plan.Drawing.BeginCheck();
            }
            if (plan.Design != null)
            {
                if (replay is MoveRecord && plan.Moves != null)
                {
                    // Replay has no live pick. Its display anchor may be a fixed
                    // boundary. Recheck the recorded nodes and directed edges
                    // of every arm with the same criteria used during Prepare.
                    foreach (var edit in plan.Moves)
                        if (edit.Source.Read(EntityManager, edit.Pivot) == null)
                        { status = MoveRecord.Stale; return false; }
                }
                else
                {
                    if (plan.Design.Pick?.Current(EntityManager) != true || plan.Design.EndPick?.Current(EntityManager) == false ||
                        !plan.Design.SelectionCurrent(EntityManager) || plan.Design.Chain?.Current(EntityManager) == false) return false;
                    if (plan.Moves != null)
                        for (int i = 1; i < plan.Moves.Length; ++i)
                            if (!plan.Moves[i].Run.Current(EntityManager))
                            { status = $"Section {i + 1} of this selection changed. Select it again."; return false; }
                }
                plan.ParentPreview = plan.OtherParentPreview = Entity.Null;
                // A split or join inherits the existing road, track or path.
                // It never chooses a new type, even on a mixed route.
                for (int i = 0; i < plan.Courses.Length; ++i)
                    if ((plan.OriginalAt(i) == Entity.Null && plan.RunCuts == null || plan.Design.Mode == WorkMode.Split) &&
                        !HighwayCatalog.Available(EntityManager, plan.TypeAt(i), plan.Design.Pick.First.Rail))
                    { status = "Choose an unlocked type for each side."; return false; }
            }
            if (plan.Start != null)
            {
                if (plan.Start.Source.Attachment(EntityManager, true) != plan.Start.Node)
                { status = "The road at A changed. Pick the start again."; return false; }
                if (plan.End.Source.Attachment(EntityManager, false) != plan.End.Node)
                { status = "The road at B changed. Pick the end again."; return false; }
                if (!HighwayCatalog.Available(EntityManager, plan.Prefab, plan.BuildType.Rail))
                { status = "This connector is unavailable. Choose another type."; return false; }
            }
            plan.Start?.BeginCheck();
            plan.End?.BeginCheck();
            plan.Move?.BeginCheck();

            int total = 0;
            bool replaced = false;
            using (var entities = temporary.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in entities)
                {
                    var temp = EntityManager.GetComponentData<Temp>(entity);
                    if ((temp.m_Flags & TempFlags.Cancel) != 0) continue;
                    total += temp.m_Cost;
                    var original = temp.m_Original;
                    bool removed = (temp.m_Flags & (TempFlags.Delete | TempFlags.Combine)) != 0;
                    if (EntityManager.HasComponent<Game.Buildings.Building>(entity))
                    {
                        if (original != Entity.Null && (temp.m_Flags & TempFlags.Delete) != 0 &&
                            EntityManager.HasComponent<Game.Buildings.Building>(original))
                            impact.Note(original, PreviewImpact.Change.RemoveBuilding);
                        continue;
                    }
                    bool node = EntityManager.HasComponent<Node>(entity);
                    if (removed && plan.Deletes(original)) continue;
                    if (plan.Move?.MatchesRemoval(EntityManager, entity, temp, node) == true)
                    {
                        continue;
                    }
                    if (!node && (plan.Start?.MatchRemoval(EntityManager, entity, temp) == true ||
                        plan.End?.MatchRemoval(EntityManager, entity, temp) == true))
                    {
                        continue;
                    }
                    if (!node && plan.Replaced != null && temp.m_Original == plan.Replaced.Id &&
                        (temp.m_Flags & (TempFlags.Delete | TempFlags.Combine | TempFlags.Cancel)) == TempFlags.Delete &&
                        EntityManager.HasComponent<Edge>(entity) && EntityManager.HasComponent<PrefabRef>(entity) &&
                        (plan.Replaced.Rail || plan.Replaced.Path || EntityManager.HasComponent<Road>(entity)))
                    {
                        if (replaced || !plan.Replaced.Current(EntityManager) ||
                            EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != plan.Replaced.Type) return false;
                        replaced = true;
                        continue;
                    }
                    bool join = node && (plan.Start?.MatchNode(EntityManager, entity, temp) == true ||
                        plan.End?.MatchNode(EntityManager, entity, temp) == true ||
                        plan.Drawing?.MatchNode(EntityManager, entity, temp) == true);
                    if (node)
                    {
                        if (!join && removed && EntityManager.HasComponent<Node>(original) &&
                            HighwaySection.Degree(EntityManager, original) > 0)
                            impact.Note(original, PreviewImpact.Change.MergeNode);
                        if (!removed && original == Entity.Null && (temp.m_Flags & TempFlags.Essential) != 0)
                            geometry.NoteNode(entity);
                        continue;
                    }
                    if (!EntityManager.HasComponent<Edge>(entity)) continue;
                    bool track = EntityManager.HasComponent<PrefabRef>(entity) &&
                        EntityManager.HasComponent<TrackData>(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab);
                    if (!track && !EntityManager.HasComponent<Road>(entity) && !Pathway.IsEdge(EntityManager, entity)) continue;
                    if (removed)
                    {
                        if (EntityManager.HasComponent<Edge>(original)) impact.Note(original, PreviewImpact.Change.RemoveSection);
                        continue;
                    }
                    if (plan.Drawing?.MatchSide(EntityManager, entity, temp) == true) continue;
                    if (plan.Start?.MatchCut(EntityManager, entity, temp) == true ||
                        plan.End?.MatchCut(EntityManager, entity, temp) == true) continue;
                    int selected = plan.Originals == null || original == Entity.Null ? -1 : System.Array.IndexOf(plan.Originals, original);
                    // A native split creates two halves with no original on
                    // either one. Match them by their curve and anchors first.
                    if (plan.Start?.MatchParent(EntityManager, entity, temp) == true ||
                        plan.End?.MatchParent(EntityManager, entity, temp) == true ||
                        plan.Drawing?.MatchParent(EntityManager, entity, original) == true) continue;
                    if (original != Entity.Null && selected < 0)
                    {
                        if (!EntityManager.HasComponent<Curve>(original) || !EntityManager.HasComponent<PrefabRef>(original) ||
                            !EntityManager.HasComponent<Edge>(original)) return false;
                        var before = EntityManager.GetComponentData<Edge>(original);
                        var after = EntityManager.GetComponentData<Edge>(entity);
                        bool changed = !JoinPoint.EndsAt(EntityManager, after.m_Start, before.m_Start) ||
                            !JoinPoint.EndsAt(EntityManager, after.m_End, before.m_End) ||
                            !JoinPoint.Same(EntityManager.GetComponentData<Curve>(entity).m_Bezier,
                                EntityManager.GetComponentData<Curve>(original).m_Bezier) ||
                            EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != EntityManager.GetComponentData<PrefabRef>(original).m_Prefab;
                        bool parent = plan.Design?.Pick.First.Id == original;
                        bool otherParent = plan.Design?.EndPick?.First.Id == original;
                        if (changed && (parent || otherParent))
                        { status = "The preview shifted the through road. Change the join or lane balance."; return false; }
                        if (changed) impact.Note(original, PreviewImpact.Change.ChangeSection);
                        if (parent) plan.ParentPreview = entity;
                        if (otherParent) plan.OtherParentPreview = entity;
                        continue;
                    }
                    if (selected >= 0)
                        impact.InspectEdit(EntityManager, original, entity, RoadAttachments.Reversed(EntityManager, original, plan.Courses[selected]));
                    if (!geometry.Add(EntityManager, plan, entity, temp.m_Original))
                    {
                        status = !geometry.Requested.HasValue && (plan.Start?.Existing == true || plan.End?.Existing == true)
                            ? "The ramp moved off the selected junction. Check the side and connector width."
                            : geometry.Problem;
                        return false;
                    }
                }
            }
            status = plan.Reference?.Crossing != null ? "The loop couldn’t join both ends. Move the centre or an end." :
                "These sections couldn’t join here. Move a point or change the bend.";
            if (replaced != (plan.Replaced != null) || plan.Move?.Complete == false || !geometry.Complete(plan))
            {
                if (plan.Junction && !string.IsNullOrEmpty(geometry.Problem)) status = geometry.Problem;
                return false;
            }
            if (!CheckGrades(true, out status)) { retryGeometry = false; return false; }
            int created = geometry.Count;
            if (plan.Start != null)
            {
                bool reverse = plan.BuildType.Reverse;
                if (!plan.Start.ConfirmCut(EntityManager, geometry.Roads[reverse ? created - 1 : 0], reverse))
                { status = "The exit at A did not join. Move the join or choose a different main road."; return false; }
                if (!plan.End.ConfirmCut(EntityManager, geometry.Roads[reverse ? 0 : created - 1], reverse))
                { status = "The merge at B did not join. Move the join or choose a different main road."; return false; }
            }
            if (!impact.Inspect(EntityManager, plan, geometry))
            {
                status = plan.Design?.Mode == WorkMode.Smooth ?
                    "This bend would disconnect a side road, track or path. Try less smoothing or a smaller bend." :
                    "This edit would disconnect a side road, track or path. Move the split to the other side of the junction.";
                return false;
            }
            cost = total;
            status = "Insufficient funds.";
            if (EntityManager.GetComponentData<Game.City.PlayerMoney>(city.City).money < cost)
            { retryGeometry = false; return false; }
            var type = plan.BuildType ?? Highways.Find(plan.Prefab);
            // Draw can end at an intentional dead end. Once the native tool
            // accepts the geometry, missing lane routes are the game's concern.
            if (plan.Start != null || plan.Design != null)
            {
                string problem = links.Check(EntityManager, plan, geometry);
                if (problem != null) { status = problem; return false; }
                if (links.NeedsUnsafe) RoutingNote = "Traffic can get through. The game flags a turn at the yellow marker as unsafe.";
                if (links.Warning != null) RoutingNote = links.Warning;
            }
            if (plan.Drawing != null && (Draft.First.LostSnap || Draft.Last.LostSnap))
            {
                string which = Draft.First.LostSnap && Draft.Last.LostSnap ? "Both ends are" : Draft.First.LostSnap ? "The start is" : "The end is";
                RoutingNote = $"{which} no longer snapped. Drag to reconnect or build here. {RoutingNote}".TrimEnd();
            }
            RoutingNote = (impact.Message() + " " + RoutingNote).Trim();
            if (plan.Drawing?.SkippedCrossing == true)
                RoutingNote = ("A nearly parallel crossing stays separate. Snap a point to add a junction. " + RoutingNote).TrimEnd();
            status = "Ready · " +
                created + (created == 1 ? " section" : " sections");
            if (type != null && plan.Design == null)
            {
                if (type.Path) status += " · Path";
                else if (type.Rail) status += type.Back == 0 ? " · One-way track" :
                    type.Offsets.Length == 1 ? " · Two-way track" :
                    type.Offsets.Length == 2 ? " · Double track" : $" · {type.Offsets.Length} tracks";
                else if (type.Back > 0 && type.Lanes != type.Back) status += $" · {type.Lanes} out · {type.Back} back";
                else status += $" · {type.Lanes} " + (type.Lanes == 1 ? "lane" : "lanes") +
                    (type.Back > 0 ? " each way" : "");
            }
            return true;
        }

        private bool PreviewError(Entity id, out Entity owner, out ErrorType error)
        {
            owner = EntityManager.GetComponentData<Owner>(id).m_Owner;
            error = default;
            if (!EntityManager.HasComponent<Temp>(owner) || !EntityManager.HasComponent<Game.Tools.Error>(owner) ||
                EntityManager.HasComponent<Deleted>(owner) ||
                (EntityManager.GetComponentData<Temp>(owner).m_Flags & TempFlags.Cancel) != 0 ||
                EntityManager.GetComponentData<Game.Notifications.Icon>(id).m_Priority != Game.Notifications.IconPriority.Error) return false;
            var icon = EntityManager.GetComponentData<PrefabRef>(id);
            if (!EntityManager.HasComponent<ToolErrorData>(icon.m_Prefab)) return false;
            error = EntityManager.GetComponentData<ToolErrorData>(icon.m_Prefab).m_Error;
            return true;
        }

        private string ExplainError(out bool retryGeometry, out bool invalidFork)
        {
            retryGeometry = true;
            invalidFork = false;
            using (var errors = toolErrors.ToEntityArray(Allocator.Temp))
            foreach (var id in errors)
            {
                if (!PreviewError(id, out _, out var error)) continue;
                if (Design.Mode == WorkMode.Split || Design.Mode == WorkMode.Divide)
                {
                    // The game can report an overlap before the shape error
                    // when the two parallel pavements have a common edge.
                    bool shape = error == ErrorType.InvalidShape || error == ErrorType.ShortDistance ||
                        error == ErrorType.TightCurve;
                    invalidFork = error == ErrorType.InvalidShape;
                    string gap = Design.Pick?.First.Rail == true ? "track gap" :
                        Design.Mode == WorkMode.Divide && !Design.OneWayDivide ? "median gap" : "road gap";
                    if (Design.Gap == 0 && (shape || error == ErrorType.OverlapExisting))
                        return error == ErrorType.OverlapExisting ? $"Cities II found an overlap at 0 m. Adjust the {gap} or taper." :
                            error == ErrorType.ShortDistance ? "Cities II needs a longer section at this junction." :
                            error == ErrorType.TightCurve ? "Cities II rejected a tight bend. Lengthen the taper." :
                            $"Cities II rejected the junction shape at 0 m. Adjust the {gap} or taper.";
                    if (shape) return $"The junction doesn’t fit. Adjust the taper or {gap}.";
                }
                switch (error)
                {
                    case ErrorType.InvalidShape:
                    case ErrorType.ShortDistance:
                    case ErrorType.TightCurve:
                        if (Design.Mode == WorkMode.Move)
                            return !Design.Spread || Design.Pick?.First.Rail == true
                                ? "Try a smaller move or use Elastic over a longer stretch."
                                : "Try a smaller move or reduce stiffness.";
                        if (Design.Mode == WorkMode.Slope)
                            return "The grade won’t fit here. Spread the rise over a longer stretch.";
                        if (Design.CopyBeside) return "Change the side or gap to give the copy more room.";
                        if (Design.Mode == WorkMode.Smooth) return "Choose points farther apart or reduce the bend.";
                        if (Design.Mode == WorkMode.Merge)
                            return "Lengthen the merge or adjust the angle of the merged section.";
                        if (Drawing)
                            return "The game needs more room here. Drag a point to widen the bend.";
                        invalidFork = true;
                        if (Session.Loop && (plan.Start?.Interior == true || plan.End?.Interior == true))
                            return "The fork is too tight here. Increase the ramp angle in Settings or move the join.";
                        if (Session.Loop && Session.Slide)
                            return "The loop is too tight here. Move its centre or increase the radius.";
                        return Session.Loop ? "Increase the loop radius or allow the ends to slide." :
                            "The game rejected a short or tight section. Widen the bend.";
                    case ErrorType.BlocksConnection: return "The game found a blocked connection at a transport stop. Check the highlighted stop.";
                    case ErrorType.OverlapExisting:
                        invalidFork = Design.Mode == WorkMode.Split || Session.SharedTaper;
                        return Design.Mode == WorkMode.Move ? "Cities II blocked this move because the highlighted objects overlap." :
                            "Cities II found an overlap. Move the route or change its height.";
                    case ErrorType.NotEnoughClearance: return "Not enough clearance. Adjust the height or the route.";
                    case ErrorType.SteepSlope: return "The slope is too steep. Spread the climb over a longer distance.";
                    case ErrorType.NotEnoughMoney: retryGeometry = false; return "Insufficient funds.";
                    case ErrorType.InWater: return "This section is in water. Raise the route.";
                    case ErrorType.ExceedsCityLimits: return "The route goes outside the city limits.";
                }
            }
            return "Check the highlighted sections for construction errors.";
        }
    }
}
