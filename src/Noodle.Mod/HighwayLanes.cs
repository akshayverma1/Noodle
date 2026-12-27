using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;
using NetCurve = Game.Net.Curve;

namespace Noodle.Mod
{
    /// <summary>A directed cross-section of a road, numbered from the driver's left.</summary>
    internal sealed partial class HighwayLanes
    {
        internal const float SnapMetres = 8f;
        private const string PickHighway = "Pick a road lane or an open track end.";
        private const string LaneDrop = "Lanes change along this edge. Pick a uniform section.";

        // LaneSystem creates one directed cubic per lane, or two cubics meeting at
        // edge t = 0.5. It reverses both the curve and the interval for inverted lanes.
        internal readonly struct Piece
        {
            internal readonly Bezier4x3 Curve;
            internal readonly float2 Delta;
            internal readonly Entity Entity;

            internal Piece(Bezier4x3 curve, float2 delta, Entity entity = default)
            {
                Curve = curve;
                Delta = delta;
                Entity = entity;
            }
        }

        private readonly IReadOnlyList<Piece> pieces;
        private readonly List<int> order;
        private readonly float t;

        internal Entity Edge { get; }
        private HighwaySection track;
        internal TrackTypes Track => track?.Track ?? TrackTypes.None;
        internal bool Rail => track != null;
        internal int Count => order.Count;
        internal int NearestLane { get; }
        internal float Station { get; }
        internal bool Reversed => pieces[order[0]].Delta.x > pieces[order[0]].Delta.y;
        internal int Opposite { get; private set; }
        internal bool Along => Station > 0 && Station < 1;
        internal Entity FreeNode(EntityManager em, bool outgoing)
        {
            bool end = outgoing != Reversed;
            if (Station != (end ? 1f : 0f)) return Entity.Null;
            var ends = em.GetComponentData<Game.Net.Edge>(Edge);
            var node = end ? ends.m_End : ends.m_Start;
            return FreeEnd(em, node) && em.HasComponent<Node>(node) ? node : Entity.Null;
        }
        internal Bezier4x3 Curve(int laneNumber) => pieces[order[laneNumber - 1]].Curve;

        // Lane curves stop before the logical node. Carry the chosen lane's
        // lateral offset to the physical mouth, without shortening the road
        // by the length of that trim. A wider connector uses its matching
        // driving lane, which can be offset from its own geometric centre.
        internal float3 LoopMouth(Bezier4x3 axis, int lane, float[] connector, out float3 contact)
        {
            float end = Station;
            var mouth = end == 0 ? axis.a : axis.d;
            var direction = math.normalizesafe(MathUtils.Tangent(axis.xz, end)) * (Reversed ? -1 : 1);
            var normal = MathUtils.Right(direction);
            var selected = Pose(lane);
            var point = new float2((float)selected.X, -(float)selected.Y);
            MathUtils.Distance(axis.xz, point, out float t);
            var right = MathUtils.Right(math.normalizesafe(MathUtils.Tangent(axis.xz, t))) * (Reversed ? -1 : 1);
            float offset = math.dot(point - MathUtils.Position(axis.xz, t), right);
            contact = mouth;
            contact.xz += offset * normal;
            int index = Count == 1 ? 0 : (int)math.round((lane - 1f) * (connector.Length - 1) / (Count - 1));
            mouth.xz += (offset - connector[index]) * normal;
            return mouth;
        }

        // Measure to the end of the chosen lane. The game cuts the lane
        // curve back from a taper, so include the gap to the road mouth.
        internal float SnapDistance(float3 hit, bool outgoing)
        {
            var curve = Curve(NearestLane);
            var point = outgoing ? curve.d : curve.a;
            if (Transition != null)
            {
                var mouth = Transition.Mouth;
                mouth.xz += MathUtils.Right(Transition.Forward) * Transition.Offsets[NearestLane - 1];
                var delta = mouth.xz - point.xz;
                float t = math.dot(hit.xz - point.xz, delta) / math.max(.0001f, math.lengthsq(delta));
                point = math.lerp(point, mouth, math.saturate(t));
            }
            return math.abs(hit.y - point.y) > 6 ? float.PositiveInfinity : math.distance(hit.xz, point.xz);
        }

        private HighwayLanes(Entity edge, IReadOnlyList<Piece> pieces, List<int> order, int nearest, float t)
        {
            Edge = edge;
            this.pieces = pieces;
            this.order = order;
            this.t = t;
            NearestLane = order.IndexOf(nearest) + 1;
            float2 delta = pieces[nearest].Delta;
            Station = math.lerp(delta.x, delta.y, t);
        }

