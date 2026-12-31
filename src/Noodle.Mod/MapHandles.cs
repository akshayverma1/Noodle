using System;
using System.Globalization;
using Colossal.Mathematics;
using Game.Common;
using Game.Rendering;
using Game.Tools;
using Noodle.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using Buffer = Game.Rendering.OverlayRenderSystem.Buffer;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private CameraUpdateSystem cameras;
        private enum Grip { None, A, B, Bend, Radius, Centre, Gap, Taper, Run, Move, Peak, Deck, CentreA, CentreB, Rotate, Across, AddNode, RemoveNode, SlideNode }
        private struct Handle
        {
            internal Grip Kind;
            internal float3 Point;
            internal float3 Guide;
            internal float2 Direction;
            internal double Value;
            internal double CopyWidth;
            internal float Size;
            internal Vector3 Viewport;
        }

        private const int MaxHandles = 6;
        private readonly Handle[] handles = new Handle[MaxHandles];

        // UI-space glyphs stay legible as the camera zooms. Publish only
        // changed positions on a separate binding, so moving the camera
        // does not rerender the property panel or interrupt text entry.
        // The game's Unity serializer skips arrays of nested structs
        // in a mod assembly. Use the same flat arrays as the road picker.
        [Serializable]
        private sealed class MarkerSet
        {
            public string[] icons = new string[MaxHandles];
            public int[] x = new int[MaxHandles], y = new int[MaxHandles];
            public bool[] hot = new bool[MaxHandles];
            public int count;
            public float angle;
            public int gradeCount;
            public int[] gradeX = Array.Empty<int>(), gradeY = Array.Empty<int>();
            public float[] before = Array.Empty<float>(), after = Array.Empty<float>();
        }
        private readonly MarkerSet shown = new MarkerSet();
        private float centrelineAngle;
        private static readonly string[] Symbols = { "", "a", "b", "bend", "radius", "center", "gap", "taper", "run", "move", "slope", "level", "center-a", "center-b", "rotate", "offset", "plus", "minus", "slide" };

        private string HandleIcon(Grip kind) => kind == Grip.Move && Design.Sharp ? "corner" :
            kind == Grip.Taper && Design.Mode == WorkMode.Merge ? "mergeLength" : Symbols[(int)kind];

        internal string ChangedMarkers()
        {
            int count = 0;
            float angle = Design.Mode == WorkMode.Divide || Design.Mode == WorkMode.Merge ||
                Design.Mode == WorkMode.Split || Design.CopyBeside ? centrelineAngle : 0;
            bool changed = shown.angle != angle;
            shown.angle = angle;
            if (Active && !Drawing && (Design.Active ? Design.Pick != null || nodeHover != null : Session.A != null))
            {
                for (int i = 0; i < handleCount; ++i)
                {
                    var grip = handles[i];
                    var p = grip.Viewport;
                    if (p.z <= 0 || p.x < 0 || p.y < 0 || p.x > 1 || p.y > 1) continue;
                    int x = (int)math.round(10000 * p.x);
                    int y = (int)math.round(10000 * (1 - p.y));
                    string icon = HandleIcon(grip.Kind);
                    bool hot = over == grip.Kind || dragging.Kind == grip.Kind;
                    changed |= shown.x[count] != x || shown.y[count] != y ||
                        shown.icons[count] != icon || shown.hot[count] != hot;
                    shown.x[count] = x;
                    shown.y[count] = y;
                    shown.icons[count] = icon;
                    shown.hot[count] = hot;
                    ++count;
                }
            }
            changed |= UpdateGradeLabels(count);
            if (!changed && count == shown.count) return null;
            shown.count = count;
            return JsonUtility.ToJson(shown);
        }

        // Label every proposed section against the grade of its source.
        // Always sign both grades in pick order, even on reversed edges.
        private bool UpdateGradeLabels(int pins)
        {
            int previous = shown.gradeCount;
            shown.gradeCount = 0;
            if (!Active || Design.Mode != WorkMode.Slope || plan?.Design != Design ||
                Design.Chain == null || !cameras.TryGetViewer(out var viewer)) return previous != 0;
            var run = Design.Chain;
            int count = plan.RunCuts?.Count ?? run.Count;
            int capacity = math.min(64, count);
            if (shown.gradeX.Length < capacity)
            {
                Array.Resize(ref shown.gradeX, capacity);
                Array.Resize(ref shown.gradeY, capacity);
                Array.Resize(ref shown.before, capacity);
                Array.Resize(ref shown.after, capacity);
            }
            bool changed = false;
            var camera = viewer.camera;
            float aspect = math.max(.1f, camera.aspect);
            bool Overlap(int x, int y)
            {
                for (int j = 0; j < pins; ++j)
                    if (math.abs(x - shown.x[j]) * aspect < 900 && math.abs(y - shown.y[j]) < 300) return true;
                for (int j = 0; j < shown.gradeCount; ++j)
                    if (math.abs(x - shown.gradeX[j]) * aspect < 1450 && math.abs(y - shown.gradeY[j]) < 280) return true;
                return false;
            }
            for (int i = 0; i < count && shown.gradeCount < capacity; ++i)
            {
                var c = plan.Courses[i].m_Curve;
                var p = camera.WorldToViewportPoint(MathUtils.Position(c, .5f) + new float3(0, 1, 0));
                if (p.z <= 0 || p.x < 0 || p.y < 0 || p.x > 1 || p.y > 1) continue;
                int x = (int)math.round(10000 * p.x), y = (int)math.round(10000 * (1 - p.y));
                if (Overlap(x, y))
                {
                    y -= 340;
                    if (Overlap(x, y)) continue;
                }
                int k = shown.gradeCount++;
                int source = plan.RunCuts?.Source(i) ?? i;
                int last = plan.RunCuts?.LastSource(i) ?? source;
                float before = OriginalGrade(run, source, last);
                float after = SectionGrade(c, run.Reverse[source]);
                changed |= shown.gradeX[k] != x || shown.gradeY[k] != y ||
                    shown.before[k] != before || shown.after[k] != after;
                shown.gradeX[k] = x;
                shown.gradeY[k] = y;
                shown.before[k] = before;
                shown.after[k] = after;
            }
            return changed || previous != shown.gradeCount;
        }

        private static float OriginalGrade(RoadRun run, int first, int last)
        {
            if (first == last) return SectionGrade(run.Sections[first].Axis, run.Reverse[first]);
            // Compare the full run that a single proposed section replaces.
            float distance = 0;
            for (int i = first; i <= last; ++i) distance += MathUtils.Length(run.Sections[i].Axis.xz);
            return 100f * (run.Axis(last).d.y - run.Axis(first).a.y) / math.max(.001f, distance);
        }

        internal static float SectionGrade(Bezier4x3 c, bool reverse) =>
            (reverse ? -100f : 100f) * (c.d.y - c.a.y) / math.max(.001f, MathUtils.Length(c.xz));
        private int handleCount;
        private Grip over;
        private Handle dragging;
        private float2 previousStroke;
        private float3 pressedAt;
        private bool travelled;
        private Vector3? pressEvent, releaseEvent;
        private InputAction modifiedClick;
        private Vector3? modifiedEvent;
        private bool cornerEvent, controlEvent, altPress, shiftedPress, controlPress;
        private Vector3 pressScreen, cursorScreen;
        private bool pressed, released, doublePressEvent, doublePressed;
        private HighwayPick hoverMove;
        internal bool Dragging => dragging.Kind != Grip.None || drawGrip >= 0 || nodePress != null;
        private bool OverMap => (m_ToolRaycastSystem.raycastFlags &
            (RaycastFlags.DebugDisable | RaycastFlags.UIDisable | RaycastFlags.ToolDisable)) == 0;
        private static float3 At(LanePose p) => new float3((float)p.X, (float)p.Z + .45f, -(float)p.Y);

        // Unity can process the press, pointer movement and release in one
        // frame. The normal tool update would then see only the last point.
        // Capture both positions on the game's own Apply action. All tool
        // and network work still happens on the tool update.
        private void RecordPointer(Game.Input.ProxyAction action, InputActionPhase phase)
        {
            if (phase == InputActionPhase.Started)
            {
                var at = Game.Input.InputManager.instance.mousePosition;
                // Both clicks may land in one input update on a slow frame.
                doublePressEvent = Drawing && pressEvent.HasValue && releaseEvent.HasValue &&
                    Vector3.Distance(pressEvent.Value, at) < 10;
                pressEvent = at;
                releaseEvent = null;
            }
            else if (phase == InputActionPhase.Canceled)
                releaseEvent = Game.Input.InputManager.instance.mousePosition;
        }

        private bool ControlDown => m_HasFocus && ShortcutModifiers.Current.Control;

        // The game's Apply binding may exclude modified clicks. Capture
        // Shift, Alt and Ctrl at button-down, including taps between two simulation frames.
        // Merge this with Apply, then use the usual focus and map hit tests.
        private void CreateModifiedClick()
        {
            // PassThrough keeps an independent press on a second pointer
            // even if another mouse button is held down.
            modifiedClick = new InputAction("NoodleSelectNode", InputActionType.PassThrough, "<Mouse>/leftButton");
            modifiedClick.performed += context =>
            {
                var keys = Keyboard.current;
                if ((!Drawing && Design.Mode != WorkMode.Move) || Editing || keys == null) return;
                if (!context.ReadValueAsButton())
                {
                    if (nodePress != null || modifiedEvent.HasValue || drawGrip >= 0)
                        releaseEvent = Game.Input.InputManager.instance.mousePosition;
                    return;
                }
                if (Drawing && !keys.shiftKey.isPressed) return;
                bool ctrl = ControlDown;
                if (!(keys.shiftKey.isPressed || keys.altKey.isPressed || ctrl)) return;
                cornerEvent = keys.altKey.isPressed;
                controlEvent = ctrl && !keys.shiftKey.isPressed;
                modifiedEvent = Game.Input.InputManager.instance.mousePosition;
            };
        }

        private void SamplePointer()
        {
            var now = Game.Input.InputManager.instance.mousePosition;
            pressed = applyAction.WasPressedThisFrame() || pressEvent.HasValue || modifiedEvent.HasValue;
            altPress = modifiedEvent.HasValue ? cornerEvent : Keyboard.current?.altKey.isPressed == true;
            shiftedPress = !altPress && (modifiedEvent.HasValue ? !controlEvent : Keyboard.current?.shiftKey.isPressed == true);
            controlPress = Design.Mode == WorkMode.Move && !altPress && !shiftedPress && (modifiedEvent.HasValue ? controlEvent : ControlDown);
            released = applyAction.WasReleasedThisFrame() || releaseEvent.HasValue || !applyAction.IsPressed();
            pressScreen = modifiedEvent ?? pressEvent ?? now;
            modifiedEvent = null;
            cursorScreen = releaseEvent ?? now;
            doublePressed = doublePressEvent;
            doublePressEvent = false;
            pressEvent = releaseEvent = null;
        }

        // Project at the height of the handle, including elevated roads.
        private bool CursorAt(Vector3 screen, float3 anchor, out float3 point)
        {
            point = default;
            if (!cameras.TryGetViewer(out var viewer)) return false;
            var ray = viewer.camera.ScreenPointToRay(screen);
            float3 v = ray.direction;
            if (math.abs(v.y) < .0001f) return false;
            float t = (anchor.y - ray.origin.y) / v.y;
            point = (float3)ray.origin + t * v;
            return t > 0 && math.all(math.isfinite(point));
        }

        private void CollectHandles()
        {
            handleCount = 0;
            centrelineAngle = 0;
            if (!cameras.TryGetViewer(out var viewer)) return;
            // Project with the tool's active viewer. It need not be
            // available later when the UI system publishes the positions.
            var camera = viewer.camera;
            float3 eye = camera.transform.position;
            void Add(Grip kind, float3 p, float2 axis = default, double value = 0, double copyWidth = 0, float3 guide = default)
            {
                handles[handleCount++] = new Handle { Kind = kind, Point = p, Viewport = camera.WorldToViewportPoint(p), Direction = axis, Value = value,
                    CopyWidth = copyWidth, Guide = guide, Size = math.clamp(math.distance(eye, p) * .016f, 2.8f, 24) };
            }
            float Clearance(float3 p) => math.max(12, math.distance(eye, p) * .045f);
            // Offset only the clickable markers. Dragging still starts at
            // the original station, including when the flat length is zero.
            void SpaceLastPair(float3 forward)
            {
                ref var a = ref handles[handleCount - 2].Viewport;
                ref var b = ref handles[handleCount - 1].Viewport;
                var size = new float2(camera.pixelWidth, camera.pixelHeight);
                float2 delta = new float2(b.x - a.x, b.y - a.y) * size;
                float spacing = math.max(30, size.y * .035f);
                if (math.lengthsq(delta) >= spacing * spacing) return;
                var axis = delta;
                if (math.lengthsq(axis) < .01f)
                {
                    var origin = handles[handleCount - 2].Point;
                    var screen = camera.WorldToScreenPoint(origin + forward) - camera.WorldToScreenPoint(origin);
                    axis = new float2(screen.x, screen.y);
                }
                var offset = (math.normalizesafe(axis, new float2(1, 0)) * spacing - delta) / (2 * size);
                a.x -= offset.x;
                a.y -= offset.y;
                b.x += offset.x;
                b.y += offset.y;
            }
            void Orient(float3 start, float3 end, float2 heading, bool reverse = false)
            {
                // Every glyph is drawn for a road pointing right. Project
                // the common axis once, with screen Y increasing down in CSS.
                var axis = end - start;
                if (math.lengthsq(axis.xz) < .0001f) axis = new float3(heading.x, 0, heading.y);
                var screen = camera.WorldToScreenPoint(start + axis) - camera.WorldToScreenPoint(start);
                if (reverse) screen = -screen;
                centrelineAngle = math.round(math.degrees(math.atan2(-screen.y, screen.x)) * 10) * .1f;
            }
            void Align(float3 start, float3 end, float2 heading, float2 pivot, float3 centre, float width, int side)
            {
                Orient(start, end, heading);
                var right = MathUtils.Right(heading);
                float clear = math.max(width * .5f + 6, Clearance(centre));
                var shift = centre + new float3(right.x, 0, right.y) * (clear * side);
                Add(Grip.Across, shift, right, Design.Across, guide: centre);
                var marker = end + new float3(heading.x, 0, heading.y) * Clearance(end);
                // Freeze the actual radius, including any sideways shift.
                Add(Grip.Rotate, marker, marker.xz - pivot, Design.Bearing, guide: end);
            }
            var path = DisplayPath;
            if (Replacing != Repick.None)
            {
                if (Design.Active && Anchor != null)
                    Add(ReplacingStart ? Grip.B : Grip.A, Anchor.Position + new float3(0, .45f, 0));
                else if (!Design.Active && Session.B != null)
                    Add(ReplacingStart ? Grip.B : Grip.A, At(ReplacingStart ? Session.B.Pose(Session.LaneB) : Session.A.Pose(Session.LaneA)));
                return;
            }
            if (Design.Active)
            {
                if (Design.Pick == null) return;
                if (Design.Mode == WorkMode.Move)
                {
                    if (!Design.Adjusting) Add(Grip.Move, Design.Placed ? Design.Target : Design.Pick.Position);
                    return;
                }
                if (Design.FollowRamp)
                {
                    var lift = new float3(0, .45f, 0);
                    Add(Grip.A, Design.Pick.Position + lift);
                    if (Design.EndPick != null) Add(Grip.B, Design.EndPick.Position + lift);
                }
                if (Design.EditingRun)
                {
                    var lift = new float3(0, .45f, 0);
                    Add(Grip.A, path == null ? Design.Pick.Position + lift : At(path.At(0)));
                    if (Design.EndPick != null) Add(Grip.B, path == null ? Design.EndPick.Position + lift : At(path.At(path.Length)));
                }
                if (Design.Mode == WorkMode.Slope)
                {
                    var slope = Design.Slope;
                    if (slope?.Shape == SlopeShape.Crest && Design.Chain != null)
                    {
                        float3 Station(double at)
                        {
                            if (path != null) return At(path.At(at));
                            // A failed fit still has a survey. Keep both
                            // grips usable so the player can adjust it.
                            var p = StationCurve.Position(Design.Chain, Design.Stations, at);
                            p.y = (float)slope.Height(at) + .45f;
                            return p;
                        }
                        var peak = Station(slope.LevelStart);
                        var deck = Station(slope.LevelEnd);
                        Add(Grip.Peak, peak, value: slope.LevelStart);
                        Add(Grip.Deck, deck, value: slope.LevelEnd - slope.LevelStart);
                        SpaceLastPair(slope.LevelStart == slope.LevelEnd
                            ? Station(Math.Min(slope.Length, slope.LevelEnd + 1)) - peak : deck - peak);
                    }
                    return;
                }
                if (path == null) return;
                if (Design.Mode == WorkMode.Smooth || Design.CopyBeside)
                {
                    var middle = path.At(path.Length * .5);
                    var normal = new float2(-(float)middle.Ty, -(float)middle.Tx);
                    if (Design.CopyBeside)
                    {
                        var tangent = new float2((float)middle.Tx, -(float)middle.Ty);
                        Orient(At(path.At(Math.Max(0, path.Length * .5 - 1))),
                            At(path.At(Math.Min(path.Length, path.Length * .5 + 1))), tangent);
                        // Freeze the orientation and offset at mouse-down. Rebuilding the
                        // preview on the other side must not reverse the drag axis.
                        double width = -Design.GapFloor;
                        Add(Grip.Gap, At(middle), normal, (Design.Right ? 1 : -1) * (width + Design.Gap), width);
                    }
                    else Add(Grip.Bend, At(middle), normal, Design.Bend);
                    return;
                }
                if (Design.Mode == WorkMode.Merge)
                {
                    if (Design.Stem == null) return;
                    var junction = Design.Stem.At(0);
                    float2 heading = new float2((float)junction.Tx, -(float)junction.Ty);
                    Add(Grip.Taper, At(junction), heading, Design.Taper);
                    var finish = At(Design.Stem.At(Design.Stem.Length));
                    Add(Grip.Run, finish, heading, Design.Run);
                    SpaceLastPair(new float3(heading.x, 0, heading.y));
                    Align(At(junction), finish, heading, (Design.Inlet.Position.xz + Design.Outlet.Position.xz) * .5f,
                        At(Design.Stem.At(Design.Stem.Length * .5)), Design.First.Width, 1);
                    return;
                }
                float2 forward = Design.Pick.Direction;
                bool divide = Design.Mode == WorkMode.Divide;
                int sign = (divide ? Design.Pick.Right : Design.Right != Design.Entry) ? 1 : -1;
                float2 side = MathUtils.Right(forward) * sign;
                var taper = At(path.At(Design.Mark));
                var tip = path.At(path.Length);
                var end = At(tip);
                var direction = new float2((float)tip.Tx, -(float)tip.Ty);
                var branchNormal = MathUtils.Right(direction) * sign;
                var outward = new float3(branchNormal.x, 0, branchNormal.y);
                // The inner pavement edges straddle the gap equally even
                // when the two carriageways have different widths.
                var inset = divide ? outward * (.5f * (Design.First.Width + (float)Design.Gap)) : default;
                if (!Design.FollowRamp) Add(Grip.Run, end - inset, direction, Design.Run);
                // Changing the taper moves its end along both headings.
                var atMark = path.At(Design.Mark);
                var step = Design.FollowRamp ? new float2((float)atMark.Tx, -(float)atMark.Ty) :
                    math.lerp(forward, direction, (float)ParallelFork.TurnFraction);
                Add(Grip.Taper, taper - inset, step / math.lengthsq(step), Design.Taper);
                if (divide) SpaceLastPair(new float3(-direction.x, 0, -direction.y));
                float clear = (divide ? Design.First : Design.Second).Width * .5f + 6;
                if (divide) clear = math.max(clear, Clearance(taper));
                var gap = math.lerp(taper, end, .5f) + outward * clear;
                if (Design.FollowRamp)
                {
                    Orient(end, end, direction, Design.Entry);
                    Add(Grip.Gap, end + outward * clear, branchNormal, Design.Gap);
                    return;
                }
                Add(Grip.Gap, gap, divide ? branchNormal * 2 : side, Design.Gap);
                if (divide)
                {
                    var pivot = Design.Pick.Position.xz + forward * (float)(Design.Taper * (1 - ParallelFork.TurnFraction));
                    var opposite = At(Design.Other.At(Design.Other.Length - Design.Run * .5));
                    Align(taper - inset, end - inset, direction, pivot, opposite, Design.Second.Width, -sign);
                }
                else
                {
                    Orient(taper, end, direction, Design.Entry);
                    float beyond = Clearance(end);
                    var marker = end + new float3(direction.x, 0, direction.y) * beyond;
                    // Keep the radius from the original pivot for the entire drag.
                    float radius = beyond + (float)(Design.Run + Design.Taper * ParallelFork.TurnFraction);
                    Add(Grip.Rotate, marker, direction * radius, Design.RampAngle, guide: end);
                }
                return;
            }
            if (Session.A == null) return;
            // The previous preview can survive until the tool update after
            // a reset, lane change or fresh click. Never drag its old contact.
            var current = revision == Session.Revision ? plan : null;
            Add(Session.PickingSource ? Grip.B : Grip.A, current?.Start?.Contact + new float3(0, .45f, 0) ?? At(Session.A.Pose(Session.LaneA)));
            if (Session.B == null) return;
            Add(Grip.B, current?.End?.Contact + new float3(0, .45f, 0) ?? At(Session.B.Pose(Session.LaneB)));
            if (path == null || Session.Straight) return;
            var pose = path.BendPoint;
            if (!Session.Loop)
            {
                Add(Grip.Bend, At(pose), new float2(-(float)pose.Ty, -(float)pose.Tx), Session.Bend);
                return;
            }

            if (path.Crossing == null) return;
            pose = path.At((path.Crossing.First + path.Crossing.Second) * .5);
            var centre = LoopSolver.ArcCentre(path);
            Add(Grip.Centre, At(centre));
            // Resizing dilates the turn about the crossing. Project the
            // pointer distance back into metres of radius.
            var offset = At(pose).xz - At(path.At(path.Crossing.First)).xz;
            var radial = offset * (float)(Session.Radius / math.max(.0001f, math.lengthsq(offset)));
            Add(Grip.Radius, At(pose), radial, Session.Radius, guide: At(centre));
            void BendHandle(bool first)
            {
                if (!LoopSolver.TryBendCentre(path, first, out var c, out _)) return;
                var p = At(c);
                var uv = camera.WorldToViewportPoint(p);
                // Preserve access to the end pins and the main circle at
                // low zoom. The numeric controls are always available.
                float aspect = camera.aspect;
                for (int i = 0; i < handleCount; ++i)
                {
                    var delta = handles[i].Viewport - uv;
                    if (handles[i].Viewport.z > 0 && math.lengthsq(new float2(delta.x * aspect, delta.y)) < .032f * .032f)
                        return;
                }
                Add(first ? Grip.CentreA : Grip.CentreB, p);
            }
            BendHandle(true);
            BendHandle(false);
        }

        private void BeginMove()
        {
            CollectHandles();
            if (handleCount > 0 && CursorAt(pressScreen, handles[0].Point, out pressedAt))
            {
                dragging = handles[0];
                travelled = false;
                UpdateDrag();
            }
        }

        private string GripHint(Grip kind)
        {
            switch (kind)
            {
                case Grip.A: return Session.A?.Path == true ? "Drag A along the path to move the start." :
                    Session.A?.Rail == true ? "Drag A along the track to move the start." :
                    "Drag A along the road to move the start, or across it to change lanes.";
                case Grip.B: return Session.B?.Path == true ? "Drag B along the path to move the end." :
                    Session.B?.Rail == true ? "Drag B along the track to move the end." :
                    "Drag B along the road to move the end, or across it to change lanes.";
                case Grip.Taper: return "Drag away from the junction for a gentler split or merge.";
                case Grip.Run: return "Drag to make the straight section longer or shorter.";
                case Grip.Rotate: return Design.Mode == WorkMode.Merge ? "Drag to turn the merged section." :
                    Design.Mode == WorkMode.Divide ? "Drag to turn both arms together without changing their gap." :
                    "Drag to turn the ramp outwards. At 0° it runs parallel to the main road.";
                case Grip.Across: return Design.Mode == WorkMode.Merge ? "Drag sideways to shift the junction and the merged section." :
                    "Drag sideways to shift both arms without changing their gap.";
                case Grip.Gap: return Design.CopyBeside ? "Drag across the original to switch sides." :
                    Design.Pick?.First.Path == true ? "Drag sideways to set the gap between path edges." :
                    Design.Pick?.First.Rail == true ? "Drag sideways to move the tracks closer together or farther apart." :
                    Design.Mode == WorkMode.Split ? "Drag sideways to set the gap. With Snap on, the ramp can follow the outside lane straight ahead." : "Drag sideways to set the gap between road edges.";
                case Grip.Bend: return Design.Active ? "Drag sideways to reshape the bend." :
                    "Drag the bend in any direction. Both ends stay fixed.";
                case Grip.Centre: return "Drag to move the loop. Its size and both ends stay fixed.";
                case Grip.CentreA: return "Drag along the approach at A to slide the bend or sideways to change its radius.";
                case Grip.CentreB: return "Drag along the approach at B to slide the bend or sideways to change its radius.";
                case Grip.Radius: return "Drag outwards for a wider loop or inwards for a tighter one.";
                case Grip.Move: return Design.Placing && !Design.Pick.Interior ?
                    "Drag the selection. Shift-click to remove this node." : "Drag this point to reshape the curve.";
                case Grip.Peak: return Design.LimitActive ? "Drag to set the position manually, keeping the current height." :
                    "Drag along the route to place the crest or dip.";
                case Grip.Deck: return "Drag to make the level run longer or shorter.";
                default: return "";
            }
        }

        private bool UpdateHandles()
        {
            CollectHandles();
            over = Grip.None;
            if (Replacing != Repick.None) return false;
            if (!Dragging && OverMap && cameras.TryGetViewer(out var viewer))
            {
                // Match the circular screen-space icons even at a shallow
                // camera angle, where a world-space circle looks very thin.
                var screen = pressed ? pressScreen : cursorScreen;
                var rect = viewer.camera.pixelRect;
                float radius = math.max(14, .017f * rect.height);
                Handle hit = default;
                float best = float.MaxValue;
                for (int i = 0; i < handleCount; ++i)
                {
                    var grip = handles[i];
                    var uv = grip.Viewport;
                    if (uv.z <= 0 || (Design.EditingRun || Design.FollowRamp) && (grip.Kind == Grip.A || grip.Kind == Grip.B)) continue;
                    float distance = math.length(new float2(rect.x + uv.x * rect.width - screen.x,
                        rect.y + uv.y * rect.height - screen.y));
                    if (distance > radius || distance >= best || !CursorAt(screen, grip.Point, out var cursor)) continue;
                    hit = grip;
                    pressedAt = cursor;
                    best = distance;
                }
                over = hit.Kind;
#if NOODLE_SMOKE
                if (pressed && handleCount != 0)
                    Mod.Log.Info($"Handle press {over}, {handleCount} visible, pointer travel {Vector3.Distance(pressScreen, cursorScreen):F1} px");
#endif
                if (over == Grip.None) return false;
                Hint = GripHint(over);
                if (!pressed) return true;
                if (hit.Kind == Grip.Move && (shiftedPress || altPress))
                {
                    PressNetwork(Design.Pick);
                    return true;
                }
                dragging = hit;
                previousStroke = default;
                travelled = false;
            }
            if (!Dragging) return false;
            UpdateDrag();
            return true;
        }

        private void UpdateDrag()
        {
            var drag = dragging;
            bool validCursor = false;
            if (OverMap && CursorAt(cursorScreen, drag.Point, out var at))
            {
                validCursor = true;
                var delta = at.xz - pressedAt.xz;
                travelled |= math.lengthsq(delta) > .25f;
                if (travelled && drag.Kind == Grip.Move && Design.Pick != null)
                {
                    var target = Design.Snap(drag.Point + new float3(delta.x, 0, delta.y));
                    if (!Design.Placed || math.distancesq(target, Design.Target) > .001f) PlaceNetwork(target);
                }
                else if (travelled && (drag.Kind == Grip.Peak || drag.Kind == Grip.Deck))
                {
                    if (Design.Chain != null && Design.Slope?.Shape == SlopeShape.Crest)
                    {
                        bool peak = drag.Kind == Grip.Peak;
                        double station = Design.ProjectStation(drag.Point.xz + delta);
                        double length = Math.Round(peak ? station : Math.Max(0, station - Design.Slope.LevelStart), 2);
                        // While snapped, the pointer and the displayed handle can differ.
                        // Only submit a new request when the pointer actually moved.
                        if (Math.Abs(length - drag.Value) > .005)
                        {
                            dragging.Value = length;
                            Command((peak ? "set-peak:" : "set-deck:") + length.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }
                else if (travelled && !Design.Active && (drag.Kind == Grip.Bend || drag.Kind == Grip.Radius ||
                    drag.Kind == Grip.Centre || drag.Kind == Grip.CentreA || drag.Kind == Grip.CentreB))
                    DragCurve(drag, delta);
                else if (travelled && (drag.Kind == Grip.A || drag.Kind == Grip.B))
                    DragContact(drag, delta);
                else if (travelled && drag.Kind == Grip.Gap && Design.CopyBeside)
                {
                    DragParallel(drag, delta);
                }
                else if (travelled && (drag.Kind == Grip.Rotate || drag.Kind == Grip.Across))
                    DragAlignment(drag, delta);
                else if (travelled)
                {
                    double raw = drag.Value + math.dot(delta, drag.Direction);
                    double value = Snap ? Math.Round(raw * 2) * .5 : Math.Round(raw, 2);
                    if (drag.Kind == Grip.Gap)
                    {
                        value = Math.Max(Design.GapFloor, value);
                        if (Snap && Design.Mode == WorkMode.Split && !Design.FollowRamp && !Design.Pick.First.Rail && !Design.Pick.First.Path &&
                            Math.Abs(value - Design.TangentGap) <= .25)
                            value = Design.TangentGap;
                    }
                    if (drag.Kind == Grip.Run) value = Math.Max(0, value);
                    if (drag.Kind == Grip.Taper) value = Math.Max(.5, value);
                    double current = drag.Kind == Grip.Gap ? Design.Gap : drag.Kind == Grip.Taper ? Design.Taper :
                        drag.Kind == Grip.Run ? Design.Run : Design.Bend;
                    if (Math.Abs(current - value) > .001)
                        Command("set-" + drag.Kind.ToString().ToLowerInvariant() + ":" + value.ToString(CultureInfo.InvariantCulture));
                }
            }
            Hint = GripHint(drag.Kind);
            if (released)
            {
#if NOODLE_SMOKE
                Mod.Log.Info($"Handle released {drag.Kind}, moved {travelled}, placed {Design.Placed}");
#endif
                dragging = default;
                if (drag.Kind == Grip.Move)
                {
                    if (travelled && (!validCursor || math.distancesq(Design.Target, Design.Pick.Position) < .0001f))
                    {
                        DiscardMove();
                    }
                    else ReleaseMove(travelled, validCursor);
                }
            }
        }

        private void DragCurve(Handle drag, float2 delta)
        {
            // Consume the whole cursor stroke even when the geometry
            // can take only part of it. The next stroke starts at the
            // actual handle, with no overshoot to drag back through.
            float2 stroke = drag.Kind == Grip.Radius ? new float2(math.dot(delta, drag.Direction), 0) :
                drag.Kind == Grip.Bend ? new float2(math.dot(delta, drag.Direction),
                    math.dot(delta, new float2(-drag.Direction.y, drag.Direction.x))) : delta;
            float grid = Snap ? 2 : 100;
            stroke = math.round(stroke * grid) / grid;
            var step = stroke - previousStroke;
            previousStroke = stroke;
            if (math.lengthsq(step) > .000001f)
            {
                if (drag.Kind == Grip.Bend) Session.MoveBend(DisplayPath, step.x, step.y);
                else if (drag.Kind == Grip.Radius) Session.DragRadius(Session.Radius + step.x);
                else if (Session.Path?.Crossing != null)
                {
                    bool? first = drag.Kind == Grip.Centre ? (bool?)null : drag.Kind == Grip.CentreA;
                    if (!first.HasValue)
                    {
                        var centre = LoopSolver.ArcCentre(Session.Path);
                        Session.MoveCentre(centre.X + step.x, centre.Y - step.y);
                    }
                    else if (LoopSolver.TryBendCentre(Session.Path, first.Value, out var bend, out _))
                        Session.MoveCentre(bend.X + step.x, bend.Y - step.y, first);
                }
            }
        }

        private void DragAlignment(Handle drag, float2 delta)
        {
            double Step(double n) => Snap ? Math.Round(n * 2) * .5 : Math.Round(n, 2);
            if (drag.Kind == Grip.Across)
            {
                double shift = Step(drag.Value + math.dot(delta, drag.Direction));
                if (Math.Abs(Design.Across - shift) > .001)
                    Command("set-across:" + shift.ToString(CultureInfo.InvariantCulture));
                return;
            }
            var radial = drag.Direction + delta;
            if (math.lengthsq(radial) <= 1) return;
            var heading = math.normalize(drag.Direction);
            double change = math.degrees(math.atan2(math.dot(MathUtils.Right(heading), radial), math.dot(heading, radial)));
            bool ramp = Design.Mode == WorkMode.Split;
            double degrees = Step(drag.Value + (ramp && Design.Right == Design.Entry ? -change : change));
            if (ramp) degrees = math.clamp(degrees, 0, 90);
            else if (Design.Mode == WorkMode.Divide) degrees = math.clamp(degrees, -90, 90);
            double current = ramp ? Design.RampAngle : Design.Bearing;
            if (Math.Abs(current - degrees) > .001)
                Command((ramp ? "set-rampAngle:" : "set-bearing:") + degrees.ToString(CultureInfo.InvariantCulture));
        }

        private void DragContact(Handle drag, float2 delta)
        {
            bool first = drag.Kind == Grip.A || Session.PickingSource;
            var road = first ? Session.A : Session.B;
            var target = drag.Point + new float3(delta.x, 0, delta.y);
            if (road != null && road.TrySlide(EntityManager, target, drag.Kind == Grip.A, config.leftHandTraffic, Snap, out var moved))
                Session.Reposition(moved, first);
        }

        private void DragParallel(Handle drag, float2 delta)
        {
            double offset = drag.Value + math.dot(delta, drag.Direction);
            var next = DesignValue.ParallelGap(offset, drag.CopyWidth, Design.Right, Snap);
            if (Design.Right == next.right && Math.Abs(Design.Gap - next.gap) < .001) return;
            Design.Right = next.right;
            Design.Gap = next.gap;
            RefreshDesign();
        }

        private void DrawWarnings(Buffer buffer)
        {
            if (plan == null) return;
            if (NeedsReview) impact.Highlight(EntityManager, buffer);
            var lift = new float3(0, .8f, 0);
            if (!CanBuild && BuildStatus == geometry.Problem && geometry.Requested.HasValue && geometry.Actual.HasValue)
            {
                buffer.DrawCircle(new Color(1f, .2f, .18f), geometry.Actual.Value + lift, 9);
                buffer.DrawCircle(new Color(.1f, .66f, 1), geometry.Requested.Value + lift, 5);
            }
            if (CanBuild && links.NeedsUnsafe && EntityManager.HasComponent<Game.Net.Node>(links.FlaggedJunction))
            {
                var node = EntityManager.GetComponentData<Game.Net.Node>(links.FlaggedJunction);
                buffer.DrawCircle(new Color(1, .74f, .2f, .8f), node.m_Position + lift, 7);
            }
        }

        private void DrawHandles(Buffer buffer)
        {
            DrawWarnings(buffer);
            CollectHandles();
            for (int i = 0; i < handleCount; ++i)
            {
                var grip = handles[i];
                if (grip.Kind == Grip.Rotate || grip.Kind == Grip.Across ||
                    grip.Kind == Grip.Radius && (dragging.Kind == Grip.Radius || over == Grip.Radius))
                {
                    buffer.DrawDashedLine(new Color(.22f, .82f, 1),
                        new Line3.Segment(grip.Guide, grip.Point),
                        grip.Size * .09f, grip.Size * .4f, grip.Size * .2f);
                    continue;
                }
                if (grip.Kind == Grip.CentreA || grip.Kind == Grip.CentreB)
                {
                    bool first = grip.Kind == Grip.CentreA;
                    if ((dragging.Kind == grip.Kind || over == grip.Kind) &&
                        LoopSolver.TryBendCentre(DisplayPath, first, out _, out var rim))
                        buffer.DrawDashedLine(first ? new Color(.22f, .82f, 1) : new Color(1, .64f, .2f),
                            new Line3.Segment(At(rim), grip.Point), grip.Size * .09f, grip.Size * .4f, grip.Size * .2f);
                    continue;
                }
                if (grip.Kind != Grip.Gap || DisplayPath == null) continue;
                // The clickable icon is drawn once, in screen space. Only
                // the distance guide follows the perspective of the road.
                var mid = At(DisplayPath.At(Design.FollowRamp ? DisplayPath.Length : (Design.Mark + DisplayPath.Length) * .5));
                if (Design.CopyBeside)
                    mid = grip.Point - new float3(grip.Direction.x, 0, grip.Direction.y) * (float)grip.Value;
                float size = grip.Size;
                buffer.DrawDashedLine(new Color(1, .45f, .12f), new Line3.Segment(mid, grip.Point),
                    size * .09f, size * .4f, size * .2f);
            }
        }
    }
}
