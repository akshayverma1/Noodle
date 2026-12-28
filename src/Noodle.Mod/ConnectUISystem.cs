using System;
using Colossal.UI.Binding;
using Game;
using Game.Input;
using Game.UI;
using Noodle.Core;
using UnityEngine.InputSystem;

namespace Noodle.Mod
{
    public sealed partial class ConnectUISystem : UISystemBase
    {
        public override GameMode gameMode => GameMode.Game;
        private ConnectTool tool;
        private ValueBinding<string> preview, catalog, markers, shortcut;
        private ValueBinding<int> editKey;
        private int editor, requestedKey, sentKey;
        private int EscapeTarget => editor != 0 ? editor : tool.AboutToken;
        private string[] lastNames;
        private string lastFavourites;
        private const int Intervals = 64;
        private ConnectPath sampledPath;
        private double[] curvature, elevation, grades, distances, corners;
        private int profileRevision;
        private InputAction closeKey, enterKey;
        private ProxyAction toggleKey;
        private ProxyBinding.Watcher shortcutWatcher;
        private bool toggleRequested, finishRequested;

        [Serializable]
        private struct PanelCatalog
        {
            public int ramp;
            public string[] names;
            public int[] counts, back, groups, trackKinds, trackCounts;
            public bool[] custom, favourites;
            public float[] widths;
            // Static limits travel with the catalog, outside the live preview.
            public int maxLanes, minTransition, maxTransition, minSpiral, maxSpiral;
            public double maxAngle, angleStep, maxGrade, gradeStep, roadDefault, railDefault, defaultEase;
        }

        [Serializable]
        private struct PanelState
        {
            public bool active, toolbarOnly, straight, loop, right, comb, canBuild, canReset, snap, snapAxis, intersections;
            public bool slide, holdingPicks, centreMoved, eased, advanced, autoAngle;
            public double angle, angleA, angleB, reach, bearing, smoothing;
            public bool mixedWidths;
            public int alignment;
            public bool flipCopy, spread, evenGrade, whole, corner, canMark, adjusting, canRetune, interiorMove;
            public double stiffness;
            public int affectedNodes, selectedNodes, slopeMode, nodeMode;
            public bool canUndo, canRedo, moveBusy;
            public bool junctionA, junctionB;
            public bool canReverseA, canReverseB, reversedA, reversedB;
            public int historyReview, repick;
            public bool gradeLimits, limitRoads, limitRail, exceedsGrade;
            public bool roadBuilderAvailable, autoCreateRoads;
            public string roadBuilderNote;
            public double maxRoad, maxRail, steepest, gradeStation;
            public string moveNote;
            public bool underground, fromEnd, rail, path;
            public int trackKind;
            public int splitMainTrack, combineMainTrack;
            public int splitTrackA, splitTrackB, combineTrackA, combineTrackB;
            public bool changeNodes, autoNodes, limitHeight, limited, tangentRamp, sharedRamp;
            public double gapFloor, tangentGap, rampAngle;
            public double heightLimit, levelStart, returnLength;
            public double easeIn, easeOut, peak, peakMin, peakMax, deck, deckLimit;
            public double outboundGrade, returnGrade;
            public bool profiles, picked, placing, needsReview, dragging, onRamp;
            public bool alongA, alongB, byHeight, autoRadius;
#if NOODLE_SMOKE
            public bool practice, inspect;
#endif
            public int rampChange, laneAction, commonLanes, throughLanes, rampLimit;
            public int mode, outbound, inbound, splitLanes, firstRoad, secondRoad, firstChoice, secondChoice;
            public int drawRoad, drawChoice, pointCount;
            public bool review, reverse, autoGrade, tiedStart, tiedEnd, closed, canClose;
            public double elevationStep, defaultStep;
            public double run, gap, taper, rise, along, across, height;
            public int transition, spiral;
            public bool over;
            public double clearance, minimumClearance, firstPass, secondPass;
            public double shiftA, shiftB, roomA, roomB, slideSpan, slideTarget;
            public int a, b, countA, countB, road, mergeLane, connectorLanes, firstLaneA, firstLaneB;
            public bool pickingSource, oneWayDivide, oneWayMerge;
            public int existingA, existingB, suggestedRoad;
            public bool savedRoadChoices;
            public bool alignA, alignB;
            public float correctionA, correctionB;
            public bool balanced, canBalance;
            public int sourceA, sourceB, changeA, changeB, afterA, afterB, choiceA, choiceB, backA, backB;
            public double bend, grade, length, radius, minimumRadius;
            public double approachA, approachB, minApproach;
            public bool editedA, editedB;
            public string hint, error, status, routingNote;
            public int profileRevision, reviewRevision;
            public double[] curvature, elevation, grades, distances, corners;
        }