        internal LanePose Pose(int laneNumber)
        {
            if (Transition != null) return Transition.Pose(laneNumber);
            Bezier4x3 curve = Curve(laneNumber);
            float3 p = MathUtils.Position(curve, t);
            float2 dir = math.normalize(MathUtils.Tangent(curve.xz, t));
            // Reflect plan Z to screen-down Y. Reflection also reverses signed curvature.
            return new LanePose(p.x, -p.z, p.y, dir.x, -dir.y, -MathUtils.Curvature(curve.xz, t),
                CurvatureRate(curve, t));
        }

        // Signed d(curvature)/d(distance). Reversing traversal reverses
        // both curvature and distance. Reflecting the plan flips the sign.
        internal static double CurvatureRate(Bezier4x3 curve, float t)
        {
            double2 a = curve.a.xz, b = curve.b.xz, c = curve.c.xz, d = curve.d.xz;
            double u = 1 - (double)t;
            double2 v = 3 * (u * u * (b - a) + 2 * u * t * (c - b) + (double)t * t * (d - c));
            double2 acc = 6 * (u * (c - 2 * b + a) + t * (d - 2 * c + b));
            double2 jerk = 6 * (d - 3 * c + 3 * b - a);
            double speed2 = math.lengthsq(v);
            if (speed2 < 1e-10) return 0;
            return ((v.y * jerk.x - v.x * jerk.y) - 3 * (v.y * acc.x - v.x * acc.y) *
                math.dot(v, acc) / speed2) / (speed2 * speed2);
        }

        internal double Runway(int lane, bool upstream)
        {
            if (Transition != null) return 0;
            var c = Curve(lane);
            if (!Straight(c)) return 0;
            return math.max(0, math.distance(MathUtils.Position(c, t).xz, (upstream ? c.a : c.d).xz) - .1f);
        }

        internal static bool Straight(Bezier4x3 c)
        {
            var direction = math.normalizesafe(c.d.xz - c.a.xz);
            var right = MathUtils.Right(direction);
            return math.lengthsq(direction) > .99f && math.abs(math.dot(right, c.b.xz - c.a.xz)) < .01f &&
                math.abs(math.dot(right, c.c.xz - c.d.xz)) < .01f &&
                math.dot(direction, c.b.xz - c.a.xz) > 0 && math.dot(direction, c.d.xz - c.c.xz) > 0;
        }

        private static bool Live(EntityManager em, Entity e) =>
            em.Exists(e) && !em.HasComponent<Deleted>(e) && !em.HasComponent<Temp>(e);

        private static bool FreeEnd(EntityManager em, Entity node) =>
            Live(em, node) && em.HasBuffer<ConnectedEdge>(node)
            && em.GetBuffer<ConnectedEdge>(node, true).Length == 1;

        internal static bool TryPick(EntityManager em, Entity edge, float3 hit,
            out HighwayLanes road, out string error, bool? outgoing = null, bool leftHand = false, bool snap = true)
        {
            road = null;
            error = PickHighway;
            if (!Live(em, edge) || !math.all(math.isfinite(hit))) return false;
            bool node = em.HasComponent<Node>(edge);
            if ((snap || node) && outgoing.HasValue && TrySnapTransition(em, edge, hit, outgoing.Value, leftHand, out road))
            {
                error = "";
                return true;
            }
            if (!em.HasComponent<Game.Net.Edge>(edge))
            {
                if (!FreeEnd(em, edge)) return false;
                edge = em.GetBuffer<ConnectedEdge>(edge, true)[0].m_Edge;
            }

            if (outgoing.HasValue && !em.HasComponent<Road>(edge))
                return TryTrackEnd(em, edge, hit, outgoing.Value, snap || node, out road, out error);
            var lanes = new List<Piece>();
            if (!ReadLanes(em, edge, lanes, null)) return false;
            var ends = em.GetComponentData<Game.Net.Edge>(edge);
            return TryFromCurves(edge, hit, (snap || node) && FreeEnd(em, ends.m_Start), (snap || node) && FreeEnd(em, ends.m_End),
                lanes, out road, out error, outgoing);
        }

