using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Buffer = Game.Rendering.OverlayRenderSystem.Buffer;
using RaycastHit = Game.Common.RaycastHit;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        internal readonly DrawSession Draft = new DrawSession();
        internal bool Drawing => Design.Mode == WorkMode.Draw;
        private Entity drawChoice;
        internal int DrawChoice => Highways.Find(drawChoice)?.Index ?? 0;
        internal HighwayCatalog.Entry DrawRoad => DrawType(Draft);
        private DrawSession drawAim;
        private DrawPoint drawMagnet;
        private int drawGrip = -1;
        private float lastPointTime = -1;
        private Vector3 lastPointScreen, gripDown;
        private float3 gripOrigin;
        private bool drawTravel, closeStraight;

        private HighwayCatalog.Entry DrawType(DrawSession s) =>
            Highways.DrawType(drawChoice, (s.First.Road ?? s.Last.Road)?.Type ?? Entity.Null);

        private void FollowDrawDepth()
        {
            var type = DrawRoad;
            if (type == null || !EntityManager.HasComponent<NetGeometryData>(type.Prefab)) return;
            var net = EntityManager.GetComponentData<NetGeometryData>(type.Prefab);
            ChangeView(DrawSession.TunnelView(Draft.Height, net.m_ElevationLimit,
                (net.m_Flags & Game.Net.GeometryFlags.LoweredIsTunnel) != 0));
        }

        private bool TunnelEnd(Entity edge, Entity node, bool atEnd)
        {
            if (PreviewGeometry.Tunnel(EntityManager, edge, atEnd)) return true;
            if (!EntityManager.HasComponent<Elevation>(node)) return false;
            var type = EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab;
            if (!EntityManager.HasComponent<NetGeometryData>(type)) return false;
            var geometry = EntityManager.GetComponentData<NetGeometryData>(type);
            return DrawSession.TunnelView(math.cmax(EntityManager.GetComponentData<Elevation>(node).m_Elevation),
                geometry.m_ElevationLimit, (geometry.m_Flags & Game.Net.GeometryFlags.LoweredIsTunnel) != 0);
        }

        internal void PlaceDrawPoint(DrawPoint point, bool line = false)
        {
            if (Draft.Add(point, line)) RefreshDesign();
        }

        internal void MoveDrawPoint(int index, DrawPoint point)
        {
            if (Draft.Move(index, point)) RefreshDesign();
        }

        // A cursor over the last bit of grass just beyond the asphalt should
        // find the end even if the player never hovered the road itself.
        private bool DrawMatches(HighwaySection road, int replacing)
        {
            if (road == null) return false;
            var choice = Highways.Find(drawChoice);
            if (choice != null) return choice.Matches(road);
            var fixedEnd = replacing == 0 ? Draft.Last.Road : Draft.First.Road;
            return fixedEnd == null || fixedEnd.SameNetwork(road);
        }

        internal bool TryDrawEnd(Entity target, float3 hit, out DrawPoint point, bool project = false, int replacing = -1)
        {
            DrawPoint nearest = default;
            float best = HighwayLanes.SnapMetres * HighwayLanes.SnapMetres + .001f;
            void Inspect(Entity edge)
            {
                if (edge == Entity.Null || !EntityManager.HasComponent<Edge>(edge) ||
                    EntityManager.HasComponent<Temp>(edge) ||
                    EntityManager.HasComponent<Deleted>(edge)) return;
                var ends = EntityManager.GetComponentData<Edge>(edge);
                void Visit(Entity node, bool atEnd)
                {
                    if (HighwaySection.Degree(EntityManager, node) != 1) return;
                    var location = EntityManager.GetComponentData<Node>(node).m_Position;
                    // A terrain hit and a tunnel end under the pointer can
                    // have very different XZ coordinates in an oblique view.
                    var aim = project && CursorAt(cursorScreen, location, out var screenHit) ? screenHit : hit;
                    float distance = math.distancesq(location.xz, aim.xz);
                    if (distance >= best || TunnelEnd(edge, node, atEnd) != Underground) return;
                    if (!Underground && target != node && target != edge &&
                        math.abs(location.y - hit.y - Draft.Height) > 6 && math.abs(location.y - hit.y) > 6) return;
                    var road = drawMagnet.Node == node && drawMagnet.Road?.Id == edge && drawMagnet.Current(EntityManager)
                        ? drawMagnet.Road : HighwaySection.Read(EntityManager, edge, true);
                    if (!DrawMatches(road, replacing)) return;
                    best = distance;
                    nearest = new DrawPoint(location, road, atEnd);
                }
                Visit(ends.m_Start, false);
                Visit(ends.m_End, true);
            }
            if (target != Entity.Null && HighwaySection.Degree(EntityManager, target) == 1)
                Inspect(EntityManager.GetBuffer<ConnectedEdge>(target, true)[0].m_Edge);
            else Inspect(target);
            if (!nearest.Attached)
            {
                float3? far = null;
                if (project && (Underground || Draft.Height > 0))
                {
                    float depth = (float)Draft.Height;
                    if (Underground && DrawRoad is HighwayCatalog.Entry type &&
                        EntityManager.HasComponent<PlaceableNetData>(type.Prefab))
                        depth = math.min(depth, EntityManager.GetComponentData<PlaceableNetData>(type.Prefab).m_ElevationRange.min);
                    if (CursorAt(cursorScreen, hit + new float3(0, depth, 0), out var atDepth))
                        far = atDepth;
                }
                NearbyRoads(hit, Inspect, far);
            }
            point = nearest;
            return nearest.Attached;
        }

        // Open ends extend in the road's heading. A point on the side of
        // a road instead terminates a branch and leaves the heading free.
        internal bool TryDrawJunction(Entity target, float3 hit, out DrawPoint point, int replacing = -1)
        {
            point = default;
            if (!Draft.Intersections || Draft.Closed) return false;
            bool directNode = HighwaySection.Degree(EntityManager, target) >= 2;
            var best = float.PositiveInfinity;
            var result = default(DrawPoint);
            var heights = terrain.GetHeightData(true);
            void Inspect(Entity edge)
            {
                var road = HighwaySection.Read(EntityManager, edge, true);
                if (!DrawMatches(road, replacing)) return;
                float distance = MathUtils.Distance(road.Axis.xz, hit.xz, out float t);
                bool atNode = directNode && (road.Ends.m_Start == target || road.Ends.m_End == target);
                if (!atNode && distance > math.max(3, road.Width * .5f) || distance >= best) return;
                var at = MathUtils.Position(road.Axis, t);
                // Reuse a nearby through node instead of leaving a tiny stub.
                bool end = atNode ? road.Ends.m_End == target : t > .5f;
                int degree = 0;
                if (atNode || DrawPoint.NearNode(road.Axis, at, end))
                {
                    var node = end ? road.Ends.m_End : road.Ends.m_Start;
                    degree = HighwaySection.Degree(EntityManager, node);
                    if (degree < 2) return;
                    at = EntityManager.GetComponentData<Node>(node).m_Position;
                    t = end ? 1 : 0;
                }
                // A ray can land on the deck itself. Draw height is measured
                // from terrain, so adding it to the ray hit counts it twice.
                // A direct first click can start on the deck. Subsequent points
                // must match the chosen level, even when the cursor crosses it.
                bool startHere = Draft.Count == 0 && (edge == target || atNode) && Draft.Height == 0 &&
                    math.abs(at.y - hit.y) <= 1;
                if (!startHere && math.abs(at.y - TerrainUtils.SampleHeight(ref heights, at) - Draft.Height) > 1) return;
                best = distance;
                result = new DrawPoint(at, road, t == 1, station: t, degree: degree);
            }
            if (directNode)
                foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(target, true)) Inspect(link.m_Edge);
            else Inspect(target);
            if (!result.Attached) NearbyRoads(hit, Inspect);
            point = result;
            return result.Junction;
        }

        private bool AimPoint(int index, bool moving, out DrawPoint p, out string snap)
        {
            p = default;
            snap = "";
            if (!OverMap || !GetRaycastResult(out Entity entity, out RaycastHit hit)) return false;
            var at = hit.m_HitPosition;
            if (!math.all(math.isfinite(at))) return false;
            var data = terrain.GetHeightData(true);
            if (moving && CursorAt(gripDown, gripOrigin, out var start) &&
                CursorAt(cursorScreen, gripOrigin, out var current))
            {
                at.xz = gripOrigin.xz + current.xz - start.xz;
                if (entity == Entity.Null) at.y = TerrainUtils.SampleHeight(ref data, at);
            }
            int replacing = moving ? index : -1;
            if (Snap && !Draft.Closed && (!moving || index == 0 || index == Draft.Count - 1) && TryDrawEnd(entity, at, out p, !moving, replacing))
            {
                drawMagnet = p;
                snap = Underground ? "Tunnel end" : p.Road.Path ? "Open path end" : p.Road.Rail ? "Open track end" : "Open road end";
                return true;
            }
            drawMagnet = default;
            if ((!moving || index == 0 || index == Draft.Count - 1) && TryDrawJunction(entity, at, out p, replacing))
            {
                snap = p.Node != Entity.Null ? "Join this junction" :
                    p.Road.Path ? "Join this path" : p.Road.Rail ? "Join this track" : "Join this road";
                return true;
            }
            if (SnapAxis && (index > 0 || moving && Draft.Count > 1))
            {
                int previous = index > 0 ? index - 1 : 1;
                var origin = Draft[previous];
                var heading = origin.Attached ? origin.Heading(previous == 0) :
                    index > 1 ? origin.At.xz - Draft[index - 2].At.xz :
                    index == 0 && Draft.Count > 2 ? Draft[2].At.xz - origin.At.xz : new float2(1, 0);
                at.xz = DrawSession.SnapToAxis(at.xz, origin.At.xz, heading, out bool aligned);
                if (aligned) snap = "Aligned";
            }
            at.y = TerrainUtils.SampleHeight(ref data, at);
            p = new DrawPoint(at);
            return true;
        }

        private float GripSize(float3 p)
        {
            if (!cameras.TryGetViewer(out var viewer)) return 5;
            float3 eye = viewer.camera.transform.position;
            return math.clamp(math.distance(eye, p) * .014f, 2.5f, 17);
        }

        private int HoverDrawPoint()
        {
            int hit = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < Draft.Count; ++i)
            {
                var p = Draft.Position(i);
                if (!CursorAt(pressed ? pressScreen : cursorScreen, p, out var at)) continue;
                float distance = math.distance(p.xz, at.xz);
                if (distance >= best || distance > GripSize(p) * .75f) continue;
                best = distance;
                hit = i;
            }
            return hit;
        }

        private void SolveDraw(DrawSession draft)
        {
            if (draft == null) return;
            var data = terrain.GetHeightData(true);
            draft.Solve((x, z) => TerrainUtils.SampleHeight(ref data, new float3((float)x, 0, (float)z)));
        }

        private JobHandle UpdateDrawing(JobHandle deps)
        {
            Hint = "";
            if (!Draft.Current(EntityManager))
            {
                var heights = terrain.GetHeightData(true);
                Draft.ReleaseChangedEnds(EntityManager, p => TerrainUtils.SampleHeight(ref heights, p));
                drawMagnet = default;
                drawGrip = -1;
                RefreshDesign();
                Hint = "A snapped road changed. Drag the loose end to reconnect it.";
            }
            bool over = OverMap && !Editing;
            int hot = over && drawGrip < 0 ? HoverDrawPoint() : -1;
            bool click = over && pressed && drawGrip < 0;
            bool line = Draft.Count > 0 && shiftedPress;
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool last = hot >= 0 && hot == Draft.Count - 1;
            // A snap can place a point a few metres from the pointer. A
            // second press at the same pixel should still finish that road.
            bool finish = click && !Draft.Review && Draft.Count >= 2 && hot < 0 &&
                now - lastPointTime <= .55f && Vector3.Distance(pressScreen, lastPointScreen) < 10;
            if (finish) Command("finish");
            else if (click && hot >= 0)
            {
                lastPointTime = -1;
                drawGrip = hot;
                closeStraight = line;
                gripDown = pressScreen;
                gripOrigin = Draft.Position(hot);
                drawTravel = false;
            }

            DrawPoint? cursor = null;
            if (drawGrip >= 0)
            {
                drawTravel |= Vector3.Distance(gripDown, cursorScreen) > 3;
                if (drawTravel) lastPointTime = -1;
                if (drawTravel && AimPoint(drawGrip, true, out var p, out var snap))
                {
                    MoveDrawPoint(drawGrip, p);
                    Hint = snap;
                }
                if (released)
                {
                    bool end = Draft.FinishOnRelease(drawGrip, drawTravel, over);
                    bool close = Draft.CloseOnRelease(drawGrip, drawTravel, over);
                    bool resume = !drawTravel && over && Draft.Resume(drawGrip);
                    drawGrip = -1;
                    if (resume)
                    {
                        drawMagnet = default;
                        FollowDrawDepth();
                        RefreshDesign();
                    }
                    else if (close) PlaceDrawPoint(Draft.First, closeStraight);
                    else if (end) Command("finish");
                }
            }
            else if (Draft.CanResume(hot)) Hint = "Click to continue from this end or drag to move it.";
            else if (hot == 0 && Draft.CanClose) Hint = line ? "Click to close with a straight section." :
                "Click to join the ends or drag to move the first point.";
            else if (hot >= 0) Hint = last && Draft.Count >= 2 && !Draft.Review
                ? "Click to pause drawing or drag to move this point." : $"Point {hot + 1} · Drag to move";
            else if (!Draft.Review && over && AimPoint(Draft.Count, false, out var point, out var snap))
            {
                if (click)
                {
                    int before = Draft.Count;
                    PlaceDrawPoint(point, line);
                    if (before < Draft.Count)
                    {
                        lastPointTime = now;
                        lastPointScreen = pressScreen;
                        if (doublePressed && Draft.Count >= 2 && !Draft.Review) Command("finish");
                    }
                }
                else
                {
                    cursor = point;
                    Hint = snap;
                }
            }

            deps = UpdatePlan(deps);
            if (hot == 0 && Draft.CanClose && drawGrip < 0)
            {
                if (drawAim?.Closed != true || drawAim.LastStraight != line)
                {
                    drawAim = Draft.ClosingCandidate(line);
                    SolveDraw(drawAim);
                    hoverPlan = null;
                    stillFrames = 0;
                }
            }
            else if (cursor.HasValue && Draft.Count > 0)
            {
                if (drawAim == null || drawAim.Closed || drawAim.LastStraight != line || !drawAim.Last.Same(cursor.Value))
                {
                    drawAim = Draft.Candidate(cursor.Value, line);
                    SolveDraw(drawAim);
                    hoverPlan = null;
                    stillFrames = 0;
                }
                if (drawAim?.Path != null)
                {
                    string target = Hint.Length > 0 ? Hint + " · " : "";
                    if (line) target = "Straight · " + target;
                    Hint = $"{target}{drawAim.Path.Length:F1} m · {drawAim.Grade:F1}%";
                }
                else Hint = drawAim?.Message ?? "Choose another point.";
            }
            else drawAim = null;
            deps = HoverPreview(deps, drawAim?.Path != null);
            var visible = drawAim ?? Draft;
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            if (visible.Count == 0 && !cursor.HasValue) return ShowSlopeNodes(buffer, deps, null);
            DrawWarnings(buffer);
            PreviewOverlay.DrawSketch(buffer, visible, DrawType(visible), CombHeight(visible.Path), CursorFraction,
                NativeBlend(drawAim != null));
            var drawn = plan?.Drawing ?? hoverPlan?.Drawing;
            if (drawn != null)
                foreach (var junction in drawn.Junctions)
                    buffer.DrawCircle(Color.white, new Color(.22f, 1, .63f, .55f), .7f, 0, new float2(0, 1),
                        junction.Position + new float3(0, .5f, 0), 6f);
            for (int i = 0; i < visible.Count; ++i)
            {
                var p = visible.Position(i);
                DrawGrip(buffer, p, GripSize(p), i == 0, visible[i].Attached,
                    i == drawGrip || i == hot, i >= Draft.Count);
            }
            if (cursor.HasValue && drawAim == null)
                DrawGrip(buffer, cursor.Value.At, GripSize(cursor.Value.At), true, cursor.Value.Attached, false, true);
            return ShowSlopeNodes(buffer, deps, null);
        }

        private static void DrawGrip(Buffer buffer, float3 p, float size, bool first, bool snapped, bool hot, bool ghost)
        {
            var color = snapped ? new Color(.27f, 1, .68f) : ghost ? new Color(.83f, .94f, 1) :
                first ? new Color(.28f, .85f, 1) : new Color(1, .63f, .2f);
            var at = p + new float3(0, .55f, 0);
            if (snapped) buffer.DrawCircle(color, Color.clear, size * .1f, 0, new float2(0, 1), at, size * 1.6f);
            buffer.DrawCircle(hot ? color : Color.white, hot ? Color.white : color,
                size * .16f, 0, new float2(0, 1), at, size * (hot ? 1.25f : ghost ? .75f : 1));
        }
    }
}