        private PanelState previous;

        protected override void OnCreate()
        {
            base.OnCreate();
            tool = World.GetOrCreateSystemManaged<ConnectTool>();
            AddBinding(new TriggerBinding<string>("noodle", "command", tool.Command));
            AddBinding(new ValueBinding<string>("noodle", "version", typeof(Mod).Assembly.GetName().Version.ToString(3)));
            AddBinding(new TriggerBinding<string>("noodle", "openLink", OpenLink));
            AddBinding(new TriggerBinding<int>("noodle", "cursor", SetCursor));
            AddBinding(new TriggerBinding<int>("noodle", "editing", id =>
            {
                if (id < 0 && editor != -id) return;
                editor = id > 0 ? id : 0;
                tool.Editing = editor != 0;
            }));
            // About owns Escape only. Draw, Undo and map clicks must keep
            // working while the panel is visible beside the editor.
            AddBinding(new TriggerBinding<int>("noodle", "about", id =>
            {
                if (id > 0 || tool.AboutToken == -id) tool.AboutToken = Math.Max(0, id);
            }));
            AddBinding(editKey = new ValueBinding<int>("noodle", "editKey", 0));
            AddBinding(markers = new ValueBinding<string>("noodle", "markers", "{}"));
            AddBinding(preview = new ValueBinding<string>("noodle", "preview", "{}"));
            AddBinding(catalog = new ValueBinding<string>("noodle", "catalog", "{}"));
            AddBinding(shortcut = new ValueBinding<string>("noodle", "shortcut", ""));
            toggleKey = Mod.Settings.GetAction(NoodleSettings.ToggleAction);
            shortcutWatcher = new ProxyBinding.Watcher(Mod.Settings.ToggleToolbar, binding =>
                shortcut.Update(ShortcutLabel(binding)));
            closeKey = new InputAction("NoodleClose", InputActionType.Button, "<Keyboard>/escape");
            enterKey = new InputAction("NoodleEnter", InputActionType.Button, "<Keyboard>/enter");
            enterKey.AddBinding("<Keyboard>/numpadEnter");
            closeKey.performed += _ =>
            {
                // ConnectTool handles map Escape once. Replaying it here
                // could dismiss the toolbar after the tool has collapsed.
                requestedKey = -EscapeTarget;
            };
            enterKey.performed += _ =>
            {
#if NOODLE_SMOKE
                if (tool.Active && tool.Drawing)
                    Mod.Log.Info($"Draw Enter, typing {tool.Editing}, dragging {tool.Dragging}, focus {UnityEngine.Application.isFocused}");
#endif
                if (tool.Editing) requestedKey = editor;
                else if (tool.Active && tool.Drawing && !tool.Draft.Review) finishRequested = true;
            };
        }

        // Only these destinations may leave the game. Never pass a URL from the UI to the OS.
        private static void OpenLink(string destination)
        {
            switch (destination)
            {
                case "guide": UnityEngine.Application.OpenURL("https://github.com/akshayverma1/Noodle/wiki"); break;
                case "feedback": UnityEngine.Application.OpenURL("https://github.com/akshayverma1/Noodle/issues"); break;
                case "support": UnityEngine.Application.OpenURL("https://buymeacoffee.com/akshayverma"); break;
            }
        }

        internal static string ShortcutLabel(ProxyBinding binding)
        {
            if (!binding.isSet) return "";
            string Key(string path)
            {
                string key = path.Substring(path.LastIndexOf('/') + 1);
                if (key.Length == 1) return key.ToUpperInvariant();
                switch (key.ToLowerInvariant())
                {
                    case "ctrl": return "Ctrl";
                    case "shift": return "Shift";
                    case "alt": return "Alt";
                    default: return InputControlPath.ToHumanReadableString(path,
                        InputControlPath.HumanReadableStringOptions.OmitDevice);
                }
            }
            var parts = new System.Collections.Generic.List<string>();
            foreach (var modifier in binding.modifiers)
                if (!string.IsNullOrEmpty(modifier.m_Path)) parts.Add(Key(modifier.m_Path));
            int Rank(string key) => key == "Ctrl" ? 0 : key == "Alt" ? 1 : key == "Shift" ? 2 : 3;
            parts.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
            parts.Add(Key(binding.path));
            return string.Join(" + ", parts);
        }

