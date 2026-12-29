using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.InputSystem;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private NodeAction nodeMode, pressedAction;
        private HighwayPick nodeHover, nodePress;
        private bool contextualPress;
        private float3 lastSlide;
        internal bool PickingHeight { get; private set; }

        // A road hit often returns its edge even under a node marker. Take
        // exact node heights there, and the centreline between markers.
        internal bool HeightSource(Entity entity, float3 hit, out float3 point)
        {
            point = default;
            var em = EntityManager;
            if (entity == Entity.Null || em.HasComponent<Deleted>(entity) || em.HasComponent<Temp>(entity)) return false;
            if (em.HasComponent<Node>(entity))
                point = em.GetComponentData<Node>(entity).m_Position;
            else if (em.HasComponent<Edge>(entity) && em.HasComponent<Curve>(entity))
            {
                var curve = em.GetComponentData<Curve>(entity).m_Bezier;
                if (HighwaySection.TryNearestEnd(em, entity, hit, out _, out var near, out var far) &&
                    HighwayLanes.InNodeRange(near, far, hit,
                        CursorAt(pressed ? pressScreen : cursorScreen, near, out var projected) ? projected : hit,
                        GripSize(near) * .75f))
                    point = near;
                else
                {
                    MathUtils.Distance(curve.xz, hit.xz, out float t);
                    point = MathUtils.Position(curve, t);
                }
            }
            else if (em.HasComponent<Game.Objects.Transform>(entity))
                point = em.GetComponentData<Game.Objects.Transform>(entity).m_Position;
            else return false;
            return math.all(math.isfinite(point));
        }

        private float3? PickMoveHeight()
        {
            over = Grip.None;
            Hint = "Click a node, road, track, path or object to match its height. Right-click to cancel.";
            if (!OverMap || Editing || !GetRaycastResult(out Entity entity, out RaycastHit hit) ||
                !HeightSource(entity, hit.m_HitPosition, out var point)) return null;
            Hint = $"Click to match {point.y:0.##} m. Right-click to cancel.";
            if (pressed)
            {
                Design.SetMoveHeight(point.y - Design.Pick.Position.y);
                MoveNote = "";
                RefreshDesign();
            }
            return point;
        }

        internal void PlaceNode(HighwayPick pick, NodeAction action, float3 target)
        {
            Design.EditNode(pick, action, target);
            RefreshDesign();
        }

        private bool NodeInputActive => nodePress != null || Design.NodeEdit != NodeAction.Move ||
            !Design.Placed && !Dragging && (controlPress || shiftedPress || nodeMode != NodeAction.Move);

        internal NodeAction NodeMode => PickingHeight ? NodeAction.Move : Design.NodeEdit != NodeAction.Move ? Design.NodeEdit :
            nodePress != null ? pressedAction : shiftedPress ? NodeAction.Slide : controlPress && nodeHover != null ?
                (nodeHover.Interior ? NodeAction.Add : NodeAction.Remove) : nodeMode;

        private JobHandle UpdateNodeInput(JobHandle deps)
        {
            over = Grip.None;
            if (nodePress == null && !Design.Placed)
            {
                var previous = nodeHover ?? hoverMove;
                nodeHover = hoverMove = null;
                if (OverMap && !Editing)
                {
                    if (pressed && previous != null && previous.Current(EntityManager) &&
                        CursorAt(pressScreen, previous.Position, out var down) &&
                        math.distance(down.xz, previous.Position.xz) < 3f)
                        nodeHover = previous;
                    else if (GetRaycastResult(out Entity entity, out RaycastHit hit))
                        HighwayPick.TryPick(EntityManager, entity, hit.m_HitPosition, WorkMode.Move,
                            config.leftHandTraffic, out nodeHover, out _, snap: Snap && (controlPress || shiftedPress || nodeMode != NodeAction.Add));
                }
                if (nodeHover != null)
                {
                    var action = NodeMode;
                    bool add = action == NodeAction.Add;
                    bool junction = action == NodeAction.Slide && nodeHover.BoundaryDegree >= 3;
                    if (add ? !nodeHover.Interior : nodeHover.Second == null && !junction)
                    {
                        Hint = add ? "Pick a point between nodes." : "Pick a node between two sections.";
                        if (shiftedPress && !nodeHover.Interior)
                        {
                            Hint = "Shift-click to change the selection.";
                            if (pressed) ToggleMoveNode(nodeHover);
                        }
                        nodeHover = null;
                    }
                    else
                    {
                        Hint = add ? "Click to add a node." : shiftedPress ? "Shift-click to select or Shift-drag to slide." :
                            action == NodeAction.Remove ? "Click to remove this node." : "Drag along the road, track or path.";
                        if (pressed && CursorAt(pressScreen, nodeHover.Position, out pressedAt))
                        {
                            nodePress = nodeHover;
                            pressedAction = action;
                            contextualPress = controlPress || shiftedPress;
                            travelled = false;
                            lastSlide = nodePress.Position;
                            retuneLast = false;
                            MoveNote = "";
                        }
                    }
                }
            }
            if (nodePress != null)
            {
                // The modifier can come up before the mouse button.
                bool finish = contextualPress && Mouse.current != null ? !Mouse.current.leftButton.isPressed : released;
                if (!OverMap || !nodePress.Current(EntityManager) || !CursorAt(cursorScreen, nodePress.Position, out var cursor))
                {
                    DiscardMove();
                    return UpdatePlan(deps);
                }
                var delta = cursor.xz - pressedAt.xz;
                travelled |= math.lengthsq(delta) > .25f;
                var target = nodePress.Position + new float3(delta.x, 0, delta.y);
                if (pressedAction == NodeAction.Slide && travelled && math.distancesq(target, lastSlide) > .0001f)
                {
                    lastSlide = target;
                    PlaceNode(nodePress, pressedAction, target);
                }
                if (finish)
                {
                    if (!travelled && pressedAction != NodeAction.Slide)
                        PlaceNode(nodePress, pressedAction, nodePress.Position);
                    var selected = nodePress;
                    nodePress = nodeHover = null;
                    if (!travelled && contextualPress && pressedAction == NodeAction.Slide)
                        ToggleMoveNode(selected);
                    if (Design.NodeEdit != NodeAction.Move) ReleaseMove(true, true);
                }
            }
            deps = UpdatePlan(deps);
            var pick = Design.NodeEdit != NodeAction.Move ? Design.Pick : nodePress ?? nodeHover;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            if (Design.NodeEdit == NodeAction.Move && Design.Pick != null)
                PreviewOverlay.DrawNetwork(buffer, Design, Design.Pick, 0, -1, Highways);
            if (pick == null) return ShowSlopeNodes(buffer, deps, null);
            if (Design.NodeEdit != NodeAction.Move)
                PreviewOverlay.DrawNetwork(buffer, Design, pick, CombHeight(Design.Path), CursorFraction, Highways);
            if (cameras.TryGetViewer(out var viewer))
            {
                var point = Design.NodeEdit == NodeAction.Slide ? Design.Target : pick.Position;
                var kind = NodeMode == NodeAction.Add ? Grip.AddNode : NodeMode == NodeAction.Remove ? Grip.RemoveNode : Grip.SlideNode;
                handles[handleCount++] = new Handle { Kind = kind, Point = point, Viewport = viewer.camera.WorldToViewportPoint(point) };
            }
            return ShowSlopeNodes(buffer, deps, pick);
        }
    }
}
