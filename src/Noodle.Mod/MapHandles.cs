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
        private enum Grip { None, A, B, Bend, Radius, Centre, Gap, Taper, Run, Move, Peak, Deck, CentreA, CentreB }
        private struct Handle
        {
            internal Grip Kind;
            internal float3 Point;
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
        }
        private readonly MarkerSet shown = new MarkerSet();
        private static readonly string[] Symbols = { "", "a", "b", "bend", "radius", "center", "gap", "taper", "run", "move", "slope", "run", "center-a", "center-b" };

        internal string ChangedMarkers()
        {
            int count = 0;
            bool changed = false;
            if (Active && !Drawing && (Design.Active ? Design.Pick != null : Session.A != null))
            {
                for (int i = 0; i < handleCount; ++i)
                {
                    var grip = handles[i];
                    var p = grip.Viewport;
                    if (p.z <= 0 || p.x < 0 || p.y < 0 || p.x > 1 || p.y > 1) continue;
                    int x = (int)math.round(10000 * p.x);
                    int y = (int)math.round(10000 * (1 - p.y));
                    string icon = grip.Kind == Grip.Move && Design.Sharp ? "corner" : Symbols[(int)grip.Kind];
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
            if (!changed && count == shown.count) return null;
            shown.count = count;
            return JsonUtility.ToJson(shown);
        }
        private int handleCount;
        private Grip over;
        private Handle dragging;
        private float3 pressedAt;
        private bool travelled;
        private Vector3? pressEvent, releaseEvent;
        private InputAction modifiedClick;
        private Vector3? modifiedEvent;
        private bool cornerEvent, altPress, shiftedPress;
        private Vector3 pressScreen, cursorScreen;
        private bool pressed, released, doublePressEvent, doublePressed;
        private HighwayPick hoverMove;
        internal bool Dragging => dragging.Kind != Grip.None || drawGrip >= 0;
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

        // The game's Apply binding may exclude modified clicks. Capture
        // Shift and Alt at button-down, including taps between two simulation frames.
        // Merge this with Apply, then use the usual focus and map hit tests.
        private void CreateModifiedClick()
        {
            // PassThrough keeps an independent press on a second pointer
            // even if another mouse button is held down.
            modifiedClick = new InputAction("NoodleSelectNode", InputActionType.PassThrough, "<Mouse>/leftButton");
            modifiedClick.performed += context =>
            {
                var keys = Keyboard.current;
                if (!context.ReadValueAsButton() || Design.Mode != WorkMode.Move || Editing ||
                    keys == null || !(keys.shiftKey.isPressed || keys.altKey.isPressed)) return;
                cornerEvent = keys.altKey.isPressed;
                modifiedEvent = Game.Input.InputManager.instance.mousePosition;
            };
        }

        private void SamplePointer()
        {
            var now = Game.Input.InputManager.instance.mousePosition;
            pressed = applyAction.WasPressedThisFrame() || pressEvent.HasValue || modifiedEvent.HasValue;
            altPress = modifiedEvent.HasValue ? cornerEvent : Keyboard.current?.altKey.isPressed == true;
            shiftedPress = !altPress && (modifiedEvent.HasValue || Keyboard.current?.shiftKey.isPressed == true);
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
            if (!cameras.TryGetViewer(out var viewer)) return;
            // Project with the tool's active viewer. It need not be
            // available later when the UI system publishes the positions.
            var camera = viewer.camera;
            float3 eye = camera.transform.position;
            void Add(Grip kind, float3 p, float2 axis = default, double value = 0, double copyWidth = 0)
            {
                handles[handleCount++] = new Handle { Kind = kind, Point = p, Viewport = camera.WorldToViewportPoint(p), Direction = axis, Value = value,
                    CopyWidth = copyWidth, Size = math.clamp(math.distance(eye, p) * .016f, 2.8f, 24) };
            }
            var path = DisplayPath;
            if (Design.Active)
            {
                if (Design.Pick == null) return;
                if (Design.Mode == WorkMode.Move)
                {
                    if (!Design.Adjusting) Add(Grip.Move, Design.Placed ? Design.Target : Design.Pick.Position);
                    return;
                }
                if (Design.EditingRun)
                {
                    var lift = new float3(0, .45f, 0);
                    Add(Grip.A, path == null ? Design.Pick.Position + lift : At(path.At(0)));
                    if (Design.EndPick != null) Add(Grip.B, path == null ? Design.EndPick.Position + lift : At(path.At(path.Length)));
                }
                if (path == null) return;
                if (Design.Mode == WorkMode.Slope)
                {
                    var slope = Design.Slope;
                    if (slope?.Shape == SlopeShape.Crest && Design.Chain?.Count > 1)
                    {
                        if (!Design.LimitActive && (Design.SlideNodes || Design.Chain.Count > 2))
                            Add(Grip.Peak, At(path.At(slope.LevelStart)));
                        if (slope.LevelEnd > slope.LevelStart)
                            Add(Grip.Deck, At(path.At(slope.LevelEnd)));
                    }
                    return;
                }
                if (Design.Mode == WorkMode.Smooth || Design.CopyBeside)
                {
                    var middle = path.At(path.Length * .5);
                    var normal = new float2(-(float)middle.Ty, -(float)middle.Tx);
                    if (Design.CopyBeside)
                    {
                        // Freeze the orientation and offset at mouse-down. Rebuilding the
                        // preview on the other side must not reverse the drag axis.
                        double width = Design.Chain.Sections[0].Width;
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
                    Add(Grip.Run, At(Design.Stem.At(Design.Stem.Length)), heading, Design.Run);
                    return;
                }
                float2 forward = Design.Pick.Direction;
                bool divide = Design.Mode == WorkMode.Divide;
                float2 side = MathUtils.Right(forward) * (Design.Right != Design.Entry ? 1 : -1);
                var taper = At(path.At(Design.Mark));
                var end = At(path.At(path.Length));
                Add(Grip.Run, end, forward, Design.Run);
                Add(Grip.Taper, taper, forward, Design.Taper);
                float clear = (divide ? Design.First : Design.Second).Width * .5f + 6;
                var gap = math.lerp(taper, end, .5f) + new float3(side.x, 0, side.y) * clear;
                Add(Grip.Gap, gap, side * (divide ? 2 : 1), Design.Gap);
                return;
            }
            if (Session.A == null) return;
            // The previous preview can survive until the tool update after
            // a reset, lane change or fresh click. Never drag its old contact.
            var current = revision == Session.Revision ? plan : null;
            Add(Grip.A, current?.Start?.Contact + new float3(0, .45f, 0) ?? At(Session.A.Pose(Session.LaneA)));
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
            Add(Grip.Radius, At(pose), radial, Session.Radius);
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
                case Grip.A: return Session.A?.Rail == true ? "The connection starts at this open track end." :
                    "Drag A along the road to move the start, or across it to change lanes.";
                case Grip.B: return Session.B?.Rail == true ? "The connection ends here. Go back to pick a different track." :
                    "Drag B along the road to move the end, or across it to change lanes.";
                case Grip.Taper: return "Drag away from the junction for a gentler split or merge.";
                case Grip.Run: return "Drag to make the straight section longer or shorter.";
                case Grip.Gap: return Design.CopyBeside ? "Drag across the original road or track to switch sides." :
                    Design.Pick?.First.Rail == true ? "Drag sideways to move the tracks closer together or farther apart." :
                    Design.Mode == WorkMode.Split ? "Drag sideways to set the gap. With Snap on, the ramp can follow the outside lane straight ahead." : "Drag sideways to set the gap between road edges.";
                case Grip.Bend: return "Drag sideways to reshape the bend.";
                case Grip.Centre: return "Drag to move the loop. Its size and both ends stay fixed.";
                case Grip.CentreA: return "Drag along the approach at A to slide the bend or sideways to change its radius.";
                case Grip.CentreB: return "Drag along the approach at B to slide the bend or sideways to change its radius.";
                case Grip.Radius: return "Drag outwards for a wider loop or inwards for a tighter one.";
                case Grip.Move: return Design.Placing && !Design.Pick.Interior ?
                    "Drag the selection. Shift-click to remove this node." : "Drag this point to reshape the curve.";
                case Grip.Peak: return Design.SlideNodes ? "Drag along the route to place the crest or dip." :
                    "Drag to another node. Choose Slide for precise positioning.";
                case Grip.Deck: return "Drag to make the flat section longer or shorter.";
                default: return "";
            }
        }

        private bool UpdateHandles()
        {
            CollectHandles();
            over = Grip.None;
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
                    if (uv.z <= 0 || Design.EditingRun && (grip.Kind == Grip.A || grip.Kind == Grip.B)) continue;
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
                        double length = peak ? station : Math.Max(0, station - Design.Slope.LevelStart);
                        double current = peak ? Design.Slope.LevelStart : Design.Slope.LevelEnd - Design.Slope.LevelStart;
                        if (Design.SlideNodes) length = Math.Round(length, 2);
                        if (Math.Abs(length - current) > .005)
                            Command((peak ? "set-peak:" : "set-deck:") + length.ToString(CultureInfo.InvariantCulture));
                    }
                }
                else if (travelled && (drag.Kind == Grip.Centre || drag.Kind == Grip.CentreA || drag.Kind == Grip.CentreB))
                {
                    float2 target = drag.Point.xz + delta;
                    if (Snap) target = math.round(target * 2) * .5f;
                    if (Session.Path?.Crossing != null)
                    {
                        bool? first = drag.Kind == Grip.Centre ? (bool?)null : drag.Kind == Grip.CentreA;
                        LanePose centre;
                        if (!first.HasValue) centre = LoopSolver.ArcCentre(Session.Path);
                        else if (!LoopSolver.TryBendCentre(Session.Path, first.Value, out centre, out _)) centre = default;
                        if (math.distancesq(At(centre).xz, target) > .0001f)
                            Session.MoveCentre(target.x, -target.y, first);
                    }
                }
                else if (travelled && (drag.Kind == Grip.A || drag.Kind == Grip.B))
                    DragContact(drag, delta);
                else if (travelled && drag.Kind == Grip.Gap && Design.CopyBeside)
                {
                    DragParallel(drag, delta);
                }
                else if (travelled)
                {
                    double raw = drag.Value + math.dot(delta, drag.Direction);
                    double value = Snap ? Math.Round(raw * 2) * .5 : Math.Round(raw, 2);
                    if (drag.Kind == Grip.Gap)
                    {
                        value = Math.Max(Design.GapFloor, value);
                        if (Snap && Design.Mode == WorkMode.Split && !Design.Pick.First.Rail && Math.Abs(value - Design.TangentGap) <= .25)
                            value = Design.TangentGap;
                    }
                    if (drag.Kind == Grip.Run) value = Math.Max(0, value);
                    if (drag.Kind == Grip.Taper) value = Math.Max(.5, value);
                    if (drag.Kind == Grip.Radius)
                        value = raw <= Session.MinimumRadius ? Session.MinimumRadius : Math.Max(Session.MinimumRadius, value);
                    double current = drag.Kind == Grip.Gap ? Design.Gap : drag.Kind == Grip.Taper ? Design.Taper :
                        drag.Kind == Grip.Run ? Design.Run : drag.Kind == Grip.Radius ? Session.Radius :
                        Design.Mode == WorkMode.Smooth ? Design.Bend : Session.Bend;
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

        private void DragContact(Handle drag, float2 delta)
        {
            bool first = drag.Kind == Grip.A;
            var road = first ? Session.A : Session.B;
            var target = drag.Point + new float3(delta.x, 0, delta.y);
            if (road != null && road.TrySlide(EntityManager, target, first, config.leftHandTraffic, Snap, out var moved))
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
                var mid = At(DisplayPath.At((Design.Mark + DisplayPath.Length) * .5));
                if (Design.CopyBeside)
                    mid = grip.Point - new float3(grip.Direction.x, 0, grip.Direction.y) * (float)grip.Value;
                float size = grip.Size;
                buffer.DrawDashedLine(new Color(1, .45f, .12f), new Line3.Segment(mid, grip.Point),
                    size * .09f, size * .4f, size * .2f);
            }
        }
    }
}