        private void Toggle(ProxyAction action, InputActionPhase phase)
        {
            if (phase != InputActionPhase.Performed) return;
            toggleRequested = true;
#if NOODLE_SMOKE
            ++ToggleEvents;
#endif
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            toggleKey.onInteraction += Toggle;
            toggleKey.shouldBeEnabled = true;
            closeKey.Enable();
            enterKey.Enable();
#if NOODLE_SMOKE
            Mod.Log.Info($"Shortcut controls bound, toggle {ShortcutLabel(Mod.Settings.ToggleToolbar)}, close {closeKey.controls.Count}, enter {enterKey.controls.Count}");
#endif
        }

        protected override void OnStopRunning()
        {
            toggleKey.onInteraction -= Toggle;
            toggleKey.shouldBeEnabled = false;
            closeKey.Disable();
            enterKey.Disable();
            editor = tool.AboutToken = requestedKey = 0;
            tool.Editing = false;
            toggleRequested = finishRequested = false;
            base.OnStopRunning();
        }

        protected override void OnDestroy()
        {
            shortcutWatcher?.Dispose();
            closeKey?.Dispose();
            enterKey?.Dispose();
            base.OnDestroy();
        }

        private void SetCursor(int sample)
        {
            tool.CursorFraction = tool.Active && sampledPath != null && tool.DisplayPath == sampledPath &&
                sample >= 0 && sample < distances.Length ? (float)(distances[sample] / sampledPath.Length) : -1f;
        }

        // Keep the plots on identical horizontal stations. Reuse the arrays so
        // hovering over a chart never resends the entire profile to the UI.
        private void SampleProfile(ConnectPath path)
        {
            if (path == sampledPath) return;
            sampledPath = path;
            ++profileRevision;
            SetCursor(-1);
            if (path == null)
            {
                curvature = elevation = grades = distances = corners = null;
                return;
            }
            corners = new double[path.CornerStations.Count];
            for (int i = 0; i < corners.Length; ++i) corners[i] = path.CornerStations[i];
            (distances, grades) = path.SampleGrades(Intervals);
            curvature = new double[distances.Length];
            elevation = new double[distances.Length];
            for (int i = 0; i < distances.Length; ++i)
            {
                var pose = path.At(distances[i]);
                curvature[i] = pose.Curvature;
                elevation[i] = pose.Z;
            }
        }