        // A track end is a complete cross-section. Never split a rail
        // segment as if it were a road ramp, or use a nearby switch.
        private static bool TryTrackEnd(EntityManager em, Entity edge, float3 hit, bool outgoing, bool snap,
            out HighwayLanes result, out string error)
        {
            result = null;
            error = "Pick an open track end away from stations, switches and crossings.";
            var section = HighwaySection.Read(em, edge, true);
            if (section?.Rail != true) return false;
            var axis = section.Axis;
            bool end = math.distancesq(hit.xz, axis.d.xz) < math.distancesq(hit.xz, axis.a.xz);
            float3 mouth = end ? axis.d : axis.a;
            var node = end ? section.Ends.m_End : section.Ends.m_Start;
            if (HighwaySection.Degree(em, node) != 1 ||
                math.distance(mouth.xz, hit.xz) > (snap ? math.max(SnapMetres, section.Width * .5f) : 1)) return false;
            var indices = new List<int>();
            for (int i = 0; i < section.Snapshot.Count; ++i)
            {
                var delta = section.Snapshot[i].Delta;
                if ((outgoing ? delta.y : delta.x) == (end ? 1 : 0)) indices.Add(i);
            }
            if (indices.Count == 0)
            {
                error = outgoing ? "Pick the end that traffic travels towards." : "Pick the end that traffic travels away from.";
                return false;
            }
            result = new HighwayLanes(edge, section.Snapshot, indices, indices[0], outgoing ? 1 : 0)
            {
                track = section, Opposite = outgoing == end ? section.Backward : section.Forward
            };
            error = "";
            return true;
        }

        internal bool IsCurrent(EntityManager em) => Rail ? track.Current(em) :
            Transition != null ? Transition.Current(em) : ReadLanes(em, Edge, null, pieces);

        // The catalog, existing lane snapshots and temporary preview links
        // must agree about the prefab. Each has its own entity checks.
        internal static bool AllowsPersonalCars(Game.Prefabs.CarLaneData data) =>
            (data.m_RoadTypes & RoadTypes.Car) != 0 &&
            (data.m_RestrictedCarTypes & Game.Vehicles.CarTypes.PersonalCar) == 0;

        // On recheck, compare the snapshot in place. A regenerated lane must never silently
        // replace the user's selection, even when the number of lanes is unchanged.
        internal static bool ReadLanes(EntityManager em, Entity edge, List<Piece> collect,
            IReadOnlyList<Piece> expected, bool rail = false)
        {
            if (!Live(em, edge) || !em.HasComponent<Game.Net.Edge>(edge) ||
                (!rail && !em.HasComponent<Road>(edge)) || !em.HasBuffer<SubLane>(edge)) return false;

            int count = 0;
            bool Record(Piece p)
            {
                if (expected != null && (count >= expected.Count || p.Entity != expected[count].Entity ||
                    !p.Curve.Equals(expected[count].Curve) || !p.Delta.Equals(expected[count].Delta))) return false;
                collect?.Add(p);
                ++count;
                return true;
            }
            foreach (var sub in em.GetBuffer<SubLane>(edge, true))
            {
                var lane = sub.m_SubLane;
                // Road picks reject any stale child. Tracks only inspect physical track lanes.
                if (!rail && !Live(em, lane)) return false;
                if (!em.HasComponent<EdgeLane>(lane) || em.HasComponent<MasterLane>(lane) ||
                    em.HasComponent<SecondaryLane>(lane)) continue;
                bool shared = false;
                if (rail)
                {
                    if (!em.HasComponent<TrackLane>(lane)) continue;
                    if (!Live(em, lane) || !em.HasComponent<NetCurve>(lane)) return false;
                    var flags = em.GetComponentData<TrackLane>(lane).m_Flags;
                    if ((flags & (TrackLaneFlags.Station | TrackLaneFlags.Switch | TrackLaneFlags.LevelCrossing)) != 0)
                        return false;
                    shared = (flags & TrackLaneFlags.Twoway) != 0;
                }
                else
                {
                    if (!em.HasComponent<CarLane>(lane)) continue;
                    var flags = em.GetComponentData<CarLane>(lane).m_Flags;
                    if ((flags & CarLaneFlags.SideConnection) != 0) continue;
                    if (!em.HasComponent<Game.Prefabs.PrefabRef>(lane)) return false;
                    var prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(lane).m_Prefab;
                    if (!em.Exists(prefab) || !em.HasComponent<Game.Prefabs.CarLaneData>(prefab)) return false;
                    if ((flags & (CarLaneFlags.PublicOnly | CarLaneFlags.Forbidden)) != 0 ||
                        !AllowsPersonalCars(em.GetComponentData<Game.Prefabs.CarLaneData>(prefab))) continue;
                    if ((flags & (CarLaneFlags.Twoway | CarLaneFlags.Runway)) != 0 ||
                        !em.HasComponent<NetCurve>(lane)) return false;
                }

                var curve = em.GetComponentData<NetCurve>(lane).m_Bezier;
                var delta = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                if (!Record(new Piece(curve, delta, lane))) return false;
                if (shared && !Record(new Piece(MathUtils.Invert(curve), delta.yx, lane))) return false;
            }
            return count > 0 && (expected == null || count == expected.Count);
        }

