using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal enum WorkMode { Connect, Split, Divide, Move, Draw, Smooth, Merge, Slope, Parallel, SuperNode, Site }

    // Capture the undisturbed road and its physical lane count in each
    // direction. A stale selection is discarded before any Apply.
    internal sealed class HighwaySection
    {
        internal Entity Id, Type;
        internal Edge Ends;
        internal Bezier4x3 Axis;
        internal int Forward, Backward;
        internal float Width;
        internal TrackTypes Track;
        internal bool Rail => Track != TrackTypes.None;
        internal bool Path;
        internal bool SameNetwork(HighwaySection other) => other != null && Track == other.Track && Path == other.Path;
        internal string NextHint => Path ? "Pick another path." : Rail ? "Pick another track of the same kind." : "Pick another road.";
        private bool geometryOnly;
        internal readonly List<HighwayLanes.Piece> Snapshot = new List<HighwayLanes.Piece>();

        // CompositionSelectSystem compares the authored side with the map.
        // Reversing the piece order and flipping traffic are independent
        // prefab choices, including on asymmetric and custom roads.
        internal static CompositionFlags TrafficSide(GeometryFlags geometry, bool leftHand)
        {
            var result = new CompositionFlags();
            if (((geometry & GeometryFlags.IsLefthanded) != 0) == leftHand) return result;
            if ((geometry & GeometryFlags.InvertCompositionHandedness) != 0)
                result.m_General |= CompositionFlags.General.Invert;
            if ((geometry & GeometryFlags.FlipCompositionHandedness) != 0)
                result.m_General |= CompositionFlags.General.Flip;
            return result;
        }

        private static bool TryGeometry(EntityManager em, Entity edge, bool tracks, out Entity type, out TrackTypes track)
        {
            type = Entity.Null;
            track = TrackTypes.None;
            if (!em.HasComponent<Edge>(edge) || !em.HasComponent<Curve>(edge) ||
                !em.HasComponent<PrefabRef>(edge) || em.HasComponent<Temp>(edge) ||
                em.HasComponent<Deleted>(edge) || em.HasComponent<Owner>(edge) || em.HasComponent<Fixed>(edge))
                return false;
            type = em.GetComponentData<PrefabRef>(edge).m_Prefab;
            if (!em.HasComponent<NetGeometryData>(type)) return false;
            if (em.HasComponent<Road>(edge)) return true;
            if (!tracks) return false;
            if (em.HasComponent<PathwayData>(type))
                return em.HasComponent<PlaceableNetData>(type) &&
                    (em.GetComponentData<NetGeometryData>(type).m_Flags & GeometryFlags.Marker) == 0;
            track = TrackGeometry.Kind(em, type);
            return TrackGeometry.Supported(track);
        }

        // Height edits follow the physical network, even across lane changes or bus restrictions.
        internal static bool HeightEdge(EntityManager em, Entity edge) => TryGeometry(em, edge, true, out _, out _);
        internal static HighwaySection ReadHeight(EntityManager em, Entity edge) => Read(em, edge, true, heightOnly: true);

        internal static HighwaySection Read(EntityManager em, Entity edge, bool tracks = false, bool heightOnly = false)
        {
            if (!TryGeometry(em, edge, tracks, out var type, out var track)) return null;
            var source = new HighwaySection
            {
                Id = edge, Type = type, Track = track, Path = em.HasComponent<PathwayData>(type), geometryOnly = heightOnly,
                Ends = em.GetComponentData<Edge>(edge), Axis = em.GetComponentData<Curve>(edge).m_Bezier,
                Width = em.GetComponentData<NetGeometryData>(type).m_DefaultWidth
            };
            if (source.Path)
            {
                var composition = em.HasComponent<Composition>(edge) ? em.GetComponentData<Composition>(edge).m_Edge : Entity.Null;
                // CompositionState road direction flags omit dedicated cycle lanes.
                // Inspect the same active lane types as the prefab catalog.
                bool forward = false, backward = false;
                if (em.HasBuffer<NetCompositionLane>(composition))
                    foreach (var lane in em.GetBuffer<NetCompositionLane>(composition, true))
                    {
                        var flags = lane.m_Flags;
                        if ((flags & (LaneFlags.Master | LaneFlags.Secondary | LaneFlags.Virtual)) != 0) continue;
                        if ((flags & LaneFlags.Pedestrian) != 0) { forward = backward = true; break; }
                        if (!Pathway.IsCycleLane(em, lane.m_Lane)) continue;
                        if ((flags & LaneFlags.Twoway) != 0) { forward = backward = true; break; }
                        if ((flags & LaneFlags.Invert) != 0) backward = true;
                        else forward = true;
                    }
                source.SetPathAxis(forward, backward);
                return source;
            }
            if (heightOnly) return source;
            if (!HighwayLanes.ReadLanes(em, edge, source.Snapshot, null, source.Rail)) return null;
            int fStart = 0, fEnd = 0, bStart = 0, bEnd = 0;
            foreach (var piece in source.Snapshot)
            {
                var d = piece.Delta;
                if (d.x == 0) ++fStart;
                if (d.y == 1) ++fEnd;
                if (d.x == 1) ++bStart;
                if (d.y == 0) ++bEnd;
            }
            if (fStart != fEnd || bStart != bEnd || fStart + bStart == 0) return null;
            source.Forward = fStart;
            source.Backward = bStart;
            return source;
        }

        // A path is a shared surface. Pick the physical centreline from either
        // end, independently of how many walking/cycling lanes the game cut.
        // PreviewLinks checks the actual path nodes before allowing a build.
        internal void SetPathAxis(bool forward = true, bool backward = true)
        {
            geometryOnly = true;
            Forward = forward || !backward ? 1 : 0;
            Backward = backward || !forward ? 1 : 0;
            if (Forward > 0) Snapshot.Add(new HighwayLanes.Piece(Axis, new float2(0, 1)));
            if (Backward > 0) Snapshot.Add(new HighwayLanes.Piece(MathUtils.Invert(Axis), new float2(1, 0)));
        }

        // A node can touch a road, a track and an uneditable service edge.
        // Use the same eligibility rule for a direct hit and for the path out of A.
        internal static HighwaySection ReadStretch(EntityManager em, Entity id, bool copy, TrackTypes? track, bool? path = null)
        {
            var road = ReadHeight(em, id);
            if (road == null || track.HasValue && road.Track != track.Value || path.HasValue && road.Path != path.Value)
                return null;
            return !copy || HighwayCatalog.Available(em, road.Type, road.Rail) ? road : null;
        }

        internal bool Current(EntityManager em) => (geometryOnly ? HeightEdge(em, Id) :
            HighwayLanes.ReadLanes(em, Id, null, Snapshot, Rail)) &&
            em.GetComponentData<PrefabRef>(Id).m_Prefab == Type &&
            em.GetComponentData<Curve>(Id).m_Bezier.Equals(Axis) && em.GetComponentData<Edge>(Id).Equals(Ends);

        // A lane mouth can be offset or trimmed. Use the actual node centres
        // for snapping, and keep the opposite centre for the hover radius.
        internal static bool TryNearestEnd(EntityManager em, Entity edge, float3 hit,
            out Entity node, out float3 near, out float3 far, bool startOnTie = false)
        {
            node = Entity.Null;
            near = far = default;
            if (!em.HasComponent<Edge>(edge)) return false;
            var ends = em.GetComponentData<Edge>(edge);
            if (!em.HasComponent<Node>(ends.m_Start) || !em.HasComponent<Node>(ends.m_End)) return false;
            var a = em.GetComponentData<Node>(ends.m_Start).m_Position;
            var b = em.GetComponentData<Node>(ends.m_End).m_Position;
            float da = math.distancesq(hit.xz, a.xz), db = math.distancesq(hit.xz, b.xz);
            bool start = startOnTie ? da <= db : da < db;
            node = start ? ends.m_Start : ends.m_End;
            near = start ? a : b;
            far = start ? b : a;
            return true;
        }

        internal static int Degree(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<ConnectedEdge>(node) || !em.HasComponent<Node>(node) ||
                em.HasComponent<Temp>(node) || em.HasComponent<Deleted>(node) || em.HasComponent<Owner>(node) ||
                em.HasComponent<Fixed>(node)) return -1;
            return em.GetBuffer<ConnectedEdge>(node, true).Length;
        }
    }

    internal sealed class HighwayPick
    {
        internal HighwaySection First, Second;
        internal LaneTransition Transition;
        internal bool SharedRamp => Transition?.Continuous == true;
        internal Entity Node;
        internal bool FromEnd, Interior, Entry;
        internal bool FollowEdge;
        internal bool HoldFirst, HoldLast;
        internal float T;
        internal float3 Position;
        internal float2 Direction;
        internal int Out, In, BoundaryDegree;
        internal bool Right;
        // Prefer a tangent that peels away from an existing bend. The sign
        // of this cross-section is relative to the driver, also on entries.
        internal bool? OutsideOnBend
        {
            get
            {
                if (In != 0 || Transition != null || !Interior && Second == null) return null;
                var next = Interior ? First : Second;
                bool forward = Interior ? FromEnd : next.Ends.m_Start == Node;
                float t0 = Interior ? T : forward ? 0 : 1;
                var normal = MathUtils.Right(Direction);
                for (int i = 0; i < 2; ++i)
                {
                    float fraction = i == 0 ? .4f : .75f;
                    float t = math.lerp(t0, forward ? 1 : 0, fraction);
                    float side = math.dot(MathUtils.Position(next.Axis.xz, t) - Position.xz, normal);
                    if (math.abs(side) > .25f) return (side < 0) != Entry;
                }
                return null;
            }
        }

        internal double LaneCentre(bool outgoing, bool right, int count, List<Bezier4x3> guides = null)
        {
            var lanes = new List<(float offset, HighwayLanes.Piece piece, float t)>();
            foreach (var lane in First.Snapshot)
            {
                var delta = lane.Delta;
                if (delta.y > delta.x != (outgoing == FromEnd) ||
                    T < math.min(delta.x, delta.y) || T > math.max(delta.x, delta.y) ||
                    T == .5f && (FromEnd ? math.min(delta.x, delta.y) == T : math.max(delta.x, delta.y) == T)) continue;
                float t = (T - delta.x) / (delta.y - delta.x);
                // A lane and a curved centreline can have different
                // Bézier parameters where the same cross-section cuts them.
                if (Interior && !HighwayLanes.Straight(First.Axis))
                {
                    for (int i = 0; i < 5; ++i)
                    {
                        var v = MathUtils.Tangent(lane.Curve.xz, t);
                        float rate = math.dot(v, Direction);
                        if (math.abs(rate) < .0001f) break;
                        float error = math.dot(MathUtils.Position(lane.Curve.xz, t) - Position.xz, Direction);
                        if (math.abs(error) < .0001f) break;
                        t = math.saturate(t - error / rate);
                    }
                }
                var point = MathUtils.Position(lane.Curve, t);
                lanes.Add((math.dot(point.xz - Position.xz, MathUtils.Right(Direction)), lane, t));
            }
            if (lanes.Count < count || count < 1) return 0;
            lanes.Sort((a, b) => a.offset.CompareTo(b.offset));
            double total = 0;
            for (int i = 0; i < count; ++i)
            {
                var selected = lanes[right ? lanes.Count - 1 - i : i];
                total += selected.offset;
                if (guides != null) AddGuide(guides, selected.piece, selected.t, outgoing);
            }
            return total / count;
        }

        // Highlight the road that stays in place. A lane can consist of two
        // separate curves, in either order in the game's lane buffer.
        private void AddGuide(List<Bezier4x3> guides, HighwayLanes.Piece lane, float t, bool outgoing)
        {
            var keep = outgoing ? new float2(0, t) : new float2(t, 1);
            if (keep.y > keep.x) guides.Add(MathUtils.Cut(lane.Curve, keep));
            if ((outgoing ? lane.Delta.x : lane.Delta.y) != .5f) return;
            float3 join = outgoing ? lane.Curve.a : lane.Curve.d;
            foreach (var other in First.Snapshot)
            {
                if ((outgoing ? other.Delta.y : other.Delta.x) != .5f ||
                    (lane.Delta.y > lane.Delta.x) != (other.Delta.y > other.Delta.x)) continue;
                if (math.distancesq(join, outgoing ? other.Curve.d : other.Curve.a) >= .01f) continue;
                guides.Add(other.Curve);
                break;
            }
        }

        internal Entity Far => FromEnd ? First.Ends.m_Start : First.Ends.m_End;
        internal Entity Other => Second.Ends.m_Start == Node ? Second.Ends.m_End : Second.Ends.m_Start;
        internal float3 FarPosition => FromEnd ? First.Axis.a : First.Axis.d;

        internal bool Current(EntityManager em) => First.Current(em) && (Second?.Current(em) ?? true) &&
            (Second == null || (HoldFirst == (HighwaySection.Degree(em, Far) != 1) &&
                HoldLast == (HighwaySection.Degree(em, Other) != 1))) &&
            (Interior || HighwaySection.Degree(em, Node) == (BoundaryDegree > 0 ? BoundaryDegree : Second == null ? 1 : 2));

        // Direction points from the picked road towards the two arms, even
        // when vehicles travel the other way. Right is always driver's right.
        internal HighwayPick AsRamp(bool entry)
        {
            if (Entry == entry) return this;
            var copy = (HighwayPick)MemberwiseClone();
            copy.Entry = entry;
            if (Second != null)
            {
                // Reverse the two arms at the SAME junction, even if the
                // adjacent edges were drawn in opposite storage order.
                copy.First = Second;
                copy.Second = First;
                copy.HoldFirst = HoldLast;
                copy.HoldLast = HoldFirst;
                copy.OrientAtNode();
                return copy;
            }
            if (!Interior && In > 0)
            {
                copy.In = Out;
                copy.Out = In;
                return copy;
            }
            copy.FromEnd = !FromEnd;
            copy.Direction = -Direction;
            if (!Interior)
            {
                copy.Node = Far;
                copy.Position = FarPosition;
                copy.T = 1 - T;
                copy.Direction = math.normalizesafe(MathUtils.Tangent(First.Axis.xz, copy.T)) * (copy.FromEnd ? 1 : -1);
            }
            return copy;
        }

        private void OrientAtNode()
        {
            FromEnd = First.Ends.m_End == Node;
            T = FromEnd ? 1 : 0;
            Out = FromEnd != Entry ? First.Forward : First.Backward;
            In = FromEnd != Entry ? First.Backward : First.Forward;
            Direction = math.normalizesafe(MathUtils.Tangent(First.Axis.xz, T)) * (FromEnd ? 1 : -1);
            Position = FromEnd ? First.Axis.d : First.Axis.a;
        }

        // Prefer the actual lane drop/gain. At a change of prefab with
        // the same lanes both ways, share the selected outside lane.
        internal static bool RampTransition(Entity node, float3 pos, HighwaySection a, HighwaySection b,
            float3 hit, bool entry, bool leftHand, bool direct, out HighwayLanes lanes)
        {
            bool Dedicated(bool exit, out HighwayLanes match) =>
                HighwayLanes.TryTransition(node, pos, a, b, hit, exit, leftHand, direct, out match) ||
                HighwayLanes.TryTransition(node, pos, b, a, hit, exit, leftHand, direct, out match);
            if (Dedicated(!entry, out lanes) || Dedicated(entry, out lanes)) return true;

            // On a two-way street either arm can supply the shared lane.
            // Follow the carriageway under the cursor in both storage orders.
            bool Shared(HighwaySection from, HighwaySection to, out HighwayLanes match) =>
                HighwayLanes.TryTransition(node, pos, from, to, hit, !entry, leftHand, direct,
                    out match, allowShared: true) && match.Transition.Continuous;
            if (!Shared(a, b, out lanes)) lanes = null;
            if (Shared(b, a, out var other) &&
                (lanes == null || other.SnapDistance(hit, !entry) < lanes.SnapDistance(hit, !entry))) lanes = other;
            return lanes != null;
        }

        // An ordinary edge boundary is a valid ramp contact. Reuse the
        // existing node instead of trying to cut off a zero-length piece.
        private static bool AtRoadJoin(EntityManager em, Entity target, float3 hit, bool leftHand,
            bool entry, bool snap, out HighwayPick pick)
        {
            pick = null;
            bool direct = em.HasComponent<Node>(target);
            Entity node = target;
            if (!direct && !HighwaySection.TryNearestEnd(em, target, hit, out node, out _, out _)) return false;
            if (HighwaySection.Degree(em, node) != 2) return false;
            var links = em.GetBuffer<ConnectedEdge>(node, true);
            var edge = direct ? links[0].m_Edge : target;
            var second = links[0].m_Edge == edge ? links[1].m_Edge : links[0].m_Edge;
            if (edge == second) return false;
            var pos = em.GetComponentData<Node>(node).m_Position;
            if (!direct && !snap && math.distance(pos.xz, hit.xz) > .01f) return false;
            var a = HighwaySection.Read(em, edge, true);
            var b = HighwaySection.Read(em, second, true);
            if (a == null || !a.SameNetwork(b)) return false;
            if ((a.Rail || b.Rail) && (a.Type != b.Type || !TrackGeometry.Through(em, edge, node, second))) return false;
            bool right;
            LaneTransition transition = null;
            if (!a.Path && a.Type != b.Type)
            {
                if (!RampTransition(node, pos, a, b, hit, entry, leftHand, direct, out var lanes)) return false;
                transition = lanes.Transition;
                a = transition.Wide;
                b = transition.Narrow;
                entry = !transition.Exit;
                right = lanes.NearestLane == lanes.Count;
            }
            else
            {
                bool atEnd = a.Ends.m_End == node;
                bool forward = a.Forward > 0;
                if (forward && a.Backward > 0 &&
                    HighwayLanes.TryFromCurves(edge, hit, false, false, a.Snapshot, out var lanes, out _, true))
                    forward = !lanes.Reversed;
                bool towardsNode = forward == atEnd;
                if (towardsNode == entry) { var old = a; a = b; b = old; }
                bool endA = a.Ends.m_End == node, startB = b.Ends.m_Start == node;
                int count = endA != entry ? a.Forward : a.Backward;
                if (count == 0 || count != (startB != entry ? b.Forward : b.Backward) ||
                    (endA != entry ? a.Backward : a.Forward) != (startB != entry ? b.Backward : b.Forward))
                    return false;
                float2 direction = math.normalizesafe(MathUtils.Tangent(a.Axis.xz, endA ? 1 : 0)) * (endA ? 1 : -1);
                var delta = hit.xz - pos.xz;
                float across = math.dot(delta, MathUtils.Right(direction));
                if (!direct && (math.abs(math.dot(delta, direction)) > HighwayLanes.SnapMetres ||
                    math.abs(across) > a.Width * .5f + 3)) return false;
                right = a.Forward > 0 && a.Backward > 0 || math.abs(across) < 1 ? !leftHand : (across > 0) != entry;
            }
            var join = new HighwayPick { First = a, Second = b, Node = node, Right = right,
                Entry = entry, Transition = transition };
            join.OrientAtNode();
            if (math.abs(math.dot(hit.xz - join.Position.xz, MathUtils.Right(join.Direction))) < 1)
                join.Right = join.OutsideOnBend ?? join.Right;
            if (join.Far == join.Other || math.lengthsq(join.Direction) < .99f) return false;
            join.HoldFirst = HighwaySection.Degree(em, join.Far) != 1;
            join.HoldLast = HighwaySection.Degree(em, join.Other) != 1;
            pick = join;
            return true;
        }

        internal static bool TryPick(EntityManager em, Entity hitObject, float3 hit, WorkMode mode, bool leftHand,
            out HighwayPick pick, out string message, bool entry = false, bool snap = true, TrackTypes? track = null,
            bool? path = null)
        {
            pick = null;
            entry &= mode == WorkMode.Split;
            if (mode == WorkMode.Split && AtRoadJoin(em, hitObject, hit, leftHand, entry, snap, out pick))
            {
                message = (pick.First.Path ? "Branch the path" : pick.First.Rail ? pick.Entry ? "Join the track" : "Branch off" : pick.Entry ? "On-ramp" : "Off-ramp") +
                    (pick.SharedRamp ? " sharing the outside lane" : pick.Transition == null ? " at this node" :
                    pick.Entry ? " where the lanes begin" : " where the lanes end");
                return true;
            }
            bool stretch = mode == WorkMode.Smooth || mode == WorkMode.Slope || mode == WorkMode.Parallel;
            message = mode == WorkMode.Slope ? "Choose two connected nodes." :
                stretch ? "Choose two nodes on one road, track or path." :
                mode == WorkMode.Merge ? "Choose an open end on a track, path or one-way road." :
                mode == WorkMode.Move ? "Drag a node, an open end or a point between nodes." :
                mode == WorkMode.Divide ? "Choose an open road, two-way track or path end." :
                "Pick a point along a road, track or path, or an open end.";
            Entity node = Entity.Null;
            Entity edge = hitObject;
            bool move = mode == WorkMode.Move;
            HighwaySection Approach(Entity id) => mode == WorkMode.Slope || move ? HighwaySection.ReadHeight(em, id) :
                stretch ? HighwaySection.ReadStretch(em, id, mode == WorkMode.Parallel, track, path) :
                HighwaySection.Read(em, id, true);
            HighwaySection road;
            if (em.HasComponent<Node>(hitObject))
            {
                node = hitObject;
                int degree = HighwaySection.Degree(em, node);
                if (stretch || move ? degree < 1 : degree != 1) return false;
                var connected = em.GetBuffer<ConnectedEdge>(node, true);
                edge = connected[0].m_Edge;
                road = Approach(edge);
                for (int i = 1; (stretch || move) && road == null && i < connected.Length; ++i)
                {
                    edge = connected[i].m_Edge;
                    road = Approach(edge);
                }
            }
            else road = Approach(edge);
            if (road == null) return false;
            var axis = road.Axis;
            bool fromEnd = node != Entity.Null ? node == road.Ends.m_End :
                math.distancesq(hit.xz, axis.d.xz) <= math.distancesq(hit.xz, axis.a.xz);
            bool interior = false;
            float t = fromEnd ? 1 : 0;
            if (move && node == Entity.Null)
            {
                MathUtils.Distance(axis.xz, hit.xz, out float along);
                float allowance = snap ? math.min(HighwayLanes.SnapMetres, MathUtils.Length(axis.xz) * .2f) : .75f;
                var onRoad = MathUtils.Position(axis.xz, along);
                if (math.distance(axis.a.xz, onRoad) > allowance && math.distance(axis.d.xz, onRoad) > allowance)
                {
                    t = along;
                    fromEnd = true;
                    interior = true;
                }
            }
            if (mode == WorkMode.Split)
            {
                if (math.max(road.Forward, road.Backward) < 1) return false;
                float tolerance = snap ? HighwayLanes.SnapMetres : .01f;
                bool snapped = node != Entity.Null || math.distance(hit.xz, (fromEnd ? axis.d : axis.a).xz) <= tolerance &&
                    HighwaySection.Degree(em, fromEnd ? road.Ends.m_End : road.Ends.m_Start) == 1;
                if (snapped)
                {
                    // An open one-way end implies its own direction.
                    if ((fromEnd != entry ? road.Forward : road.Backward) < 1) entry = !entry;
                }
                else
                {
                    bool forward = road.Forward > 0;
                    if (road.Forward > 0 && road.Backward > 0 &&
                        HighwayLanes.TryFromCurves(edge, hit, HighwaySection.Degree(em, road.Ends.m_Start) == 1,
                            HighwaySection.Degree(em, road.Ends.m_End) == 1, road.Snapshot, out var lanes, out _, true))
                        forward = !lanes.Reversed;
                    fromEnd = forward != entry;
                }
                t = fromEnd ? 1 : 0;
                float near = math.distance(hit.xz, (fromEnd ? axis.d : axis.a).xz);
                if (node == Entity.Null && (near > tolerance ||
                    HighwaySection.Degree(em, fromEnd ? road.Ends.m_End : road.Ends.m_Start) != 1))
                {
                    MathUtils.Distance(axis.xz, hit.xz, out t);
                    if (t <= 0 || t >= 1)
                    { message = "Choose a point along the route or an open end."; return false; }
                    interior = true;
                }
            }
            bool oneWay = road.Forward == 0 || road.Backward == 0;
            if (mode == WorkMode.Divide && oneWay && (road.Rail || road.Path)) return false;
            if (mode == WorkMode.Merge && !road.Path && !road.Rail && !oneWay) return false;
            if (node == Entity.Null)
            {
                node = fromEnd ? road.Ends.m_End : road.Ends.m_Start;
                if (stretch && HighwaySection.Degree(em, node) < 1) return false;
                if (move && !interior && HighwaySection.Degree(em, node) < 1) return false;
                if (!move && !stretch && !interior && HighwaySection.Degree(em, node) != 1)
                {
                    if (mode == WorkMode.Split) { message = "Choose a point away from this junction."; return false; }
                    node = fromEnd ? road.Ends.m_Start : road.Ends.m_End;
                    if (HighwaySection.Degree(em, node) != 1) return false;
                    fromEnd = !fromEnd;
                    t = fromEnd ? 1 : 0;
                }
            }
            HighwaySection second = null;
            if (move && !interior)
            {
                var edges = em.GetBuffer<ConnectedEdge>(node, true);
                // A junction moves only as a unit. Even a single fixed or
                // building-owned arm must keep its shared node in place.
                foreach (var adjacent in edges)
                {
                    if (adjacent.m_Edge == edge) continue;
                    var arm = HighwaySection.ReadHeight(em, adjacent.m_Edge);
                    if (arm == null)
                    {
                        message = "One of the connections at this junction can’t move. Pick a node along the approach.";
                        return false;
                    }
                    if (edges.Length == 2 && road.SameNetwork(arm)) second = arm;
                }
            }
            float3 position = interior ? MathUtils.Position(axis, t) : em.GetComponentData<Node>(node).m_Position;
            float2 direction = math.normalizesafe(MathUtils.Tangent(axis.xz, t)) * (fromEnd ? 1 : -1);
            if (math.lengthsq(direction) < .9f) return false;
            float side = math.dot(hit.xz - position.xz, MathUtils.Right(direction));
            // A lane on the busier side can straddle the prefab centre.
            // Use the picked carriageway's outside, not the cursor's sign.
            bool twoWayRamp = mode == WorkMode.Split && road.Forward > 0 && road.Backward > 0;
            bool onRight = twoWayRamp || math.abs(side) < 1 ? !leftHand : (side > 0) != entry;
            if (mode == WorkMode.Divide && oneWay)
            {
                // Look away from the picked end. At the upstream end
                // both new arms carry traffic back into the original.
                entry = (fromEnd ? road.Forward : road.Backward) == 0;
                onRight = false;
            }
            else if (mode == WorkMode.Divide)
            {
                // Use observed carriageway positions, including asymmetric
                // and reverse-built highways under either traffic convention.
                float sum = 0;
                foreach (var lane in road.Snapshot)
                    if (lane.Delta.y == t) sum += math.dot(lane.Curve.d.xz - position.xz, MathUtils.Right(direction));
                onRight = math.abs(sum) < .01f ? !leftHand : sum > 0;
            }
            pick = new HighwayPick { First = road, Second = second, Node = interior ? Entity.Null : node,
                FromEnd = fromEnd, Interior = interior, T = t, Position = position, Direction = direction,
                BoundaryDegree = stretch || move && !interior ? HighwaySection.Degree(em, node) : 0,
                Entry = entry, Out = fromEnd != entry ? road.Forward : road.Backward,
                In = fromEnd != entry ? road.Backward : road.Forward, Right = onRight };
            if (mode == WorkMode.Split && interior && math.abs(side) < 1)
                onRight = pick.Right = pick.OutsideOnBend ?? onRight;
            if (move && second != null)
            {
                if (pick.Far == pick.Other || pick.First.Id == pick.Second.Id)
                {
                    pick = null;
                    message = "Choose a join between two different approaches.";
                    return false;
                }
                pick.HoldFirst = HighwaySection.Degree(em, pick.Far) != 1;
                pick.HoldLast = HighwaySection.Degree(em, pick.Other) != 1;
            }
            message = stretch ? "Select this node" : road.Path && mode != WorkMode.Move ?
                mode == WorkMode.Split ? "Branch off this path" : "Select this path end" : mode == WorkMode.Merge ?
                road.Rail && !oneWay ? "Select this track end" :
                (pick.Out > 0 ? "Traffic enters the merge" : "Traffic leaves the merge") :
                move ? interior ? "Drag to adjust the curve or Ctrl-click to add a node." : "Drag to move. Shift-click to select or Shift-drag to slide." : mode == WorkMode.Divide ?
                oneWay ? (pick.Out == 1 ? "Shared lane" : $"{pick.Out} one-way lanes") :
                $"{pick.Out} outbound · {pick.In} inbound" : road.Rail ? entry ? "Join the main track" : "Branch off the main track" :
                $"{(entry ? "On-ramp" : "Off-ramp")} on the {(onRight ? "right" : "left")}";
            return true;
        }
    }
}