        protected override void OnUpdate()
        {
            // The UI can skip a game frame. Hold Return or Escape until the
            // field acknowledges it by ending or renewing its focus token.
            if (!tool.Active || !UnityEngine.Application.isFocused ||
                Math.Abs(requestedKey) != EscapeTarget) requestedKey = 0;
            if (requestedKey != sentKey) editKey.Update(sentKey = requestedKey);
            if (toggleRequested && UnityEngine.Application.isFocused &&
                !tool.Editing && !Game.Input.InputManager.instance.hasInputFieldFocus)
                tool.Command(tool.Visible ? "cancel" : "open");
            var keys = Keyboard.current;
            if (keys != null && tool.Active && tool.Drawing && !tool.Dragging && !tool.Editing &&
                !Game.Input.InputManager.instance.hasInputFieldFocus && UnityEngine.Application.isFocused)
            {
                if (keys.leftBracketKey.wasPressedThisFrame) tool.Command("height-");
                if (keys.rightBracketKey.wasPressedThisFrame) tool.Command("height+");
            }
            if (finishRequested && tool.Active && tool.Drawing && !tool.Draft.Review && !tool.Dragging &&
                !tool.Editing && !Game.Input.InputManager.instance.hasInputFieldFocus && UnityEngine.Application.isFocused)
                tool.Command("finish");
            toggleRequested = finishRequested = false;
            base.OnUpdate();
            if (!tool.Visible && !previous.active) return;
            var glyphs = tool.ChangedMarkers();
            if (glyphs != null) markers.Update(glyphs);
            if (!tool.Active)
            {
                if (previous.active != tool.ToolbarOnly || !previous.toolbarOnly)
                {
                    previous = new PanelState { active = tool.ToolbarOnly, toolbarOnly = true };
                    preview.Update(UnityEngine.JsonUtility.ToJson(previous));
                }
                return;
            }
            var s = tool.Session;
            var d = tool.Design;
            var draft = tool.Draft;
            bool drawing = tool.Drawing;
            var types = tool.Highways;
            var favourites = Mod.Settings?.FavouriteOverrides;
            if (lastNames != types.Names || lastFavourites != favourites)
            {
                lastNames = types.Names;
                lastFavourites = favourites;
                catalog.Update(UnityEngine.JsonUtility.ToJson(new PanelCatalog
                {
                    ramp = types.RampRecommendation?.Index ?? 0,
                    names = types.Names, counts = types.Counts, back = types.BackCounts,
                    widths = types.Widths, groups = types.Groups, custom = types.Custom,
                    favourites = types.Favourites(favourites),
                    trackKinds = types.TrackKinds, trackCounts = types.TrackCounts,
                    maxLanes = DesignValue.MaxLanes, maxAngle = DesignValue.MaxAngle, angleStep = DesignValue.AngleStep,
                    minTransition = DesignValue.MinTransition, maxTransition = DesignValue.MaxTransition,
                    minSpiral = DesignValue.MinSpiral, maxSpiral = DesignValue.MaxSpiral,
                    maxGrade = NoodleSettings.MaxPercent, gradeStep = NoodleSettings.GradeStep,
                    roadDefault = NoodleSettings.RoadDefault, railDefault = NoodleSettings.RailDefault,
                    defaultEase = SlopeProfile.DefaultEase
                }));
            }
            var a = tool.SourceType(s.A);
            var b = tool.SourceType(s.B);
            var connector = types.Connector(s, a, b);
            var mainTrack = d.Mode == WorkMode.Split && d.Pick?.First.Rail == true && d.Second?.Rail == true ?
                types.Find(d.Pick.First.Type) : null;
            int choice = s.ConnectorChoice(a, b);
            int After(HighwayCatalog.Entry type, HighwayLanes road, int change, int choice, bool atA) =>
                type == null || road == null || !road.CanChangeLanes || !type.Road ? 0 :
                types.Variant(road.RoadArm(HighwayLanes.ChangeApproach(atA, change))?.Type ?? type.Prefab,
                    road.Count + change, road.Opposite, choice)?.Index ?? 0;
            SampleProfile(tool.DisplayPath);
            var slope = d.Mode == WorkMode.Slope && d.Chain != null ? d.Slope : null;
            var points = slope?.Shape == SlopeShape.Crest ? d.Stations : null;
            var current = new PanelState
            {
                active = tool.Active, snap = d.Mode == WorkMode.Slope ? d.SnapSlope : tool.Snap, snapAxis = tool.SnapAxis,
#if NOODLE_SMOKE
                practice = tool.Practice != null, inspect = tool.ContinueBatch != null,
#endif
                profiles = tool.Profiles, mode = (int)d.Mode, picked = drawing ? draft.Count > 0 : d.Pick != null,
                placing = drawing ? !draft.Review : d.Placing || d.AwaitingEnd,
                flipCopy = d.FlipCopy,
                spread = d.Spread, reach = d.Reach, smoothing = d.Smoothing, evenGrade = d.EvenGrade, bearing = d.Bearing,
                mixedWidths = d.Chain?.MixedWidths == true, alignment = (int)d.Alignment,
                whole = d.Whole, corner = d.Sharp, canMark = d.CanMark, adjusting = d.Adjusting,
                interiorMove = d.Pick?.Interior == true,
                canRetune = tool.CanRetune, stiffness = d.Stiffness,
                selectedNodes = d.Selection.Length,
                nodeMode = d.Mode == WorkMode.Move ? (int)tool.NodeMode : 0,
                affectedNodes = d.Chain == null ? d.Mode == WorkMode.Move && d.Placed ? 1 : 0 : d.Chain.Count - 1,
                underground = tool.Underground,
                canUndo = tool.CanUndo, canRedo = tool.CanRedo, moveBusy = tool.MoveBusy, moveNote = tool.MoveNote,
                historyReview = tool.HistoryReview, repick = (int)tool.Replacing,
                junctionA = s.A?.AtJunction == true && !s.A.RoundStub,
                junctionB = s.B?.AtJunction == true && !s.B.RoundStub,
                canReverseA = s.CanFlipCurve(true, connector), canReverseB = s.CanFlipCurve(false, connector),
                reversedA = s.ReversedA, reversedB = s.ReversedB,
                gradeLimits = Mod.Settings.UseGradeLimits,
                roadBuilderAvailable = tool.Builder.Available,
                autoCreateRoads = tool.Builder.Available && Mod.Settings.AutoCreateRoads,
                roadBuilderNote = tool.RoadBuilderNote,
                limitRoads = Mod.Settings.LimitRoads, maxRoad = Mod.Settings.RoadGrade,
                limitRail = Mod.Settings.LimitRail, maxRail = Mod.Settings.RailGrade,
                exceedsGrade = tool.ExceedsGrade, steepest = tool.Steepest, gradeStation = tool.GradeStation,
                fromEnd = d.FromEnd,
                slopeMode = (int)d.SlopeMode,
                outboundGrade = slope?.OutboundGrade ?? 0, returnGrade = slope?.ReturnGrade ?? 0,
                rail = drawing ? tool.DrawRoad?.Rail == true : d.Active ? d.Pick?.First.Rail == true : s.A?.Rail == true,
                path = drawing ? tool.DrawRoad?.Path == true : d.Active ? d.Pick?.First.Path == true : s.A?.Path == true,
                trackKind = (int)(d.Pick?.First.Track ?? Game.Net.TrackTypes.None),
                splitMainTrack = mainTrack == null ? 0 : types.TrackLayout(mainTrack, -d.Second.Offsets.Length)?.Index ?? 0,
                combineMainTrack = mainTrack == null ? 0 : types.TrackLayout(mainTrack, d.Second.Offsets.Length)?.Index ?? 0,
                splitTrackA = types.TrackChange(s, true, connector, -1)?.Index ?? 0,
                splitTrackB = types.TrackChange(s, false, connector, -1)?.Index ?? 0,
                combineTrackA = types.TrackChange(s, true, connector, 1)?.Index ?? 0,
                combineTrackB = types.TrackChange(s, false, connector, 1)?.Index ?? 0,
                easeIn = d.EaseIn, easeOut = d.EaseOut,
                changeNodes = d.ChangeNodes, autoNodes = !d.HasNodeChoice,
                limitHeight = d.LimitActive, limited = slope?.Limited == true,
                heightLimit = d.HeightLimit, levelStart = slope?.LevelStart ?? 0,
                returnLength = slope?.Shape == SlopeShape.Crest ? slope.Length - slope.LevelEnd : 0,
                peak = points == null ? 0 : slope.LevelStart, peakMin = points == null ? 0 : d.MinPeak,
                peakMax = points == null ? 0 : d.MaxPeak,
                deck = points == null ? 0 : d.LevelMetres, deckLimit = points == null ? 0 : d.DeckLimit,
                pointCount = draft.Count, review = draft.Review, intersections = draft.Intersections, drawRoad = drawing ? tool.DrawRoad?.Index ?? 0 : 0,
                drawChoice = drawing ? tool.DrawChoice : 0, reverse = draft.Reverse, autoGrade = drawing ? draft.AutoGrade : s.AutoGrade,
                tiedStart = draft.First.Attached, tiedEnd = draft.Last.Attached,
                elevationStep = draft.Step, defaultStep = Mod.Settings.DefaultStep, canClose = draft.CanClose, closed = draft.Closed,
                dragging = tool.Dragging, rampLimit = d.RampLimit,
                sharedRamp = d.Pick?.SharedRamp == true,
                rampChange = d.Pick?.SharedRamp == true ? 0 : d.RampChange ?? 2, laneAction = d.LaneAction,
                commonLanes = d.CommonCount, throughLanes = d.ThroughCount,
                onRamp = d.Entry, splitLanes = d.SplitLanes, firstRoad = (d.Wider ?? d.First)?.Index ?? 0, secondRoad = d.Second?.Index ?? 0,
                firstChoice = d.FirstChoice, secondChoice = d.SecondChoice,
                oneWayDivide = d.OneWayDivide, oneWayMerge = d.OneWayMerge,
                inbound = d.Mode == WorkMode.Merge ? d.MergeBack : d.SecondLanes,
                outbound = d.Mode == WorkMode.Merge ? d.MergeForward : d.FirstLanes,
                gapFloor = d.GapFloor, tangentGap = d.TangentGap, tangentRamp = d.TangentRamp, rampAngle = d.RampAngle,
                run = d.Run, gap = d.Gap, taper = d.Taper, rise = drawing ? draft.Rise : d.Active ? d.Rise : s.Rise,
                byHeight = drawing ? draft.ByHeight : d.Active ? d.ByHeight : s.ByHeight, autoRadius = s.AutoRadius,
                along = d.Along, across = d.Across, height = drawing ? draft.Height : d.Height,
                road = choice, sourceA = a?.Index ?? 0, sourceB = b?.Index ?? 0,
                alongA = s.A?.CanChangeLanes ?? false, alongB = s.B?.CanChangeLanes ?? false,
                backA = s.A?.Opposite ?? 0, backB = s.B?.Opposite ?? 0,
                changeA = s.ChangeA, changeB = s.ChangeB, choiceA = s.AfterA, choiceB = s.AfterB,
                afterA = After(a, s.A, s.ChangeA, s.AfterA, true), afterB = After(b, s.B, s.ChangeB, s.AfterB, false),
                a = s.LaneA, b = s.LaneB, countA = s.A?.Count ?? 0, countB = s.B?.Count ?? 0,
                pickingSource = s.PickingSource,
                mergeLane = tool.MergeLane, firstLaneA = tool.FirstLaneA, firstLaneB = tool.FirstLaneB,
                existingA = s.A?.ChangedLanes ?? 0, existingB = s.B?.ChangedLanes ?? 0,
                alignA = s.AlignA, alignB = s.AlignB,
                correctionA = s.A?.Transition?.Correction(s.LaneA == s.A.Count) ?? 0,
                correctionB = s.B?.Transition?.Correction(s.LaneB == s.B.Count) ?? 0,
                suggestedRoad = (choice == 0 ? connector : types.AutoConnector(s, a, b))?.Index ?? 0,
                savedRoadChoices = s.HasConnectorChoices,
                balanced = s.BalanceCount > 0, canBalance = s.CanBalance(connector?.Lanes ?? 0),
                connectorLanes = connector?.Lanes ?? 0,
                hint = tool.Hint, error = drawing ? draft.Message : d.Active ? d.Message : s.Error, straight = s.Straight, comb = tool.Comb,
                approachA = s.Path?.Crossing?.BendRadius(true) ?? 0, approachB = s.Path?.Crossing?.BendRadius(false) ?? 0,
                editedA = s.Path?.Crossing?.BendEdited(true) ?? false, editedB = s.Path?.Crossing?.BendEdited(false) ?? false,
                minApproach = s.Path?.Crossing?.BendMinimum ?? 0,
                loop = s.Loop, right = d.Active ? d.Right : s.Right, radius = s.Radius, minimumRadius = s.MinimumRadius,
                slide = s.Slide, holdingPicks = s.HoldingPicks, centreMoved = s.CentreMoved, eased = drawing ? draft.Eased : d.Active ? d.Eased : s.Eased, advanced = tool.Advanced,
                angle = s.Angle, angleA = s.AngleA, angleB = s.AngleB, autoAngle = !s.JoinAngle.HasValue,
                shiftA = s.ShiftA, shiftB = s.ShiftB, roomA = s.RoomA, roomB = s.RoomB,
                slideSpan = s.SlideSpan, slideTarget = s.SlideTarget,
                over = s.Over, clearance = s.Clearance, minimumClearance = s.MinClearance,
                firstPass = sampledPath?.Crossing?.First ?? 0, secondPass = sampledPath?.Crossing?.Second ?? 0,
                spiral = s.Spiral, transition = s.Transition,
                bend = d.Active ? d.Bend : s.Bend, grade = drawing ? draft.Grade : d.Active ? d.Grade : s.Grade, length = sampledPath?.Length ?? 0,
                routingNote = tool.RoutingNote, needsReview = tool.NeedsReview, reviewRevision = tool.ReviewRevision,
                curvature = curvature, elevation = elevation, grades = grades,
                distances = distances, corners = corners, profileRevision = profileRevision,
                canBuild = tool.CanBuild && !tool.Dragging, canReset = tool.CanReset, status = tool.BuildStatus
            };
            if (!current.Equals(previous))
            {
                previous = current;
                preview.Update(UnityEngine.JsonUtility.ToJson(current));
            }
        }
    }
}
