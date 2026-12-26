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
            if (!Active || !(prefab is RoadPrefab || prefab is TrackPrefab) ||
                !prefabs.TryGetEntity(prefab, out var entity)) return false;
            if (Drawing && Highways.Find(entity) != null)
            {
                drawChoice = entity;
                FollowDrawDepth();
                RefreshDesign();
                return true;
            }
            var choice = Highways.Find(entity);
            if (Design.Active || choice == null || choice.Track != (Session.A?.Track ?? TrackTypes.None)) return false;
            if (choice.Rail && (Session.A.Count != choice.Lanes || Session.A.Opposite != choice.Back)) return false;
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
        internal bool Active => m_ToolSystem.activeTool == this;
        // Opening the palette is a UI action. Defer taking over the map,
        // changing Anarchy and recreating any draft until a tool is chosen.
        internal bool ToolbarOnly { get; private set; }
        internal bool Visible => ToolbarOnly || Active;
        internal bool Editing;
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
        private void SyncAnarchy()
        {
            Session.SetAnarchy(Anarchy.Enabled);
            Design.Anarchy = Anarchy.Enabled;
            RefreshDesign();
        }
        private OverlayRenderSystem overlay;
        private ToolOutputBarrier output;
        private TerrainSystem terrain;
        private EntityQuery definitions, temporary, affected, toolErrors;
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
        internal HeightEdits AppliedHeights;
        private readonly PreviewGeometry geometry = new PreviewGeometry();
        private readonly PreviewLinks links = new PreviewLinks();
        internal string RoutingNote { get; private set; } = "";
        internal bool RailCrossing => plan != null && math.isfinite(plan.RailSeparation);
        private bool LowRail => RailCrossing && ElevationProfile.Low(plan.RailSeparation, ElevationProfile.RailClearance);
        internal double WarningHeight => LowRail ? ElevationProfile.RailClearance :
            plan?.Reference?.Crossing != null ? Session.DeckHeight : ConnectSession.StockDeckHeight;
        internal bool NeedsReview => CanBuild && (links.NeedsUnsafe || ElevationProfile.Low(Separation, WarningHeight)) && RoutingNote.Length != 0;
        internal ConnectPath DisplayPath => Drawing ? Draft.Path : Design.Active ? Design.Path :
            plan?.Reference != null && preview == Session.Path ? plan.Reference : Session.Path;
        internal HighwayCatalog.Entry SourceType(HighwayLanes road) => road != null && EntityManager.HasComponent<PrefabRef>(road.Edge)
            ? Highways.Find(EntityManager.GetComponentData<PrefabRef>(road.Edge).m_Prefab) : null;
        internal HighwayCatalog.Entry Connector => Highways.Connector(Session, SourceType(Session.A), SourceType(Session.B));
        internal int MergeLane => plan?.End?.ReceivingLane ?? 0;
        internal float Separation => plan?.Separation ?? float.PositiveInfinity;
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
        internal bool ReceivedShiftClick => pressed && shiftedPress;
        internal bool ReceivedAltClick => pressed && altPress;
