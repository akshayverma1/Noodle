// Small reproducible regressions on a fresh, unsaved practice map.
// The actual tool prepares/validates/applies every edit. Assertions read
// the live network, including the logical node and the physical mouths.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Noodle.Mod
{
    public sealed partial class ConnectUISystem
    {
        internal int ToggleEvents;
        internal Keyboard TestKeyboard;
        internal bool? TestPriority;
        internal bool NativeKeysAvailable()
        {
            if (toolBarrier == null || toolBarrier.blocked) return false;
            foreach (var key in toolKeys)
            {
                if (key.AxisBarrier != null) return false;
                if (!key.InUse()) continue;
                Mod.Log.Info($"Native shortcut kept for {key.Mode} ({key.Label})");
                if (key.Action.enabled || toolLabels[(int)key.Mode] != "") return false;
            }
            return true;
        }
        internal string ShortcutDiagnostics => $"visible {tool.Visible}, toolbar {tool.ToolbarOnly}, previous {previous.active}, " +
            $"ready {CanSwitchTool}, dragging {tool.Dragging}, editing {tool.Editing}, keyboard {TestKeyboard == Keyboard.current}, " +
            $"enabled {toolKeys[1].Action?.enabled}, key {toolLabels[(int)WorkMode.Draw]}, pressed {TestKeyboard?.pKey.isPressed}";
        internal bool EditorKeysDisabled => toolBarrier == null && !buildKey.shouldBeEnabled && !undoKey.shouldBeEnabled && !redoKey.shouldBeEnabled &&
            toolKeys.TrueForAll(k => k.Action?.enabled != true && k.AxisBarrier == null);

        internal bool CameraShortcutState(bool held)
        {
            foreach (var key in toolKeys)
            {
                if (key.AxisBarrier == null) continue;
                if (key.AxisBarrier.blocked != (held && key.Mode == WorkMode.Smooth)) return false;
                foreach (var action in key.AxisBarrier.actions)
                {
                    if (action.mapName != "Camera") continue;
                    Mod.Log.Info($"Camera shortcut {action.title} for {key.Mode}, blocked {key.AxisBarrier.blocked}, mask {action.mask}");
                    if (key.AxisBarrier.blocked && (action.mask & Game.Input.InputManager.DeviceType.Keyboard) != 0) return false;
                }
            }
            return true;
        }

        internal bool CheckToolBarrier(bool requireRecolor)
        {
            bool painter = false;
            if (toolBarrier == null || !toolBarrier.blocked ||
                toolBarrier.mask != Game.Input.InputManager.DeviceType.Keyboard) return false;
            foreach (var other in toolBarrier.actions)
            {
                foreach (var binding in other.bindings)
                {
                    if (!binding.isSet || binding.device != Game.Input.InputManager.DeviceType.Keyboard) continue;
                    Mod.Log.Info($"Noodle shortcut shared with {other.title}, binding {ShortcutLabel(binding)}, mask {other.mask}");
                    if (other.name == "ActivateColorPainter" && ShortcutLabel(binding) == "Shift + P") painter = true;
                }
                if (other.map == toggleKey.map || (other.mask & Game.Input.InputManager.DeviceType.Keyboard) != 0) return false;
            }
            return !requireRecolor || painter;
        }

        internal bool ToolLabelsMatch
        {
            get
            {
                var expected = new HashSet<WorkMode>();
                foreach (var item in Mod.Settings.ToolBindings())
                    if (!expected.Add(item.Mode)) return false;
                if (!expected.Contains(WorkMode.SuperNode) || toolKeys.Count != expected.Count) return false;
                return toolKeys.TrueForAll(k => expected.Remove(k.Mode) && k.Label == ShortcutLabel(k.Binding) &&
                    !Game.Input.Usages.TestAny(k.Binding.usages, Mod.Settings.ToggleToolbar.usages));
            }
        }

        internal bool CheckLoopProfile()
        {
            if (sampledPath?.Crossing == null || sampledPath != tool.DisplayPath) return false;
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (int i = 0; i < grades.Length; i++)
            {
                if (grades[i] < min) min = grades[i];
                if (grades[i] > max) max = grades[i];
                SetCursor(i);
                if (Math.Abs(tool.CursorFraction * sampledPath.Length - distances[i]) > .001) return false;
            }
            SetCursor(-1);
            if (tool.CursorFraction >= 0 || !(min < 0 && max > 0)) return false;
            for (int i = 0; i <= 10000; i++)
            {
                double g = sampledPath.GradeAt(i * sampledPath.Length / 10000);
                if (g < min - 1e-6 || g > max + 1e-6) return false;
            }
            Mod.Log.Info($"PASS loop profile {min:F3}% to {max:F3}%, {grades.Length} map probes");
            return true;
        }
    }

    public sealed partial class ConnectTool
    {
        private Handle parallelPress;

        private Handle TestGrip(Grip kind)
        {
            int i = Array.FindIndex(handles, 0, handleCount, h => h.Kind == kind);
            if (i < 0) throw new Exception("Missing map handle " + kind);
            return handles[i];
        }

        internal void CheckLoopGuide()
        {
            CollectHandles();
            var radius = TestGrip(Grip.Radius);
            if (math.distance(radius.Guide, TestGrip(Grip.Centre).Point) > .01f ||
                math.distance(radius.Guide.xz, radius.Point.xz) < 1)
                throw new Exception("Loop radius guide missed the centre");
            Mod.Log.Info("PASS loop radius guide ends at the centre handle");
        }

        internal void CheckFollowGrip(float2 tip, float2 direction)
        {
            CollectHandles();
            var gap = TestGrip(Grip.Gap);
            var reach = gap.Point.xz - tip;
            if (math.abs(math.dot(reach, direction)) > .05f || math.dot(reach, gap.Direction) < 6 ||
                math.abs(math.dot(direction, gap.Direction)) > .001f)
                throw new Exception("Gap grip does not measure sideways from the tip of the ramp");
        }

        private float2 bendTarget;
        internal void TestBendDrag(bool check)
        {
            CollectHandles();
            var bend = TestGrip(Grip.Bend);
            if (!check)
            {
                var along = new float2(-bend.Direction.y, bend.Direction.x);
                var delta = bend.Direction * 2 + along * 7;
                bendTarget = bend.Point.xz + delta;
                previousStroke = default;
                DragCurve(bend, delta);
                return;
            }
            if (math.distance(bend.Point.xz, bendTarget) > .05f || Pending?.Reference == null)
                throw new Exception($"Curve handle stopped at {bend.Point.xz}, expected {bendTarget}");
            Mod.Log.Info("PASS curve handle moves 7 m along and 2 m across in a single drag");
        }

        // Both path fixtures start due east. Exercise the actual map grips
        // in world space, independently of the camera and panel controls.
        internal void TestAlignmentDrag(float degrees, float offset)
        {
            CollectHandles();
            Handle Find(Grip kind, string icon)
            {
                int index = Array.FindIndex(handles, 0, handleCount, h => h.Kind == kind);
                if (index < 0 || HandleIcon(kind) != icon) throw new Exception("Missing " + icon + " grip");
                return handles[index];
            }
            var rotate = Find(Grip.Rotate, "rotate");
            var shift = Find(Grip.Across, "offset");
            Find(Grip.Taper, Design.Mode == WorkMode.Merge ? "mergeLength" : "taper");
            var original = rotate.Direction;
            float angle = math.radians(degrees);
            var target = math.cos(angle) * original + math.sin(angle) * MathUtils.Right(original);
            DragAlignment(shift, new float2(5, -offset));
            DragAlignment(rotate, target - original);
        }

        internal void CheckAlignmentDrag(float degrees, float offset)
        {
            float angle = math.radians(degrees);
            var forward = new float2(math.cos(angle), -math.sin(angle));
            var normal = MathUtils.Right(forward);
            bool divide = Design.Mode == WorkMode.Divide;
            var pivot = divide ? Design.Pick.Position.xz + new float2((float)(Design.Taper * (1 - ParallelFork.TurnFraction)), 0) :
                (Design.Inlet.Position.xz + Design.Outlet.Position.xz) * .5f;
            if (Math.Abs(Design.Bearing - degrees) > .01 || Math.Abs(Design.Across - offset) > .01)
                throw new Exception("Map drag changed the wrong angle or offset");
            void CheckEnd(ConnectPath path, float expected)
            {
                var tip = path.At(path.Length);
                if (math.distance(new float2((float)tip.Tx, -(float)tip.Ty), forward) > .0001f ||
                    math.abs(math.dot(At(tip).xz - pivot, normal) - expected) > .01f)
                    throw new Exception("Incorrect turn or side offset at " + Design.Mode + " end");
            }
            if (divide)
            {
                float side = Design.Pick.Right ? 1 : -1;
                if (Math.Abs(Design.Gap - 18) > .01) throw new Exception("Turning the pair changed its gap");
                CheckEnd(Design.Path, offset + side * (18 + Design.First.Width) * .5f);
                CheckEnd(Design.Other, offset - side * (18 + Design.Second.Width) * .5f);
                CollectHandles();
                foreach (var kind in new[] { Grip.Taper, Grip.Run, Grip.Rotate })
                {
                    int i = Array.FindIndex(handles, 0, handleCount, h => h.Kind == kind);
                    if (i < 0 || math.abs(math.dot(handles[i].Point.xz - pivot, normal) - offset) > .01f)
                        throw new Exception(kind + " is off the centreline between the two arms");
                }
            }
            else CheckEnd(Design.Stem, offset);
            Mod.Log.Info("PASS " + Design.Mode + " map rotation and side offset");
        }

        // Capture the real map grip once per press. Calculate each cursor
        // position from the straight source, independently of the grip axis.
        internal void TestParallelDrag(double signedGap, bool press = false)
        {
            if (press)
            {
                CollectHandles();
                int index = Array.FindIndex(handles, 0, handleCount, h => h.Kind == Grip.Gap);
                if (index < 0) throw new Exception("No Parallel handle");
                parallelPress = handles[index];
            }
            var axis = Design.Chain.Axis(0);
            var normal = MathUtils.Right(math.normalize(axis.d.xz - axis.a.xz));
            double distance = Math.Sign(signedGap) * (Design.Chain.Sections[0].Width + Math.Abs(signedGap));
            var cursor = (axis.a.xz + axis.d.xz) * .5f + (float)distance * normal;
            DragParallel(parallelPress, cursor - parallelPress.Point.xz);
        }
    }

    public sealed partial class MapSmokeTest
    {
        private int interactionStep, inputWait;
        private readonly List<HighwayPick> grips = new List<HighwayPick>();
        private MoveEdit[] groupEdits;
        private HighwayPick rampJoin;
        private RoadPlan armPlan, lanePlan, cornerPlan;
        private bool fitFailed;
        private readonly float3[] laneMouths = new float3[3];
        private Keyboard testKeys;
        private bool sawCommandUndo;
        private void CheckCommandUndo()
        {
            if (testKeys.leftMetaKey.isPressed && new ShortcutModifiers(false, true, true, false).Pressed(testKeys, Mod.Settings.Undo))
                sawCommandUndo = true;
        }
        private Game.Input.ProxyBinding originalToggle;
        private Game.Input.ProxyBinding reboundToggle;

        private KeyboardState ToggleChord(Game.Input.ProxyBinding binding, bool modifiersOnly = false)
        {
            var keys = new List<Key>();
            Key Resolve(string path)
            {
                string name = path.Substring(path.LastIndexOf('/') + 1);
                switch (name.ToLowerInvariant())
                {
                    case "shift": return Key.LeftShift;
                    case "ctrl": return Key.RightCtrl;
                    case "alt": return Key.LeftAlt;
                    default: return ((UnityEngine.InputSystem.Controls.KeyControl)testKeys[name]).keyCode;
                }
            }
            foreach (var modifier in binding.modifiers)
                if (!string.IsNullOrEmpty(modifier.m_Path)) keys.Add(Resolve(modifier.m_Path));
            if (!modifiersOnly) keys.Add(Resolve(binding.path));
            return new KeyboardState(keys.ToArray());
        }
        private Mouse testPointer;

        // Unity may start synthetic devices disabled in a background test.
        // Touch only the disposable devices created by this suite.
        private static T TestDevice<T>() where T : InputDevice
        {
            var device = InputSystem.AddDevice<T>();
            if (!device.enabled) InputSystem.EnableDevice(device);
            return device;
        }

        private HighwayCatalog.Entry PracticeStreet(int lanes, int back = 0)
        {
            foreach (var e in tool.Highways.Entries)
            {
                if (!e.RegularStreet || e.Back != back || e.Lanes != lanes) continue;
                if (back == 2 ? e.Width == 24 && Math.Abs(e.Offsets[0]) < 5 :
                    e.Width == 16 && Math.Abs(e.Offsets[0]) < 4) return e;
            }
            throw new Exception($"Missing standard {lanes}+{back} street");
        }

        private void RunInteractions()
        {
            try { RunInteractionStep(); }
            catch (Exception error) when (interactionStep > 21 && interactionStep <= 467 && editorChecks.Count == 0)
            {
                // The shared seed is in place. Preserve this failure but
                // collect results from the independent checks in this load.
                editorErrors.Add("interaction step " + (interactionStep - 1));
                Mod.Log.Warn("Interaction failure: " + error);
                if (testKeys?.added == true) InputSystem.RemoveDevice(testKeys);
                if (testPointer?.added == true) InputSystem.RemoveDevice(testPointer);
                StartEditorChecks();
                interactionStep = 467;
            }
        }

        private int toolShortcutStep;
        private void CheckToolShortcuts()
        {
            int step = toolShortcutStep++;
            var d = tool.Design;
            void Need(bool ok, string message)
            {
                if (!ok) throw new Exception(message + " " + World.GetExistingSystemManaged<ConnectUISystem>().ShortcutDiagnostics);
            }
            if (step == 0)
            {
                var ui = World.GetExistingSystemManaged<ConnectUISystem>();
                Need(ui.ToolLabelsMatch, "Tool shortcut labels or scope");
                testKeys = TestDevice<Keyboard>();
                ui.TestKeyboard = testKeys;
                ui.TestPriority = false;
                InputSystem.QueueStateEvent(testKeys, new KeyboardState(Key.LeftMeta));
            }
            if (step == 5)
            {
                var command = new ShortcutModifiers(false, true, true, false);
                var system = new ShortcutModifiers(true, false, false, true);
                Need(command.Control && command.RemappedControl && !command.SystemHeld && system.SystemHeld &&
                    !system.Control && new ShortcutModifiers(true, true, true, true).SystemHeld, "Windows modifier precedence");
                InputSystem.QueueStateEvent(testKeys, new KeyboardState(Key.LeftMeta, Key.LeftShift, Key.S));
            }
            if (step == 9)
            {
                Need(tool.ToolbarOnly, "Screenshot chord activated Smooth");
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
                Mod.Log.Info("PASS reserved screenshot chord and swapped Control and Command modifiers");
            }
            if (step == 12)
            {
                var ui = World.GetExistingSystemManaged<ConnectUISystem>();
                Need(ui.NativeKeysAvailable(), "Native shortcuts blocked while priority off");
                Mod.Log.Info("PASS priority off keeps native keys and hides unavailable shortcuts");
                ui.TestPriority = true;
            }
            if (step == 14)
                Need(World.GetExistingSystemManaged<ConnectUISystem>().CheckToolBarrier(Has("RecolorShortcuts")), "Tool shortcut priority");
            if (step == 14 || step == 22 || step == 30)
                InputSystem.QueueStateEvent(testKeys, ToggleChord(step == 14 ? Mod.Settings.SelectDraw :
                    step == 22 ? Mod.Settings.SelectParallel : Mod.Settings.SelectSmooth));
            if (step == 18 || step == 26 || step == 34)
            {
                Need(World.GetExistingSystemManaged<ConnectUISystem>().CameraShortcutState(step == 34), "Camera shortcut state");
                var expected = step == 18 ? WorkMode.Draw : step == 26 ? WorkMode.Parallel : WorkMode.Smooth;
                Need(tool.Active && d.Mode == expected, $"Expected {expected} shortcut, got {d.Mode}, active {tool.Active}");
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
            }
            if (step == 38)
            {
                Need(World.GetExistingSystemManaged<ConnectUISystem>().CameraShortcutState(false), "Camera shortcut still blocked");
                tool.Command("cancel");
                Mod.Log.Info("PASS tool shortcut labels and switching Draw, Parallel and Smooth");
                InputSystem.onAfterUpdate += CheckCommandUndo;
                InputSystem.QueueStateEvent(testKeys, new KeyboardState(Key.LeftMeta, Key.Z));
            }
            if (step == 43)
            {
                InputSystem.onAfterUpdate -= CheckCommandUndo;
                World.GetExistingSystemManaged<ConnectUISystem>().TestKeyboard = null;
                World.GetExistingSystemManaged<ConnectUISystem>().TestPriority = null;
                InputSystem.RemoveDevice(testKeys);
                if (ConnectUISystem.ShortcutLabel(Mod.Settings.Undo) == "Ctrl + Z")
                {
                    Need(sawCommandUndo, "Remapped Command missed Ctrl+Z");
                    Mod.Log.Info("PASS simulated Command maps to configured Ctrl+Z");
                }
                Need(World.GetExistingSystemManaged<ConnectUISystem>().EditorKeysDisabled, "Tool keys remained active");
                tool.Command("open");
            }
        }

        private void RunInteractionStep()
        {
            int step = interactionStep++;
            var d = tool.Design;
            float3 P(float x, float z) => origin + new float3(x, 0, z);
            float3 Row(int i, int j) => P(-420 + i * 68, 280 + 90 * j);
            var delta = new float3(3, 0, 11);
            var loopStart = P(-125, -205);
            var loopEnd = P(-125, -359);
            var wideEnd = P(130, 180);
            var narrowStart = P(280, 180);
            // The longer approach used to swing about 25 m away from the
            // corner. Keep the second road a little off the world axes.
            var cornerA = P(90, -160);
            var exit = new float3(math.sin(math.radians(3f)), 0, math.cos(math.radians(3f)));
            var cornerB = cornerA + new float3(220, 0, 0) + 60 * exit;
            void Need(bool ok, string message)
            {
                if (ok) return;
                TracePreview();
                throw new Exception($"Interaction {step}: {message}. {tool.BuildStatus} {tool.MoveNote}");
            }
            HighwayPick NodeAt(float3 at, WorkMode mode)
            {
                var edge = GradeEdge(at, false);
                var node = EntityManager.GetComponentData<Edge>(edge).m_End;
                bool ok = HighwayPick.TryPick(EntityManager, node, at, mode, left, out var pick, out var reason);
                Need(ok && pick.Node == node, "No pick at " + at + " " + reason);
                return pick;
            }
            void CheckGrips(bool moved, float centreRise = 0)
            {
                Need(d.Selection.Length == grips.Count && d.Placing, "Selection lost");
                foreach (var grip in grips)
                {
                    var position = EntityManager.GetComponentData<Node>(grip.Node).m_Position;
                    Need(math.distance(position, grip.Position + (moved ? delta : float3.zero) + new float3(0, centreRise, 0)) < .015f,
                        "Group displacement changed at " + position);
                }
            }
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 360;
                foreach (var gate in tool.Highways.Entries)
                {
                    if (gate.PrefabName != "HarborGateRoad01") continue;
                    var catalog = tool.Highways;
                    var street = PracticeStreet(1, 1);
                    Need(!gate.AutomaticRoad && catalog.DrawType(Entity.Null, street.Prefab) == street &&
                        catalog.Variant(PracticeStreet(2, 1).Prefab, 1, 1)?.RegularStreet == true,
                        "Auto selected a special road for an ordinary street");
                    Need(catalog.DrawType(gate.Prefab, street.Prefab) == gate &&
                        catalog.DrawType(Entity.Null, gate.Prefab) == gate, "Draw lost the selected port gate");
                    Mod.Log.Info($"PASS {gate.Name} available by choice or snap, ordinary streets stay ordinary");
                }
                var courses = new List<NetCourse>();
                var types = new List<Entity>();
                void Straight(float3 from, float3 to, int lanes, float3? logical = null, bool street = false, int back = 0)
                {
                    var course = RoadPlan.Course(NetUtils.StraightCurve(from, to), Entity.Null, Entity.Null, 0, 1);
                    if (logical.HasValue) course.m_StartPosition.m_Position = logical.Value;
                    courses.Add(course);
                    types.Add((street ? PracticeStreet(lanes, back) : tool.Highways.Stock(lanes)).Prefab);
                }
                for (int j = 0; j < 2; ++j)
                for (int i = 0; i < 5; ++i)
                {
                    Straight(Row(i, j), Row(i + 1, j), 2);
                    // Group redo leaves both of these rows displaced. Use
                    // untouched, equally spaced nodes for later grip tests.
                    Straight(EditorRow(i, j), EditorRow(i + 1, j), 2);
                }
                Straight(P(465, 150), P(535, 175), 1);
                Straight(P(535, 175), P(605, 150), 1);
                // Two straight, same-prefab highways with a shared logical
                // node and a 2 m lateral offset at their mouths.
                Straight(P(100, 60), P(225, 60), 2);
                Straight(P(225, 62), P(350, 62), 2, P(225, 60));
                Straight(P(55, 365), P(185, 365), 3);
                Straight(P(185, 365), P(300, 365), 3);
                Straight(P(300, 365), P(430, 365), 3);
                Straight(loopStart - new float3(88, 0, 0), loopStart, 3);
                Straight(loopEnd, loopEnd - new float3(88, 0, 0), 3);
                // A pre-existing 3% to level to 2% step, read in both
                // directions to check the unedited approach tangents.
                Straight(P(-550, -220) + new float3(0, 2.4f, 0), P(-470, -220), 1);
                Straight(P(-470, -220), P(-400, -220), 1);
                Straight(P(-400, -220), P(-330, -220), 1);
                Straight(P(-330, -220), P(-260, -220), 1);
                Straight(P(-260, -220), P(-180, -220) + new float3(0, 1.6f, 0), 1);
                // Continuous stock highways, a lane drop, and an undivided
                // street that widens into a divided one. Alternate storage
                // direction on the street independently of driving direction.
                for (int i = 0; i < 6; ++i)
                {
                    float x = -620 + i * 60;
                    Straight(P(x, -140), P(x + 60, -140), i < 3 ? 3 : 2);
                    var west = P(x, -315);
                    var eastEnd = P(x + 60, -315);
                    int lanes = i < 3 ? 1 : 2;
                    bool invert = i == 1 || i == 4;
                    Straight(invert ? eastEnd : west, invert ? west : eastEnd, lanes, street: true, back: lanes);
                }
                // A lane gain at A and a lane drop at B. Neither taper
                // has a dedicated lane for this new movement.
                Straight(P(-260, -535), P(-180, -535), 2);
                Straight(P(-180, -535), P(-100, -535), 3);
                Straight(P(-65, -652), P(15, -652), 3);
                Straight(P(15, -652), P(95, -652), 2);
                // A true right angle with room for both offset copies.
                Straight(P(458, -55), P(546, -55), 2);
                Straight(P(546, -55), P(546, 33), 2);
                Straight(P(-500, -60), P(-315, -60), 3);
                Straight(P(-285, 0), P(-100, 0), 3);
                Straight(P(265, -310), P(315, -310), 1);
                Straight(P(385, -270), P(572, -270), 1);
                // The two-lane approach lines up with lanes 3 and 4.
                Straight(P(-170, -760), P(-80, -760), 2);
                Straight(P(80, -756), P(170, -756), 4);
                Straight(P(-160, 413), P(-80, 413), 4);
                Straight(P(-210, -710), P(-130, -710), 2, street: true, back: 1);
                Straight(cornerA - new float3(80, 0, 0), cornerA, 1);
                Straight(cornerB, cornerB + 80 * exit, 1);
                Straight(P(-525, -405), P(-400, -405), 3, street: true);
                Straight(P(-250, -405), P(-125, -405), 2, street: true);
                Straight(P(125, -635), P(325, -635), 1);
                Straight(P(325, -515), P(125, -515), 1);
                Straight(P(-580, 90), P(-440, 90), 1);
                Straight(P(-440, 210), P(-580, 210), 1);
                Straight(P(-435, 530), P(-245, 530), 1, street: true, back: 1);
                // Independent streets for automatic crossings, terminal
                // branches, node reuse and independent crossings.
                Straight(P(480, 310), P(615, 310), 1, street: true, back: 1);
                Straight(P(70, 520), P(240, 520), 1, street: true, back: 1);
                Straight(P(290, 520), P(455, 520), 1, street: true, back: 1);
                Straight(P(-80, 520), P(-10, 520), 1, street: true, back: 1);
                Straight(P(-10, 520), P(45, 520), 1, street: true, back: 1);
                Straight(P(-460, -540), P(-290, -540), 1, street: true, back: 1);
                Straight(P(5, 180), wideEnd, 2, street: true, back: 2);
                // The single lane should head east from B. The catalog
                // normally orients the double lane in the forward direction.
                var far = P(405, 180);
                bool east = PracticeStreet(2, 1).Reverse;
                Mod.Log.Info($"Test street pair {PracticeStreet(2, 2).Name} to {PracticeStreet(2, 1).Name}");
                Straight(east ? narrowStart : far, east ? far : narrowStart, 2, street: true, back: 1);
                retryBend = new Bezier4x3(P(8, -460), P(65, -460), P(115, -442), P(148, -403));
                courses.Add(RoadPlan.Course(retryBend, Entity.Null, Entity.Null, 0, 1));
                types.Add(tool.Highways.Stock(2).Prefab);
                followBend = new Bezier4x3(P(60, -805), P(125, -805), P(182, -783), P(218, -741));
                courses.Add(RoadPlan.Course(followBend, Entity.Null, Entity.Null, 0, 1));
                types.Add(tool.Highways.Stock(2).Prefab);
                // A surveyed highway can carry a small change of heading
                // at every intermediate node, including inside the taper.
                var turns = new[] {
                    new Bezier4x3(P(-590, -812), P(-565, -812), P(-539, -808), P(-516, -802)),
                    new Bezier4x3(P(-516, -802), P(-493, -795), P(-468, -782), P(-448, -768)),
                    new Bezier4x3(P(-448, -768), P(-428, -755), P(-409, -735), P(-397, -714))
                };
                followFirst = turns[0].a;
                followLast = turns[2].d;
                foreach (var turn in turns)
                {
                    courses.Add(RoadPlan.Course(turn, Entity.Null, Entity.Null, 0, 1));
                    types.Add(tool.Highways.Stock(2).Prefab);
                }
                tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
            }
            if (step == 12) Apply("Seed interaction cases");

            if (step == 21)
            {
                tool.Command("move");
                grips.Add(NodeAt(Row(1, 0), WorkMode.Move));
                grips.Add(NodeAt(Row(3, 0), WorkMode.Move));
                grips.Add(NodeAt(Row(4, 1), WorkMode.Move));
                // Virtual input is confined to this test process. Release
                // both buttons before the next tool update to catch lost taps.
                testKeys = TestDevice<Keyboard>();
                testPointer = TestDevice<Mouse>();
            }
            if (step >= 22 && step <= 31)
            {
                int press = (step - 22) / 2;
                if (step % 2 == 0)
                {
                    inputWait = 0;
                    InputSystem.QueueStateEvent(testKeys, new KeyboardState(press % 2 == 0 ? Key.LeftShift : Key.RightShift));
                    InputSystem.QueueStateEvent(testPointer, new MouseState().WithButton(MouseButton.Left));
                    InputSystem.QueueStateEvent(testPointer, new MouseState());
                    InputSystem.QueueStateEvent(testKeys, new KeyboardState());
                }
                else
                {
                    // The game can run a simulation tick before Unity next
                    // processes the device queue. Never resend a missed click.
                    if (!tool.ReceivedShiftClick && ++inputWait < 10)
                    {
                        --interactionStep;
                        return;
                    }
                    Need(tool.ReceivedShiftClick, $"Shift click lost between updates (keys {testKeys.enabled}, mouse {testPointer.enabled})");
                    if (inputWait > 0) Mod.Log.Info($"Shift click arrived after {inputWait} extra ticks");
                    tool.PressNetwork(grips[press < 3 ? press : 1]);
                    Need(d.Selection.Length == (press < 3 ? press + 1 : press - 1), "Shift selection count");
                }
            }
            if (step == 32)
            {
                InputSystem.RemoveDevice(testPointer);
                InputSystem.RemoveDevice(testKeys);
                Need(!tool.ReceivedShiftClick, "Shift click repeated");
                Mod.Log.Info("PASS left and right Shift clicks, quick release and deselect");
                tool.PickNetwork(grips[0]);
                CheckGrips(false);
                tool.PlaceNetwork(grips[0].Position + delta);
            }
            if (step == 39)
            {
                groupEdits = tool.Pending?.Moves;
                Need(tool.CanBuild && groupEdits?.Length == 2, "Expected two separate stretches in one preview");
                tool.ReleaseMove(true, true);
            }
            if (step == 48)
            {
                CheckGrips(true);
                Need(tool.CanRetune && tool.CanUndo, "No group undo or stiffness adjustment");
                tool.Command("set-stiffness:77");
            }
            if (step == 59) Apply("Apply group stiffness");
            if (step == 70)
            {
                CheckGrips(true);
                tool.Command("undoMove");
            }
            if (step == 81)
            {
                CheckGrips(true);
                foreach (var edit in groupEdits)
                    Need(edit.Target.Read(EntityManager, edit.Pivot) != null, "Undo skipped the drag");
                Need(d.Stiffness == 45 && tool.CanRetune && tool.CanRedo, "History after stiffness");
                tool.Command("undoMove");
            }
            if (step == 92)
            {
                CheckGrips(false);
                foreach (var edit in groupEdits)
                    Need(edit.Source.Read(EntityManager, edit.Pivot) != null, "Group undo lost geometry");
                tool.Command("redoMove");
            }
            if (step == 103)
            {
                CheckGrips(true);
                tool.Command("redoMove");
            }
            if (step == 114)
            {
                CheckGrips(true);
                Need(!tool.CanRedo && d.Stiffness == 77, "Stiffness redo");
                Mod.Log.Info("PASS three grips across two roads, independent stiffness undo/redo and selection");
                tool.Command("reset");
                tool.Command("single");
                grips.Clear();
                // Existing roads can have independent vertical and lateral
                // mouth offsets at one logical node. The profile used to
                // reject a move before it even reached the native preview.
                var rightId = GradeEdge(P(350, 62), false);
                var right = EntityManager.GetComponentData<Curve>(rightId);
                right.m_Bezier.a.y += .125f;
                right.m_Bezier.b.y += .125f;
                right.m_Length = MathUtils.Length(right.m_Bezier);
                EntityManager.SetComponentData(rightId, right);
                var seam = NodeAt(P(225, 60), WorkMode.Move);
                Need(seam.Second != null && math.abs(math.distance(seam.FromEnd ? seam.First.Axis.d : seam.First.Axis.a,
                    seam.Second.Ends.m_Start == seam.Node ? seam.Second.Axis.a : seam.Second.Axis.d) - 2) < .015f,
                    "Fixture lacks a real offset");
                grips.Add(seam);
                tool.PickNetwork(seam);
                tool.PlaceNetwork(seam.Position + delta);
            }
            if (step == 126)
            {
                Need(tool.CanBuild, "Offset node would not move");
                groupEdits = tool.Pending.Moves;
                var axes = groupEdits[0].Source.Axes;
                Need(math.abs(axes[0].d.y - axes[1].a.y) > .1f && groupEdits[0].Path != null,
                    "Missing vertical seam or profile");
                tool.ReleaseMove(true, true);
            }
            if (step == 138)
            {
                // The fixture raised one mouth without refreshing the old
                // node. Cities II centres the logical grip between the two.
                CheckGrips(true, .0625f);
                var grip = d.Pick;
                var before = groupEdits[0].Source;
                var after = groupEdits[0].Target;
                Need(after.Read(EntityManager, 1) != null &&
                    math.distance(after.Axes[0].d - before.Axes[0].d, delta) < .015f &&
                    math.distance(after.Axes[1].a - before.Axes[1].a, delta) < .015f &&
                    math.distance(grip.Position, after.Positions[1]) < .015f, "Offset mouths moved relative to the grip");
                tool.Command("undoMove");
            }
            if (step == 150)
            {
                CheckGrips(false, .0625f);
                Need(groupEdits[0].Source.Read(EntityManager, 1) != null, "Undo changed an offset mouth");
                Mod.Log.Info("PASS move and exact undo at a shared node with 2 m lateral and 0.125 m vertical offsets");
                tool.Command("split");
                rampJoin = NodeAt(P(185, 365), WorkMode.Split);
                Need(rampJoin.HoldLast, "Far end is not attached");
                tool.PickNetwork(rampJoin);
                tool.Command("ramp-remove");
                tool.Command("right");
            }
            if (step == 164)
            {
                armPlan = tool.Pending;
                Apply("Build ramp at an attached straight");
            }
            if (step == 178)
            {
                var c = EntityManager.GetComponentData<Curve>(rampJoin.Second.Id).m_Bezier;
                var old = rampJoin.Second.Axis;
                Need(math.distance(c.a - old.a, c.d - old.d) < .015f && HighwayLanes.Straight(c) &&
                    JoinPoint.Same(c, armPlan.Courses[armPlan.Design.FirstPart].m_Curve), "Ramp rotated the through segment");
                var next = EntityManager.GetComponentData<Curve>(GradeEdge(P(430, 365), false)).m_Bezier;
                Need(math.distance(next.a, P(300, 365)) < .015f && HighwayLanes.Straight(next), "Ramp moved the next road");
                StraightLanes(rampJoin.First.Id, rampJoin.Second.Id, true, "Attached ramp");
                CheckSmoothFork(rampJoin.First.Id, rampJoin.Node, rampJoin.Second.Id);
                Mod.Log.Info("PASS ramp aligned the through lanes without rotating or moving the next road");
                tool.Command("connect");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(loopStart, false), loopStart, out a, out _), "Loop A");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(loopEnd, true), loopEnd, out b, out _), "Loop B");
                var streetA = P(-400, -405);
                var streetB = P(-250, -405);
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(streetA, false), streetA, out var avenue, out _), "Street A");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(streetB, true), streetB, out var street, out _), "Street B");
                var narrow = P(385, -270);
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(narrow, true), narrow, out var one, out _), "Highway B");
                void Picks(HighwayLanes first, HighwayLanes second)
                {
                    tool.Command("reset");
                    tool.Session.Pick(first);
                    tool.Session.Pick(second);
                }
                var ramp = tool.Highways.Stock(1);
                Need(tool.Highways.RampRecommendation == ramp, "Missing one-lane highway recommendation");
                Picks(a, b);
                Need(tool.Connector == tool.Highways.Stock(3), "Same highway default");
                Picks(a, one);
                Need(tool.Connector == ramp, "Narrow highway at B");
                Picks(one, a);
                Need(tool.Connector == ramp, "Narrow highway at A");
                Picks(a, b);
                tool.Command("road-" + ramp.Index);
                Picks(avenue, street);
                Need(tool.Connector == PracticeStreet(2), "Highway preference leaked into a street");
                tool.Command("road-" + PracticeStreet(3).Index);
                Picks(a, b);
                Need(tool.Connector == ramp, "Forgot preferred highway");
                tool.Command("road-0");
                Need(tool.Connector == tool.Highways.Stock(3), "Auto did not restore highway matching");
                Picks(avenue, street);
                Need(tool.Connector == PracticeStreet(3), "Forgot preferred street");
                tool.Command("road-0");
                Need(tool.Connector == PracticeStreet(2), "Auto did not restore street matching");
                Mod.Log.Info("PASS Connect matched both highway widths and streets, remembered separate choices and restored Auto");
                Picks(a, b);
                tool.Command("loop");
                tool.Command("over");
                tool.Command("road-" + ramp.Index);
                if (tool.Session.Slide) tool.Command("slide");
            }
            for (int lane = 1; lane <= 3; ++lane)
            {
                if (step == 180 + (lane - 1) * 18)
                {
                    tool.Command("set-a:" + lane);
                    tool.Command("set-b:" + lane);
                    if (lane == 3)
                    {
                        tool.Command("under");
                        tool.Command("set-grade:-5");
                    }
                }
                if (step != 194 + (lane - 1) * 18) continue;
                var plan = tool.Pending;
                Need(plan != null && plan.Start.Contact.HasValue && plan.End.Contact.HasValue, "Loop lost lane " + lane);
                var start = plan.Courses[0].m_Curve.a;
                var end = plan.Courses[plan.Courses.Length - 1].m_Curve.d;
                laneMouths[lane - 1] = start;
                Mod.Log.Info($"Loop A{lane} to B{lane} from {start} to {end}, {tool.CanBuild} {tool.BuildStatus}");
                if (!tool.CanBuild) TracePreview();
                Need(tool.CanBuild, "Native loop preview did not connect both selected lanes " + lane);
                Need(math.distance(start, plan.Start.Contact.Value) < .025f &&
                    math.distance(end, plan.End.Contact.Value) < .025f, "Loop centre missed the selected lane");
                if (lane > 1) Need(math.distance(start, laneMouths[lane - 2]) > 2.5f, "Loop did not shift with the lane");
                if (lane == 3)
                {
                    Need(World.GetExistingSystemManaged<ConnectUISystem>().CheckLoopProfile(), "Loop profile or map cursor");
                    tool.CheckLoopGuide();
                    lanePlan = plan;
                    Apply("Build a one-lane loop from lane three");
                }
            }
            if (step == 247)
            {
                var first = EntityManager.GetComponentData<Curve>(GradeEdge(laneMouths[2], true)).m_Bezier;
                Need(math.distance(first.a, lanePlan.Start.Contact.Value) < .025f, "Loop centred after apply");
                var tail = EntityManager.GetComponentData<Curve>(GradeEdge(lanePlan.End.Contact.Value, false)).m_Bezier;
                var junction = EntityManager.GetComponentData<Curve>(b.Edge).m_Bezier;
                double Grade(float3 v) => 100 * v.y / math.length(v.xz);
                double gradeJump = Math.Abs(Grade(tail.d - tail.c) - Grade(junction.b - junction.a));
                Need(!lanePlan.Reference.Crossing.Over && lanePlan.Reference.Crossing.LowerGrade == -5 &&
                    gradeJump < .02, "Built loop ended with a grade step of " + gradeJump);
                Mod.Log.Info($"PASS built -5% exit to level road, actual slope difference {gradeJump:F4}%");
                Need(RouteProbe.Check(EntityManager, a.Edge, b.Edge, out var lanes), "Loop lanes " + lanes);
                Need(PathProbe.Check(World, a.Edge, b.Edge, out var route), "Loop routing " + route);
                Mod.Log.Info("PASS loop picks and built third-lane loop " + lanes + " " + route);
                tool.Command("reset");
                tool.Command("road-" + tool.Highways.Stock(1).Index);
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(P(-500, -60), true), P(-400, -54), out a, out _), "Ramp A");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(P(-100, 0), false), P(-200, -6), out b, out _), "Ramp B");
                tool.Session.Pick(a);
                tool.Command("set-a:1");
                tool.Session.Pick(b);
                tool.Command("set-b:3");
                tool.Command("balance");
            }
            if (step == 249) tool.TestBendDrag(false);
            if (step == 251)
            {
                tool.TestBendDrag(true);
                tool.Command("auto");
            }
            if (step == 256)
            {
                Need(tool.Session.AutoFit && tool.Pending?.Reference != null, "Best fit produced no road");
                Mod.Log.Info("PASS Best fit at balanced highway contacts");
                tool.Command("curve");
            }
            if (step == 260)
            {
                fitFailed = !tool.CanBuild;
                Mod.Log.Info($"Balance with a receiving lane: {tool.CanBuild} {tool.BuildStatus}");
                var s = tool.Session;
                Need(s.ChangeA == 1 && s.ChangeB == 1 && s.AngleA == (s.Anarchy ? 0 : 6) && s.AngleA == s.AngleB,
                    "Wrong angles for added exit and merge lanes");
                Mod.Log.Info($"PASS Balance fork angles {s.AngleA:F1}° and {s.AngleB:F1}°, Anarchy {s.Anarchy}");
                if (!tool.CanBuild) TracePreview();
                tool.Command("reset");
                tool.Command("loop");
                Need(!tool.Session.Over, "A new loop should start on Under.");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(P(315, -310), false), P(315, -310), out a, out _), "Short A");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(P(385, -270), true), P(385, -270), out b, out _), "Short B");
                tool.Session.Pick(a);
                tool.Session.Pick(b);
            }
            if (step == 273)
            {
                Need(!tool.Session.Slide && tool.Session.ShiftA == 0 && tool.Session.ShiftB == 0, "Fixed changed the picks");
                tool.Command("slide");
            }
            if (step == 286)
            {
                var s = tool.Session;
                Mod.Log.Info($"Sliding short ends: {s.ShiftA:F2}/{s.RoomA:F2} and {s.ShiftB:F2}/{s.RoomB:F2}, " +
                    $"radius {s.Radius:F2}, holding {s.HoldingPicks}, {tool.CanBuild} {tool.BuildStatus}");
                Need(tool.CanBuild && s.ShiftA > 1 && s.ShiftB > 1, "Short free approaches did not slide");
                Need(!fitFailed, "Balanced four-lane merge failed");
                Mod.Log.Info("PASS balanced merge and sliding approaches");
                tool.Command("parallel");
                tool.PickNetwork(NodeAt(P(315, -310), WorkMode.Parallel));
                tool.Command("collapse");
            }
            if (step == 291)
            {
                Need(tool.ToolbarOnly && !tool.Active && tool.Pending == null, "Closing a panel left a map tool");
                if (globalAnarchy != null) Need(globalAnarchy.Enabled, "Closing a panel switched Anarchy off");
                tool.Command("parallel");
            }
            if (step == 297)
            {
                Need(tool.Active && !tool.ToolbarOnly && d.CopyBeside && d.Pick != null &&
                    math.distance(d.Pick.Position, P(315, -310)) < .015f,
                    "Parallel did not restore its draft");
                var edge = GradeEdge(P(265, -310), true);
                var node = EntityManager.GetComponentData<Edge>(edge).m_Start;
                Need(HighwayPick.TryPick(EntityManager, node, P(265, -310), WorkMode.Parallel, left,
                    out var end, out var error), "Parallel end " + error);
                tool.PickNetwork(end);
                tool.Command("copyOpposite");
                tool.Command("right");
                tool.Command("set-gap:4");
            }
            void CheckParallel(bool right, double gap)
            {
                Need(d.Right == right && Math.Abs(d.Gap - gap) < .01 && d.FlipCopy, "Parallel side, gap or direction");
                Need(tool.CanBuild && d.Chain?.Count == 1 && d.Path != null, "Parallel preview");
                var source = d.Chain.Axis(0);
                var normal = MathUtils.Right(math.normalize(source.d.xz - source.a.xz));
                var copy = tool.Pending.Courses[0].m_Curve;
                var distance = math.dot(copy.a.xz - source.a.xz, normal);
                Need(Math.Abs(distance - (right ? 1 : -1) * (d.Chain.Sections[0].Width + gap)) < .015 &&
                    copy.a.x > copy.d.x, "Parallel copy was on the wrong side or reversed");
            }
            if (step == 310) { CheckParallel(true, 4); tool.TestParallelDrag(-7.5, true); }
            if (step == 323) { CheckParallel(false, 7.5); tool.TestParallelDrag(5); }
            if (step == 336) { CheckParallel(true, 5); tool.TestParallelDrag(-4); }
            if (step == 349) { CheckParallel(false, 4); tool.Command("set-gap:-2.5"); }
            if (step == 355)
            {
                Need(d.Gap == -2.5 && !d.Right && d.FlipCopy && tool.Pending != null && !tool.NeedsReview &&
                    tool.CanBuild == tool.NativeAllowed, "Parallel rejected a requested overlap");
                if (tool.Anarchy.Enabled) CheckParallel(false, -2.5);
                Mod.Log.Info($"PASS Parallel overlap -2.5 m, Anarchy {tool.Anarchy.Enabled}, game {tool.NativeAllowed}");
                tool.TestParallelDrag(8, true);
            }
            if (step == 362)
            {
                CheckParallel(true, 8);
                Mod.Log.Info("PASS Parallel grip crossed both ways, preserving direction and edge gap");
                tool.Command("connect");
                var narrow = PracticeStreet(2, 1);
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(wideEnd, false), wideEnd, out a, out _, true, left)
                    && a.Count == 2 && a.Opposite == 2, "Wide street at A");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(narrowStart, narrow.Reverse), narrowStart, out b, out _, false, left)
                    && b.Count == 1 && b.Opposite == 2, "Asymmetric street at B");
                tool.Session.Pick(a);
                tool.Session.Pick(b);
            }
            if (step == 378)
            {
                var entry = tool.Pending?.BuildType;
                Need(entry != null && entry.Prefab == PracticeStreet(2, 1).Prefab && entry.Lanes == 1 && entry.Back == 2,
                    "Preview reversed the narrower street at B");
                Need(tool.BuildStatus.EndsWith("1 out · 2 back"), "Incorrect asymmetric street lane count");
                var arrows = new PreviewArrows(entry);
                Need(arrows.Both && (arrows.Outward - arrows.Return) * (left ? -1 : 1) > 2,
                    "Green arrows do not follow the two street carriageways");
                Mod.Log.Info($"PASS street preview arrows at {arrows.Outward:F2} and {arrows.Return:F2} m, LHT {left}");
                Apply("Auto 2+2 to 1+2 street");
            }
            if (step == 395)
            {
                Need(PathProbe.Check(World, a.Edge, b.Edge, out string forward, both: true), "Street A to B " + forward);
                Need(PathProbe.Check(World, b.Edge, a.Edge, out string back, both: true), "Street B to A " + back);
                Need(RouteProbe.Check(EntityManager, b.Edge, a.Edge, out string lanes, both: true), "Return lanes " + lanes);
                Mod.Log.Info("PASS Auto built a 1+2 street matching B, both directions routed and both return lanes connected");
                tool.Command("reset");
                tool.Command("road-0");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(cornerA, false), cornerA, out a, out _), "Corner A");
                Need(HighwayLanes.TryPick(EntityManager, GradeEdge(cornerB, true), cornerB, out b, out _), "Corner B");
                tool.Session.Pick(a);
                tool.Session.Pick(b);
            }
            if (step == 410)
            {
                cornerPlan = tool.Pending;
                var path = cornerPlan?.Reference;
                Need(path != null && !path.IsLoop && path.Pieces.Count == 4 &&
                    Math.Abs(path.Pieces[0].Length - 160) < .05 && path.Pieces[0].Start == 0 && path.Pieces[0].End == 0,
                    "Corner lost its straight approach");
                var arrows = new PreviewArrows(cornerPlan.BuildType);
                Need(!arrows.Both && !arrows.Reverse && arrows.Scale > 0, "One-way corner should only point forward");
                tool.Command("set-bend:2");
            }
            if (step == 423)
            {
                var grip = cornerPlan.Reference.BendPoint;
                var edited = tool.Pending?.Reference;
                Need(tool.CanBuild && edited != null && Math.Abs(edited.BendPoint.X - grip.X) < .01 &&
                    Math.Abs(edited.BendPoint.Y - grip.Y - 2) < .01, "Corner handle missed its target");
                tool.Command("set-bend:0");
            }
            if (step == 436)
            {
                Need(tool.CanBuild && Math.Abs(tool.Pending.Reference.Length - cornerPlan.Reference.Length) < .001,
                    "Restoring the corner changed its shape");
                Mod.Log.Info("PASS edited the corner by 2 m and restored the tangent");
                cornerPlan = tool.Pending;
                Apply("Build 87 degree corner");
            }
            if (step == 453)
            {
                Need(PathProbe.Check(World, a.Edge, b.Edge, out var route), "Corner routing " + route);
                Need(RouteProbe.Check(EntityManager, a.Edge, b.Edge, out var lanes), "Corner lanes " + lanes);
                var chain = RouteProbe.Chain(EntityManager, a.Edge, b.Edge);
                // A cubic stays inside the convex hull of its controls. Test
                // all of them against both approach lines after native Apply.
                float away = 0;
                void CheckCorner(float3 p)
                {
                    float fromExit = exit.z * (cornerB.x - p.x) - exit.x * (cornerB.z - p.z);
                    away = math.max(away, -math.min(p.z - cornerA.z, fromExit));
                }
                for (int i = 2; i < chain.Count - 1; i += 2)
                {
                    var c = EntityManager.GetComponentData<Curve>(chain[i]).m_Bezier;
                    CheckCorner(c.a);
                    CheckCorner(c.b);
                    CheckCorner(c.c);
                    CheckCorner(c.d);
                }
                Need(away < .005f, "Corner veered out by " + away);
                Mod.Log.Info("PASS 87 degree Curve with a 160 m straight, outward deviation " + away + " m. " +
                    MeasureRoad.Compare(EntityManager, a.Edge, b.Edge, cornerPlan));
                tool.Command("split");
                tool.Command("ramp-auto");
                tool.PickNetwork(NodeAt(P(-245, 530), WorkMode.Split));
            }
            if (step == 466)
            {
                Need(d.LaneAction == 1 && d.Wider?.Prefab == PracticeStreet(2, 1).Prefab &&
                    d.Second?.Prefab == PracticeStreet(1).Prefab, "Wrong automatic ramp roads");
                Need(tool.CanBuild, "Automatic street ramp blocked");
                Mod.Log.Info("PASS automatic main road and ramp on a two-way street: " + d.Wider.Name + " and " + d.Second.Name);
                StartEditorChecks();
            }
            if (step > 466 && editorChecks.Count != 0)
            {
                RunEditorCheck();
                --interactionStep;
                return;
            }
            if (step == 467)
            {
                tool.Command("draw");
                Need(tool.Drawing && !d.CopyBeside, "Draw did not open independently");
                Mod.Log.Info("PASS toolbar collapse and Parallel resume");
                tool.Command("cancel");
                testKeys = TestDevice<Keyboard>();
                originalToggle = Mod.Settings.ToggleToolbar.Copy();
                InputSystem.QueueStateEvent(testKeys, new KeyboardState(Key.LeftMeta, Key.LeftShift, Key.S));
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
                InputSystem.QueueStateEvent(testKeys, new KeyboardState(
                    ConnectUISystem.ShortcutLabel(originalToggle) == "N" ? Key.R : Key.N));
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
            }
            if (step == 476)
            {
                var ui = World.GetExistingSystemManaged<ConnectUISystem>();
                Need(ui.ToggleEvents == 0 && ui.EditorKeysDisabled, "Unexpected shortcut while closed");
                foreach (var binding in new[] { Mod.Settings.BuildApply, Mod.Settings.Undo, Mod.Settings.Redo })
                    Need(!Game.Input.Usages.TestAny(binding.usages, originalToggle.usages), "Editor shortcut shares global tool usage");
                Mod.Log.Info("PASS Build, Undo and Redo scoped to Noodle and inactive while closed");
                InputSystem.QueueStateEvent(testKeys, ToggleChord(originalToggle));
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
            }
            if (step == 485)
            {
                Need(World.GetExistingSystemManaged<ConnectUISystem>().ToggleEvents == 1,
                    ConnectUISystem.ShortcutLabel(originalToggle) + " missed");
                reboundToggle = originalToggle.Copy();
                reboundToggle.path = originalToggle.path == "<Keyboard>/f9" ? "<Keyboard>/f8" : "<Keyboard>/f9";
                Need(Game.Input.InputManager.instance.SetBinding(reboundToggle, out _), "Cannot rebind shortcut");
            }
            if (step == 490)
            {
                InputSystem.QueueStateEvent(testKeys, ToggleChord(originalToggle));
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
            }
            if (step == 496)
            {
                Need(World.GetExistingSystemManaged<ConnectUISystem>().ToggleEvents == 1, "Old shortcut still active");
                // Exercise a normal held chord after rebinding. The default
                // binding above separately covers same-update press/release.
                InputSystem.QueueStateEvent(testKeys, ToggleChord(reboundToggle, true));
            }
            if (step == 498)
                InputSystem.QueueStateEvent(testKeys, ToggleChord(reboundToggle));
            if (step == 500)
                InputSystem.QueueStateEvent(testKeys, new KeyboardState());
            if (step == 505)
            {
                var ui = World.GetExistingSystemManaged<ConnectUISystem>();
                try
                {
                    Need(ConnectUISystem.ShortcutLabel(Mod.Settings.ToggleToolbar) == ConnectUISystem.ShortcutLabel(reboundToggle),
                        "Stale toolbar shortcut " + ConnectUISystem.ShortcutLabel(Mod.Settings.ToggleToolbar));
                    Need(ui.ToggleEvents == 2, "Rebound shortcut event count " + ui.ToggleEvents);
                }
                finally
                {
                    Game.Input.InputManager.instance.SetBinding(originalToggle, out _);
                    InputSystem.RemoveDevice(testKeys);
                }
            }
            if (step == 510)
            {
                string label = ConnectUISystem.ShortcutLabel(originalToggle);
                Need(ConnectUISystem.ShortcutLabel(Mod.Settings.ToggleToolbar) == label, "Restore shortcut");
                Mod.Log.Info("PASS rebind toolbar and restore " + label + " in memory");
                if (tool.ToolbarOnly || tool.Active) tool.Command("cancel");
                Mod.Log.Info("PASS configured toolbar shortcut, system and previous chords ignored");
                if (editorErrors.Count != 0) throw new Exception("Editor checks failed: " + string.Join(", ", editorErrors));
                Mod.Log.Info("PASS interaction suite");
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
            }
        }
    }
}