        internal static bool TryFromCurves(Entity edge, float3 hit, bool freeStart, bool freeEnd,
            IReadOnlyList<Piece> pieces, out HighwayLanes road, out string error, bool? outgoing = null)
        {
            road = null;
            error = PickHighway;
            if (pieces.Count == 0 || !math.all(math.isfinite(hit))) return false;
            float closest = float.MaxValue, t = 0f;
            int nearest = -1;
            int forward = 0, backward = 0;
            float endDistance = float.MaxValue, endT = 0;
            int endLane = -1;
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece piece = pieces[i];
                float2 d = piece.Delta;
                bool inverted = d.y < d.x;
                if (inverted) d = d.yx;
                if (!(d.x == 0 && (d.y == 0.5f || d.y == 1) || d.x == 0.5f && d.y == 1))
                {
                    error = LaneDrop;
                    return false;
                }

                if (d.x == 0) { if (inverted) ++backward; else ++forward; }
                float distance = MathUtils.Distance(piece.Curve.xz, hit.xz, out float local);
                if (outgoing.HasValue)
                {
                    float at = outgoing.Value ? piece.Delta.y : piece.Delta.x;
                    var end = outgoing.Value ? piece.Curve.d.xz : piece.Curve.a.xz;
                    float gap = math.distance(end, hit.xz);
                    if ((at == 0 && freeStart || at == 1 && freeEnd) && gap < endDistance)
                    { endDistance = gap; endLane = i; endT = outgoing.Value ? 1 : 0; }
                }
                if (distance < closest)
                {
                    closest = distance;
                    nearest = i;
                    t = local;
                }
            }
            if (nearest < 0) return false;

            if (endLane >= 0 && endDistance <= SnapMetres && forward > 0 && backward > 0)
            { nearest = endLane; t = endT; }
            Piece pick = pieces[nearest];
            bool reverse = pick.Delta.y < pick.Delta.x;
            float2 position = MathUtils.Position(pick.Curve.xz, t);
            float toStart = math.distance(position, pick.Curve.a.xz);
            float toEnd = math.distance(position, pick.Curve.d.xz);
            if (toStart <= SnapMetres && toStart < toEnd && pick.Delta.x != 0.5f && (reverse ? freeEnd : freeStart))
                t = 0f;
            else if (toEnd <= SnapMetres && toEnd <= toStart && pick.Delta.y != 0.5f && (reverse ? freeStart : freeEnd))
                t = 1f;

            // All lanes share the picked piece's local t. Sorting in the actual travel
            // direction works on either traffic side and for reverse-built highways.
            var order = new List<int>();
            float2 tangent = MathUtils.Tangent(pick.Curve.xz, t);
            float2 right = MathUtils.Right(math.normalizesafe(tangent));
            float Offset(int i) => math.dot(MathUtils.Position(pieces[i].Curve.xz, t) - position, right);
            error = LaneDrop;
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece piece = pieces[i];
                if (!piece.Delta.Equals(pick.Delta)) continue;
                if (!(math.dot(tangent, MathUtils.Tangent(piece.Curve.xz, t)) > 0)
                    || !math.all(math.isfinite(MathUtils.Position(piece.Curve, t)))
                    || !math.isfinite(MathUtils.Curvature(piece.Curve.xz, t))) return false;
                order.Add(i);
            }
            bool split = pick.Delta.x == 0.5f || pick.Delta.y == 0.5f;
            int directed = 0;
            foreach (var piece in pieces)
                if ((piece.Delta.y < piece.Delta.x) == reverse) ++directed;
            if (directed != order.Count * (split ? 2 : 1) || !ContinuousHalves(pieces)) return false;
            order.Sort((a, b) => Offset(a).CompareTo(Offset(b)));
            for (int i = 1; i < order.Count; i++)
                if (Offset(order[i]) - Offset(order[i - 1]) < 0.1f) return false;

            road = new HighwayLanes(edge, pieces, order, nearest, t) { Opposite = reverse ? forward : backward };
            error = string.Empty;
            return true;
        }

        // Every half must meet exactly one counterpart. Equal counts alone can hide
        // a merge and a new lane starting at the same station.
        private static bool ContinuousHalves(IReadOnlyList<Piece> pieces)
        {
            foreach (Piece lane in pieces)
            {
                if (lane.Delta.x != .5f && lane.Delta.y != .5f) continue;
                bool upstream = lane.Delta.x == 0.5f;
                int matches = 0;
                foreach (Piece other in pieces)
                {
                    if ((lane.Delta.x < lane.Delta.y) != (other.Delta.x < other.Delta.y)) continue;
                    if (upstream ? other.Delta.y != 0.5f : other.Delta.x != 0.5f) continue;
                    float3 gap = upstream ? lane.Curve.a - other.Curve.d : lane.Curve.d - other.Curve.a;
                    if (math.lengthsq(gap) < 0.01f) ++matches;
                }
                if (matches != 1) return false;
            }
            return true;
        }
    }
}