#endif

        protected override void OnCreate()
        {
            base.OnCreate();
            overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            output = World.GetOrCreateSystemManaged<ToolOutputBarrier>();
            terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            roadTypes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<NetGeometryData>(), ComponentType.ReadOnly<PlaceableNetData>() },
                Any = new[] { ComponentType.ReadOnly<RoadData>(), ComponentType.ReadOnly<TrackData>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() }
            });
            definitions = GetDefinitionQuery();
            temporary = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.Exclude<Deleted>());
            toolErrors = GetEntityQuery(ComponentType.ReadOnly<Game.Notifications.Icon>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>());
            affected = GetEntityQuery(new EntityQueryDesc
            {
                Any = new[] { ComponentType.ReadOnly<Warning>(), ComponentType.ReadOnly<Override>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() }
            });
            city = World.GetOrCreateSystemManaged<CitySystem>();
            config = World.GetOrCreateSystemManaged<Game.City.CityConfigurationSystem>();
            CreateModifiedClick();
            CreateSlopeOverlay();
        }

        private void ActivateEditor()
        {
            ToolbarOnly = false;
            if (Active) return;
            priorSelection = m_ToolSystem.activePrefab;
            m_ToolSystem.activeTool = this;
        }

        internal void Command(string command)
        {
            if (m_ToolSystem.actionMode != GameMode.Game) return;
            if (command == "open")
            {
                if (!Active) ToolbarOnly = true;
                return;
            }
            bool switchTool = command == "connect" || command == "split" || command == "divide" ||
                command == "move" || command == "draw" || command == "parallel" || command == "smooth" ||
                command == "merge" || command == "slope";
            if (ToolbarOnly && switchTool) ActivateEditor();
            if (command == "cancel") ToolbarOnly = false;
            if (!Active || cancelRequested) return;
            if (command == "collapse")
            {
                ToolbarOnly = true;
                command = "cancel";
            }
            if (EditGrades(command)) return;
            if (EditPreferences(command)) return;
            if (command == "discardMove" && Design.Mode == WorkMode.Move)
            {
                if (!MoveBusy && (Design.Placed || Dragging)) DiscardMove();
                return;
            }
            if (command == "undoMove" || command == "redoMove")
            {
                ReplayMove(command == "redoMove");
                return;
            }
            if (command.StartsWith("set-step:"))
            {
                Draft.Edit(command);
                Session.ElevationStep = Design.ElevationStep = Draft.Step;
                return;
            }
            if (command == "finish" && (!Drawing || Draft.Count < 2 || Draft.Review || Dragging || Editing)) return;
            if (command == "finish" || command == "extend") lastPointTime = -1;
#if NOODLE_SMOKE
            if (Drawing && !PreparingTestMap && (command == "finish" || command == "extend" || command == "back"))
                Mod.Log.Info($"Draw input {command}, {Draft.Count} points");
#endif
            if (command == "back" || command == "cancel" || command == "reset" || switchTool || command.StartsWith("visit-"))
            {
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
            if (command == "anarchy")
            {
                if (Anarchy.Refresh(true)) SyncAnarchy();
                return;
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
                if (CanBuild && !Dragging && preview == Session.Path && plan != null) buildRequested = true;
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
            else if (switchTool)
            {
                WorkMode mode = command == "parallel" ? WorkMode.Parallel :
                    command == "draw" ? WorkMode.Draw : command == "connect" ? WorkMode.Connect : command == "split" ? WorkMode.Split :
                    command == "divide" ? WorkMode.Divide : command == "merge" ? WorkMode.Merge :
                    command == "smooth" ? WorkMode.Smooth : command == "slope" ? WorkMode.Slope : WorkMode.Move;
                if (Design.Mode == mode) return;
                retuneLast = false;
                hoverMove = null;
                MoveNote = "";
                bool wasDrawing = Drawing;
                Design.Switch(mode);
                // During placement the game normally maps lower/raise to
                // tunnel view on non-network tools. Draw owns elevation.
                allowUnderground = !Drawing;
                if (wasDrawing || Drawing) ChangeView(false);
                Session.Reset();
                Draft.Clear();
                Draft.Defaults();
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
            else if (command == "snap") { Snap = !Snap; Design.FreePointer = !Snap; magnet = null; drawMagnet = default; }
            else if (command == "snapAxis") { SnapAxis = !SnapAxis; drawAim = null; }
            else if (command == "advanced") Advanced = !Advanced;
            else if (command == "profiles") { Profiles = !Profiles; CursorFraction = -1; }
            else if (Drawing)
            {
                if (DesignValue.Read(command, out var field, out double number) && field == "drawRoad")
                    drawChoice = Highways.At(DesignValue.Whole(number, 0, Highways.Entries.Count))?.Prefab ?? Entity.Null;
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
                if (command == "defaults" || command == "reset") ApplyPreferences();
                Invalidate();
            }
        }

        private void ChooseConnector(HighwayCatalog.Entry choice)
        {
            Session.ChooseConnector(choice, SourceType(Session.A), SourceType(Session.B));
            if (Session.BalanceCount > 0 && !Session.AutomaticBalance) Session.Balance(Connector?.Lanes ?? 0);
            RefreshDesign();
        }

        private void RefreshDesign()
        {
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
            else Design.Select(selected);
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
            replay = null;
            ResetGradeCheck();
            BuildStatus = "";
            BuildCost = -1;
            RoutingNote = "";
            CursorFraction = -1;
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            ChangeView(false);
            // An ECS entity is only meaningful in the city that supplied it.
            ClearMoves();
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

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            ToolbarOnly = false;
            ApplyPreferences();
            allowUnderground = !Drawing;
            Anarchy.Enter(World, toolID);
            SyncAnarchy();
            // New unlocks and Road Builder edits may reorder the picker.
            // Restore explicit choices by prefab, never by an old list index.
            var old = new Entity[Highways.Entries.Count + 1];
            foreach (var road in Highways.Entries) old[road.Index] = road.Prefab;
            int Remap(int id) => id > 0 && id < old.Length ? Highways.Find(old[id])?.Index ?? 0 : 0;
            Highways.Refresh(EntityManager, prefabs, roadTypes, GetBufferLookup<NetSubSection>(true),
                GetBufferLookup<NetSectionPiece>(true), GetComponentLookup<NetPieceData>(true),
                GetComponentLookup<NetVertexMatchData>(true), config.leftHandTraffic);
            // A paused draft can outlive road edits made with other tools.
            // Recompute reachability when the player comes back to the draft.
            if (Design.Mode == WorkMode.Slope && Design.Pick != null)
                Design.Route = new SlopeRoute(Design.Pick.Node);
            Session.RemapChoices(Remap);
            Design.FirstChoice = Remap(Design.FirstChoice);
            Design.SecondChoice = Remap(Design.SecondChoice);
            if (!resume && Drawing && (priorSelection is RoadPrefab || priorSelection is TrackPrefab)) TrySetPrefab(priorSelection);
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
            ReleaseTargets();
            FlushSettings();
            Anarchy.Leave();
            applyAction.onInteraction -= RecordPointer;
            modifiedClick.Disable();
            modifiedEvent = null;
            pressEvent = releaseEvent = null;
            hoverMove = null;
            applyMode = ApplyMode.Clear;
            cancelRequested = false;
            Editing = false;
            preview = null;
            dragging = default;
            drawGrip = -1;
            drawMagnet = default;
            // Keep only the editable draft. Native preview entities, costs,
            // pressed buttons and pending builds must never survive dismissal.
            resume = true;
            plan = null;
            hoverSubmitted = false;
            Invalidate();
            Hint = "";
            base.OnStopRunning();
            Mod.Log.Info("Noodle preview cleared");
        }

        protected override void OnDestroy()
        {
            ReleaseTargets();
            modifiedClick?.Dispose();
            Anarchy.Leave();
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
            m_ToolRaycastSystem.typeMask = Drawing ? TypeMask.Terrain | (Snap ? TypeMask.Net : 0) :
                TypeMask.Net;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.TrainTrack | Layer.SubwayTrack | Layer.TramTrack;
            if (Underground) m_ToolRaycastSystem.collisionMask = Game.Common.CollisionMask.Underground;
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            applyMode = ApplyMode.None;
            handleCount = 0;
            if (!Active) return inputDeps;
            ConfirmMove();
            CheckSettings();
            if (Anarchy.Refresh()) SyncAnarchy();
            SamplePointer();
            bool escape = !Editing && Keyboard.current?.escapeKey.wasPressedThisFrame == true &&
                          !Game.Input.InputManager.instance.hasInputFieldFocus;
            if (!Editing && !cancelRequested && Design.Mode == WorkMode.Move &&
                (escape || cancelAction.WasPressedThisFrame()) && (Dragging || Design.Placed))
            {
                DiscardMove();
                pressed = false;
                return UpdatePlan(inputDeps);
            }
            if (m_HasFocus && !Editing && !cancelRequested && !escape && cancelAction.WasPressedThisFrame())
                Command("back");
            if (cancelRequested || escape)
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
#if NOODLE_SMOKE
            if (PreparingTestMap)
            {
                if (TestBranches != null) return RemoveTestBranches(inputDeps);
                inputDeps = UpdatePlan(inputDeps);
                if (ShowTestPreview) DrawTestPreview();
                return inputDeps;
            }
#endif
            if (!m_HasFocus)
            {
                magnet = null;
                hoverMove = null;
                dragging = default;
                drawGrip = -1;
                // A panel edit already accepted by the tool still needs its
                // preview. Ignore map input while unfocused, including any
                // outstanding click. Only an accepted action may apply a plan.
                pressed = false;
                return UpdatePlan(inputDeps);
            }

            if (commitOnValidation || replay != null) return UpdatePlan(inputDeps);
            if (Design.Mode == WorkMode.Move && !Editing && !Dragging && Keyboard.current != null && m_HasFocus &&
                Keyboard.current.ctrlKey.isPressed && (Keyboard.current.zKey.wasPressedThisFrame || Keyboard.current.yKey.wasPressedThisFrame))
            {
                ReplayMove(Keyboard.current.shiftKey.isPressed || Keyboard.current.yKey.wasPressedThisFrame);
                return UpdatePlan(inputDeps);
            }
            if (Drawing) return UpdateDrawing(inputDeps);
            if (Design.Active) return UpdateNetwork(inputDeps);
            if (Session.A?.IsCurrent(EntityManager) == false || Session.B?.IsCurrent(EntityManager) == false)
            {
                Session.Reset("An end changed. Pick A and B again.");
                ApplyPreferences();
            }

            HighwayLanes hover = null;
            Hint = "";
            if (!UpdateHandles() && Session.B == null && OverMap)
            {
                if (TryHover(out hover, out var error))
                {
                    // The pointer is normally still over A just after
                    // selecting it. Do not draw a second target or show
                    // an error for B on top of the selection.
                    if (Session.UsesStart(hover))
                    {
                        hover = null;
                        Hint = Session.A.Rail ? "A · Selected track end" : "A · Selected exit";
                    }
                    else
                    {
                        Aim(hover);
                        if (pressed)
                        {
                            Session.Pick(hover);
                            Invalidate();
                            hover = null;
                            Hint = "";
                        }
                    }
                }
                else Hint = error;
            }
            magnet = Snap && hover != null && !hover.Along &&
                hover.Attachment(EntityManager, Session.A == null) != Entity.Null ? hover : null;

            inputDeps = UpdatePlan(inputDeps);
            inputDeps = HoverPreview(inputDeps, hover != null && guide != null && Session.B == null);
            if (Session.A == null && hover == null) return inputDeps;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            if (Snap && hover != null && !hover.Rail) PreviewOverlay.NodeTargets(buffer, EntityManager, hover);
            PreviewOverlay.Draw(buffer, Session, hover, CombHeight(DisplayPath), CursorFraction, DisplayPath, hover != null ? guide : null,
                Connector, guideType, plan != null && frames >= 2, hoverSubmitted && stillFrames >= 4, plan);
            DrawHandles(buffer);
            return inputDeps;
        }

        private bool TryHover(out HighwayLanes road, out string error)
        {
            bool first = Session.A == null;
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
            if (magnet != null && magnet.IsCurrent(EntityManager) && magnet.Attachment(EntityManager, first) != Entity.Null &&
                CursorAt(pressed ? pressScreen : cursorScreen, At(magnet.Pose(magnet.NearestLane)), out var at) &&
                magnet.SnapDistance(at, first) <= HighwayLanes.SnapMetres)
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
            else if (Snap && em.HasComponent<Edge>(entity) && em.HasComponent<Road>(entity))
            {
                var ends = em.GetComponentData<Edge>(entity);
                if (em.HasComponent<Node>(ends.m_Start) && em.HasComponent<Node>(ends.m_End))
                {
                    var a = em.GetComponentData<Node>(ends.m_Start).m_Position;
                    var b = em.GetComponentData<Node>(ends.m_End).m_Position;
                    bool atStart = math.distancesq(hit.xz, a.xz) < math.distancesq(hit.xz, b.xz);
                    var node = atStart ? ends.m_Start : ends.m_End;
                    var centre = atStart ? a : b;
                    var projected = Project(centre.y);
                    if (HighwayLanes.InNodeRange(centre, atStart ? b : a, hit, projected, radius) &&
                        HighwayLanes.TrySnapTransition(em, node, projected, first, config.leftHandTraffic, out road))
                    {
                        error = "";
                        return true;
                    }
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
                    candidate.Along || candidate.Attachment(EntityManager, first) == Entity.Null ||
                    !first && Session.DestinationError(candidate) != null) return;
                float distance = candidate.SnapDistance(hit, first);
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
                        (EntityManager.HasComponent<Road>(edge) || EntityManager.HasComponent<PrefabRef>(edge) &&
                         TrackGeometry.Supported(TrackGeometry.Kind(EntityManager, EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab))) &&
                        !EntityManager.HasComponent<Temp>(edge) && !EntityManager.HasComponent<Deleted>(edge)) visit(edge);
            }
        }

        private void Aim(HighwayLanes road)
        {
            bool first = Session.A == null;
            if (first)
            {
                string location = road.Transition?.Continuous == true ? "Snapped to node" :
                    road.Transition != null ? $"Snapped to {road.Count} → {road.Transition.Through} lanes" :
                    road.Station != 0 && road.Station != 1
                    ? road.NearestLane > 1 && road.NearestLane < road.Count ? "Use an outside lane for a ramp" : "Along road"
                    : road.FreeNode(EntityManager, true) != Entity.Null ? "Open exit" : "Pick the exit end for A";
                guide = null;
                Hint = road.Rail ? "Start at this track end" : $"Lane {road.NearestLane} of {road.Count} · {location}";
                return;
            }
            if (aimed != null && aimed.Edge == road.Edge && aimed.NearestLane == road.NearestLane &&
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
            var trial = Session.Candidate(road);
            trial.AutoGradeLimit = GradeLimit(road.Rail);
            guide = null;
            string error = trial.B == null || !trial.Loop && trial.Path == null ? trial.Error :
                RoadPlan.Align(EntityManager, trial, Highways, out guideType, out _, out _, out guide);
            aimSession = string.IsNullOrEmpty(error) ? trial : null;
            string target = road.Rail ? "Track end" : road.Transition?.Continuous == true ?
                $"Snapped to node · Lane {road.NearestLane}" : road.Transition == null ? $"Lane {road.NearestLane}" :
                $"Snapped to {road.Transition.Through} → {road.Count} lanes · Lane {road.NearestLane}";
            Hint = aimHint = aimSession == null ? error :
                $"{target} · {guide.Length:F0} m long · {guideType.Width:0.#} m wide";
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
                DrawPlan.Prepare(EntityManager, terrain, drawAim, DrawType(drawAim), out hoverPlan, Anarchy.Enabled);
            if (hoverPlan != null)
            {
                hoverPlan.Submit(output.CreateCommandBuffer());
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

        private JobHandle UpdateNetwork(JobHandle inputDeps)
        {
            if (Design.EndPick?.Current(EntityManager) == false)
            {
                Design.Back();
                RefreshDesign();
            }
            if (Design.Pick?.Current(EntityManager) == false || !Design.SelectionCurrent(EntityManager))
            {
                retuneLast = false;
                Design.Clear("This section changed. Pick it again.");
                RefreshDesign();
            }
            HighwayPick hover = null;
            Hint = "";
            bool handle = UpdateHandles();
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
            if (!handle && (Design.Pick == null || Design.Placing || Design.AwaitingEnd || run) && OverMap &&
                GetRaycastResult(out Entity entity, out RaycastHit hit))
            {
                HighwayPick.TryPick(EntityManager, entity, hit.m_HitPosition, Design.Mode,
                    config.leftHandTraffic, out hover, out var message, Design.Entry, Snap, Design.Pick?.First.Track);
                if (hover != null && run && Design.Pick != null)
                {
                    if (Design.Mode == WorkMode.Slope) hover = SlopeEnd(entity, hover);
                    if (!CanEndRun(hover))
                    {
                        hover = null;
                        message = Design.Mode == WorkMode.Slope ? "Choose a highlighted node connected to A." :
                            Design.CopyBeside ? "Choose a highlighted node on the same road or track." :
                            "Choose a highlighted node. Leave at least one node between A and B.";
                    }
                    else message = Design.AwaitingEnd ? "Click to set B." : "Click to move B here.";
                }
                if (hover != null && Design.AwaitingEnd && !run && hover.First.Track != Design.Pick.First.Track)
                {
                    hover = null;
                    message = Design.Pick.First.Rail ? "Pick another track of the same kind." : "Pick another road.";
                }
                if (hover != null && Design.AwaitingEnd && hover.Node == Design.Pick.Node)
                {
                    hover = null;
                    message = pressed ? "Choose a different node for the other end." :
                        Design.Mode == WorkMode.Merge ? "Select the other one-way approach." : "Select the other end of the stretch.";
                }
                Hint = message;
                if (hover != null && pressed) PressNetwork(hover);
            }
            hoverMove = Design.Mode == WorkMode.Move && (Design.Pick == null || Design.Placing) ? hover : null;
            inputDeps = UpdatePlan(inputDeps);
            bool slope = Design.Mode == WorkMode.Slope;
            bool ghost = hover != null && Design.Mode != WorkMode.Move &&
                (!run && Design.Pick == null || Design.AwaitingEnd && hover.Node != Design.Pick.Node);
            var lastHover = Design.AwaitingEnd ? aimDesign?.EndPick : aimDesign?.Pick;
            if (ghost && (lastHover == null || lastHover.First.Id != hover.First.Id ||
                hover.FollowEdge != lastHover.FollowEdge || hover.Node != lastHover.Node ||
                !slope && (hover.Right != lastHover.Right || hover.Entry != lastHover.Entry) ||
                math.distancesq(hover.Position, lastHover.Position) > .04f))
            {
                aimDesign = Design.Candidate(hover);
                string message = aimDesign.Prepare(EntityManager, terrain, Highways, out hoverPlan);
                if (Design.AwaitingEnd && hoverPlan == null && message.Length != 0) Hint = message;
                stillFrames = 0;
            }
            inputDeps = HoverPreview(inputDeps, ghost);
            var pick = Design.Placing && hover != null ? hover : Design.Pick ?? hover;
            if (pick == null && !run) return inputDeps;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            var display = ghost ? aimDesign : Design;
            if (run)
            {
                PreviewOverlay.DrawSelection(buffer, display, slope ? ghost ? hoverPlan : plan : null, hover, ghost,
                    CombHeight(display.Path), CursorFraction);
                if (!slope && display.Path != null)
                    PreviewOverlay.DrawNetwork(buffer, display, display.Pick, CombHeight(display.Path), CursorFraction,
                        Highways, ghost ? hoverSubmitted && stillFrames >= 4 : plan != null && frames >= 2);
                DrawHandles(buffer);
                return ShowSlopeNodes(buffer, inputDeps, hover);
            }
            PreviewOverlay.DrawNetwork(buffer, display, pick, CombHeight(display.Path), CursorFraction,
                Highways, ghost ? hoverSubmitted && stillFrames >= 4 : plan != null && frames >= 2, Design.Pick == null);
            DrawHandles(buffer);
            return inputDeps;
        }

        // Definitions create real temporary roads through the normal tool barrier.
        // Apply consumes exactly that validated preview, once, on the tool thread.
        private JobHandle UpdatePlan(JobHandle inputDeps)
        {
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
                var history = replay;
                Invalidate();
                plan = null;
                frames = 0;
                if (history != null)
                {
                    BuildStatus = history.Prepare(EntityManager, terrain, replayForward, Anarchy.Enabled, out plan);
                    if (plan != null) replay = history;
                    else MoveNote = BuildStatus;
                }
                else if (Drawing)
                {
                    SolveDraw(Draft);
                    if (Draft.Count >= 2)
                        BuildStatus = DrawPlan.Prepare(EntityManager, terrain, Draft, DrawRoad, out plan, Anarchy.Enabled);
                }
                else if (Design.Active) BuildStatus = Design.Prepare(EntityManager, terrain, Highways, out plan);
                else if (Session.B != null && (Session.Path != null || Session.Loop))
                {
                    Session.AutoGradeLimit = GradeLimit(Session.A?.Rail == true);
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
                plan?.Submit(output.CreateCommandBuffer());
                if (commit && plan == null && Design.Mode == WorkMode.Move)
                    Mod.Log.Info($"Move declined before preview: {BuildStatus}");
                commitOnValidation = commit && plan != null;
                return inputDeps;
            }
            if (plan == null) { commitOnValidation = false; return inputDeps; }
            if (++frames < 3) return inputDeps;
            // A stable preview needs only occasional refreshes. Always recheck
            // on the frame of a Build request, including cash and side effects.
            if (!buildRequested && !commitOnValidation && (frames - 3) % 8 != 0) return inputDeps;
            bool request = buildRequested;
            string reviewed = NeedsReview ? RoutingNote : "";
            bool deferred = commitOnValidation;
            buildRequested = commitOnValidation = false;
            CanBuild = Validate(out var status, out int cost, out bool retryGeometry, out bool invalidFork);
            if (RetryFork(retryGeometry, invalidFork))
            {
#if NOODLE_SMOKE
                Mod.Log.Info($"Checking connection again at {Session.Angle:F1}°, original ends {Session.HoldingPicks}. " +
                    (CanBuild ? "Kept lane needs more room at the fork." : status));
#endif
                // A revised preview needs a fresh, deliberate Build press.
                // Invalidate also clears any request queued on this frame.
                Invalidate();
                return inputDeps;
            }
            BuildCost = cost;
            BuildStatus = status;
            // A new safety warning always gets its own explicit review.
            if (request && Drawing && NeedsReview && RoutingNote != reviewed) request = false;
            if (!CanBuild || !(request || deferred && !NeedsReview))
            {
                if ((request || deferred) && plan.Move != null)
                    Mod.Log.Info($"Move awaiting review: {status} {RoutingNote}");
                if (replay != null)
                {
                    MoveNote = CanBuild ? RoutingNote : status;
                    RefreshDesign();
                }
                return inputDeps;
            }

            applyMode = ApplyMode.Apply;
            AppliedHeights = plan.Heights;
            Mod.Log.Info($"Apply {plan.NativeCount} courses, cost {cost}");
            inputDeps = DestroyDefinitions(definitions, output, inputDeps);
            bool graded = Design.Mode == WorkMode.Slope;
            bool moving = plan.Design?.Mode == WorkMode.Move && plan.Originals != null;
            string kind = plan.BuildType?.Rail == true || plan.Design?.Pick?.First.Rail == true ? "track" : "road";
            if (moving) RecordMove();
            Session.Reset();
            Design.Clear();
            Draft.Clear();
            ApplyPreferences();
            drawMagnet = default;
            revision = Session.Revision;
            Invalidate();
            BuildStatus = moving ? "" : graded ? "Built the new slope." :
                $"Built {plan.NativeCount} {kind} " + (plan.NativeCount == 1 ? "section." : "sections.");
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
            ResetGradeCheck();
            if (!CheckGrades(false, out status)) { retryGeometry = false; return false; }
            if (!GetAllowApply())
            {
                status = ExplainError(out retryGeometry, out invalidFork);
                return false;
            }
            status = "The route would change another road or building.";
            if (plan.Courses.Length == 0 || plan.Courses.Length > NativeFit.MaxSegments && plan.Design?.Mode != WorkMode.Slope)
                return false;
            if (plan.Drawing != null)
            {
                if (plan.Reference != Draft.Path || !plan.Drawing.Current(EntityManager) ||
                    !HighwayCatalog.Available(EntityManager, plan.Prefab, plan.BuildType.Rail)) return false;
                plan.Drawing.BeginCheck();
            }
            if (plan.Design != null)
            {
                if (plan.Design.Pick?.Current(EntityManager) != true || plan.Design.EndPick?.Current(EntityManager) == false ||
                    !plan.Design.SelectionCurrent(EntityManager) || plan.Design.Chain?.Current(EntityManager) == false) return false;
                if (plan.Moves != null)
                    for (int i = 1; i < plan.Moves.Length; ++i)
                        if (!plan.Moves[i].Run.Current(EntityManager)) return false;
                plan.ParentPreview = plan.OtherParentPreview = Entity.Null;
                for (int i = 0; i < plan.Courses.Length; ++i)
                    if ((plan.OriginalAt(i) == Entity.Null || plan.Design.Mode == WorkMode.Split) &&
                        !HighwayCatalog.Available(EntityManager, plan.TypeAt(i), plan.Design.Pick.First.Rail))
                    { status = "Choose an unlocked type for each side."; return false; }
            }
            if (plan.Start != null && (plan.Start.Source.Attachment(EntityManager, true) != plan.Start.Node ||
                plan.End.Source.Attachment(EntityManager, false) != plan.End.Node ||
                !HighwayCatalog.Available(EntityManager, plan.Prefab, plan.BuildType.Rail))) return false;
            plan.Start?.BeginCheck();
            plan.End?.BeginCheck();
            plan.Move?.BeginCheck();
            using (var changes = affected.ToEntityArray(Allocator.Temp))
                foreach (var entity in changes)
                    if (EntityManager.HasComponent<Game.Buildings.Building>(entity) ||
                        EntityManager.HasComponent<Edge>(entity) || EntityManager.HasComponent<Node>(entity)) return false;

            int total = 0;
            bool replaced = false;
            geometry.Reset();
            using (var entities = temporary.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in entities)
                {
                    var temp = EntityManager.GetComponentData<Temp>(entity);
                    if (EntityManager.HasComponent<Game.Buildings.Building>(entity)) return false;
                    bool node = EntityManager.HasComponent<Node>(entity);
                    if (plan.Move?.MatchesRemoval(EntityManager, entity, temp, node) == true)
                    {
                        total += temp.m_Cost;
                        continue;
                    }
                    if (!node && (plan.Start?.MatchRemoval(EntityManager, entity, temp) == true ||
                        plan.End?.MatchRemoval(EntityManager, entity, temp) == true))
                    {
                        total += temp.m_Cost;
                        continue;
                    }
                    if (!node && plan.Replaced != null && temp.m_Original == plan.Replaced.Id &&
                        (temp.m_Flags & (TempFlags.Delete | TempFlags.Combine | TempFlags.Cancel)) == TempFlags.Delete &&
                        EntityManager.HasComponent<Edge>(entity) && EntityManager.HasComponent<PrefabRef>(entity) &&
                        (plan.Replaced.Rail || EntityManager.HasComponent<Road>(entity)))
                    {
                        if (replaced || !plan.Replaced.Current(EntityManager) ||
                            EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != plan.Replaced.Type) return false;
                        replaced = true;
                        total += temp.m_Cost;
                        continue;
                    }
                    bool join = node && (plan.Start?.MatchNode(EntityManager, entity, temp) == true ||
                        plan.End?.MatchNode(EntityManager, entity, temp) == true ||
                        plan.Drawing?.MatchNode(EntityManager, entity, temp) == true);
                    // Changing the prefab can change its zoning or utilities.
                    // Only explicitly selected ramp arms can be replaced.
                    // PreviewGeometry checks both nodes, prefab and curve.
                    bool editedArm = !node && plan.Design?.Mode == WorkMode.Split && temp.m_Original != Entity.Null &&
                        plan.Originals != null && System.Array.IndexOf(plan.Originals, temp.m_Original) >= 0 &&
                        (EntityManager.HasComponent<Road>(entity) || plan.Design.Pick.First.Rail &&
                        EntityManager.HasComponent<Edge>(entity) && EntityManager.HasComponent<PrefabRef>(entity) &&
                        TrackGeometry.Kind(EntityManager, EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab) == plan.Design.Pick.First.Track);
                    if ((temp.m_Flags & TempFlags.Replace) != 0 && !join && !editedArm &&
                        (node || EntityManager.HasComponent<Edge>(entity)))
                    {
                        status = node ? "Unexpected junction. Move the pick or change the curve."
                            : "An extra road would be replaced. Change the alignment.";
                        return false;
                    }
                    if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Combine | TempFlags.Cancel)) != 0 &&
                        (EntityManager.HasComponent<Edge>(entity) || node))
                    {
                        status = "Road sections would merge or disappear. Allow more room.";
                        return false;
                    }
                    if ((temp.m_Flags & TempFlags.Cancel) == 0) total += temp.m_Cost;
                    if (node && temp.m_Original == Entity.Null && (temp.m_Flags & TempFlags.Essential) != 0 &&
                        !geometry.NoteNode(entity)) return false;
                    if (!EntityManager.HasComponent<Edge>(entity)) continue;
                    bool track = EntityManager.HasComponent<PrefabRef>(entity) &&
                        EntityManager.HasComponent<TrackData>(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab);
                    if (!track && !EntityManager.HasComponent<Road>(entity)) continue;
                    if (plan.Drawing?.MatchSide(EntityManager, entity, temp) == true) continue;
                    if (plan.Start?.MatchCut(EntityManager, entity, temp) == true ||
                        plan.End?.MatchCut(EntityManager, entity, temp) == true) continue;
                    if ((temp.m_Flags & TempFlags.Create) == 0 && (plan.Originals == null ||
                        temp.m_Original == Entity.Null || System.Array.IndexOf(plan.Originals, temp.m_Original) < 0))
                    {
                        if (plan.Start?.MatchParent(EntityManager, entity, temp) == true ||
                            plan.End?.MatchParent(EntityManager, entity, temp) == true ||
                            plan.Drawing?.MatchParent(EntityManager, entity, temp.m_Original) == true) continue;
                        if (temp.m_Original == Entity.Null || !EntityManager.HasComponent<Curve>(temp.m_Original) ||
                            !JoinPoint.Same(EntityManager.GetComponentData<Curve>(entity).m_Bezier,
                                EntityManager.GetComponentData<Curve>(temp.m_Original).m_Bezier) ||
                            EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab !=
                            EntityManager.GetComponentData<PrefabRef>(temp.m_Original).m_Prefab)
                        {
                            status = "A neighboring road would be reshaped. Move the join or adjust the curve.";
                            return false;
                        }
                        if (plan.Design?.Pick.First.Id == temp.m_Original) plan.ParentPreview = entity;
                        if (plan.Design?.EndPick?.First.Id == temp.m_Original) plan.OtherParentPreview = entity;
                        continue;
                    }
                    if (!geometry.Add(EntityManager, plan, entity, temp.m_Original))
                    {
                        status = plan.Start?.Existing == true || plan.End?.Existing == true
                            ? "The ramp moved off the selected junction. Check the side and connector width."
                            : geometry.Problem;
                        return false;
                    }
                }
            }
            status = plan.Reference?.Crossing != null ? "The loop couldn’t join both ends. Move the centre or an end." :
                "These sections couldn’t join here. Move a point or change the bend.";
            if (replaced != (plan.Replaced != null) || plan.Move?.Complete == false || !geometry.Complete(plan)) return false;
            if (!CheckGrades(true, out status)) { retryGeometry = false; return false; }
            if (plan.Upper >= 0 && !geometry.HasOpenCrossing(EntityManager, plan))
            {
                status = "The game would fill in the overpass. Raise the bridge or lower the other level.";
                return false;
            }
            int created = geometry.Count;
            if (plan.Start != null)
            {
                bool reverse = plan.BuildType.Reverse;
                if (!plan.Start.ConfirmCut(EntityManager, geometry.Roads[reverse ? created - 1 : 0], reverse))
                { status = "The exit at A did not join. Move the join or choose a different main road."; return false; }
                if (!plan.End.ConfirmCut(EntityManager, geometry.Roads[reverse ? 0 : created - 1], reverse))
                { status = "The merge at B did not join. Move the join or choose a different main road."; return false; }
            }
            cost = total;
            status = "Insufficient funds.";
            if (EntityManager.GetComponentData<Game.City.PlayerMoney>(city.City).money < cost)
            { retryGeometry = false; return false; }
            var type = plan.BuildType ?? Highways.Find(plan.Prefab);
            if (plan.Start != null || plan.Design != null || plan.Drawing != null)
            {
                string problem = links.Check(EntityManager, plan, geometry, Highways);
                if (problem != null) { status = problem; return false; }
                if (links.NeedsUnsafe) RoutingNote = plan.Start != null
                    ? "The game flags this movement as unsafe. Try a different lane or connector road."
                    : "The game flags this turn as unsafe. Try a wider bend or build anyway.";
                else if (links.Unsafe > 0) RoutingNote = "Some other turns at this junction are marked unsafe.";
                else if (links.Alternatives > 0) RoutingNote = "Traffic from other lanes can also use this road.";
            }
            if (Anarchy.Enabled && ElevationProfile.Low(Separation, WarningHeight))
            {
                var loop = plan.Reference?.Crossing;
                var location = loop != null && Separation + ElevationProfile.MeasurementTolerance < loop.Clearance
                    ? "at another crossing" : "between road levels";
                var warning = LowRail
                    ? $"Only {plan.RailSeparation:0.##} m at the track. Allow at least {ElevationProfile.RailClearance} m for trains."
                    : $"Only {Separation:0.##} m {location}. Vehicles may clip through each other.";
                RoutingNote = (warning + " " + RoutingNote).Trim();
            }
            status = (links.NeedsUnsafe && RoutingNote.Length != 0 ? "Review turn · " : "Ready · ") +
                created + (created == 1 ? " section" : " sections");
            if (type != null && plan.Design == null)
            {
                if (type.Rail) status += type.Back == 0 ? " · One-way track" :
                    type.Offsets.Length == 1 ? " · Two-way track" : " · Double track";
                else if (type.Back > 0 && type.Lanes != type.Back) status += $" · {type.Lanes} out · {type.Back} back";
                else status += $" · {type.Lanes} " + (type.Lanes == 1 ? "lane" : "lanes") +
                    (type.Back > 0 ? " each way" : "");
            }
            return true;
        }

        private string ExplainError(out bool retryGeometry, out bool invalidFork)
        {
            retryGeometry = true;
            invalidFork = false;
            using (var errors = toolErrors.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            foreach (var icon in errors)
            {
                if (!EntityManager.HasComponent<ToolErrorData>(icon.m_Prefab)) continue;
                var error = EntityManager.GetComponentData<ToolErrorData>(icon.m_Prefab).m_Error;
                if (Design.Mode == WorkMode.Split || Design.Mode == WorkMode.Divide)
                {
                    // The game can report an overlap before the shape error
                    // when the two parallel pavements have a common edge.
                    bool shape = error == ErrorType.InvalidShape || error == ErrorType.ShortDistance ||
                        error == ErrorType.TightCurve;
                    string gap = Design.Pick?.First.Rail == true ? "track gap" :
                        Design.Mode == WorkMode.Divide ? "median gap" : "road gap";
                    if (Design.Gap == 0 && (shape || error == ErrorType.OverlapExisting))
                        return $"The game rejected this junction at 0 m. Widen the {gap} or adjust the taper.";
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
                            return "Lengthen the merge or adjust the angle of the two-way section.";
                        if (Drawing)
                            return "The game needs more room here. Drag a point to widen the bend.";
                        invalidFork = true;
                        if (Session.Loop && (plan.Start?.Interior == true || plan.End?.Interior == true))
                            return "The fork is too tight here. Increase the ramp angle in Settings or move the join.";
                        if (Session.Loop && Session.Slide)
                            return "The loop is too tight here. Move its centre or increase the radius.";
                        return Session.Loop ? "Increase the loop radius or allow the ends to slide." :
                            "The game rejected a short or tight section. Widen the bend.";
                    case ErrorType.BlocksConnection: return "The junction would block another connection.";
                    case ErrorType.OverlapExisting:
                        invalidFork = Session.SharedTaper;
                        return "Overlaps another object. Move the route or change its height.";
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
