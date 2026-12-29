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
        private const string PickHighway = "Pick a point on a road, track or path.";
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
        private HighwaySection section;
        internal Entity SectionType => section?.Type ?? Entity.Null;
        internal TrackTypes Track => section?.Track ?? TrackTypes.None;
        internal bool Rail => section?.Rail == true;
        internal bool Path => section?.Path == true;
        internal Entity JunctionNode { get; private set; }
        internal bool AtJunction => JunctionNode != Entity.Null;
        internal float3 JunctionPosition { get; private set; }
        internal bool RoundStub => stubOffsets != null;
        private float[] stubOffsets;
        private int junctionDegree;
        internal int Count => order.Count;
        internal int NearestLane { get; private set; }
        internal float Station { get; }
        internal bool Reversed => pieces[order[0]].Delta.x > pieces[order[0]].Delta.y;
        internal int Opposite { get; private set; }
        internal bool Along => Station > 0 && Station < 1;
        private HighwaySection trackDeparture;
        internal HighwaySection TrackApproach { get; private set; }
        internal bool CanChangeLanes => Along || Transition?.Continuous == true || trackDeparture != null;
        // At an ordinary node A is picked on the approach, B on the departure.
        internal HighwaySection Departure => trackDeparture ?? (Transition?.Exit == true ? Transition.Narrow : Transition?.Wide);

        // Keep the main road on the connector side unchanged. Either widen
        // the approach to a split or narrow the departure, and vice versa
        // at a merge. This is independent of the curve and prefab directions.
        internal static bool ChangeApproach(bool atA, int change) => atA ? change > 0 : change < 0;
        internal HighwaySection RoadArm(bool approach) =>
            !approach ? Departure : Transition?.Exit == true ? Transition.Wide : Transition?.Narrow;
        internal bool CurveBranch => TwoWayBranch || !Rail && !Path && (Along || AtJunction || Transition != null);
        internal bool TwoWayBranch => Opposite > 0 && (Along || AtJunction || Transition?.Continuous == true);
        internal Entity FreeNode(EntityManager em, bool outgoing)
        {
            bool end = outgoing != Reversed;
            if (Station != (end ? 1f : 0f)) return Entity.Null;
            var ends = em.GetComponentData<Game.Net.Edge>(Edge);
            var node = end ? ends.m_End : ends.m_Start;
            return FreeEnd(em, node) && em.HasComponent<Node>(node) ? node : Entity.Null;
        }
        internal Bezier4x3 Curve(int laneNumber) => pieces[order[laneNumber - 1]].Curve;

        // A pick on either edge selects the whole outer group. Interior
        // picks use the same proportional lane mapping as loop attachments.
        private int ConnectorLane(int lane, int lanes) =>
            Count == 1 ? 0 : (int)math.round((lane - 1f) * (lanes - 1) / (Count - 1));

        internal bool OpenOneWay => !Along && Transition == null && !AtJunction && Opposite == 0;
        internal bool DestinationEnd => OpenOneWay && (Station == 1) == Reversed;

        internal int? OpenGroup(int lane, HighwayCatalog.Entry connector, HighwayLanes other)
        {
            if (!OpenOneWay || Rail || Path || !connector.Road || connector.Back != 0 ||
                connector.Lanes < 2 || connector.Lanes > Count) return null;
            // At a width change both lanes of a two-lane approach are
            // part of the connection, whichever one the player clicked.
            if (Count == connector.Lanes && !(other.OpenOneWay && other.Count > Count)) return null;
            return lane - 1 - ConnectorLane(lane, connector.Lanes);
        }

        private static float LaneOffset(Bezier4x3 axis, float2 point, bool reversed)
        {
            MathUtils.Distance(axis.xz, point, out float t);
            var tangent = math.normalizesafe(MathUtils.Tangent(axis.xz, t)) * (reversed ? -1 : 1);
            return math.dot(point - MathUtils.Position(axis.xz, t), MathUtils.Right(tangent));
        }

        // Lane curves stop before the logical node. Carry the chosen lane's
        // lateral offset to the physical mouth, without shortening the road
        // by the length of that trim. A wider connector uses its matching
        // driving lane, which can be offset from its own geometric centre.
        internal float3 OpenMouth(Bezier4x3 axis, int lane, float[] connector, out float3 contact,
            bool reverseConnector = false)
        {
            float end = Station;
            var mouth = end == 0 ? axis.a : axis.d;
            var direction = math.normalizesafe(MathUtils.Tangent(axis.xz, end)) * (Reversed ? -1 : 1);
            var normal = MathUtils.Right(direction);
            float offset = RoundStub ? stubOffsets[order[lane - 1]] :
                LaneOffset(axis, MathUtils.Position(Curve(lane).xz, t), Reversed);
            if (RoundStub) mouth.y = JunctionPosition.y;
            contact = mouth;
            contact.xz += offset * normal;
            if (connector == null || connector.Length == 0) return contact;
            int index = ConnectorLane(lane, connector.Length);
            mouth.xz += (offset - (reverseConnector ? -1 : 1) * connector[index]) * normal;
            return mouth;
        }

        private static float JunctionDistance(HighwaySection arm, Entity node, float3 centre, float3 hit)
        {
            if (math.abs(hit.y - centre.y) > 6) return float.PositiveInfinity;
            float distance = math.distance(hit.xz, centre.xz);
            var axis = arm.Axis;
            float range = .3f * math.distance(axis.a.xz, axis.d.xz);
            if (arm.Rail || arm.Path) return distance > range ? float.PositiveInfinity : distance;
            // At a tight return the rounded pavement can extend well
            // beyond the node marker. Measure from its rim on that side,
            // but leave the middle of each short arm free to pick.
            bool end = arm.Ends.m_End == node;
            var delta = hit.xz - (end ? axis.d : axis.a).xz;
            var inward = math.normalizesafe(end ? axis.c.xz - axis.d.xz : axis.b.xz - axis.a.xz);
            float along = math.dot(delta, inward);
            if (along > range) return float.PositiveInfinity;
            float rim = math.max(along, math.length(delta) - arm.Width * .5f);
            return math.min(distance, math.max(0, rim));
        }

        // Measure to the end of the chosen lane. The game cuts the lane
        // curve back from a taper, so include the gap to the road mouth.
        internal float SnapDistance(float3 hit, bool outgoing)
        {
            if (AtJunction) return JunctionDistance(section, JunctionNode, JunctionPosition, hit);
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
            if (RoundStub)
            {
                var at = OpenMouth(section.Axis, laneNumber, null, out _);
                var tangent = math.normalizesafe(MathUtils.Tangent(section.Axis.xz, Station)) * (Reversed ? -1 : 1);
                return new LanePose(at.x, -at.z, at.y, tangent.x, -tangent.y);
            }
            Bezier4x3 curve = Curve(laneNumber);
            float3 p = MathUtils.Position(curve, t);
            if (AtJunction) p = JunctionPosition;
            float2 dir = math.normalize(MathUtils.Tangent(curve.xz, t));
            // Reflect plan Z to screen-down Y. Reflection also reverses signed curvature.
            return new LanePose(p.x, -p.z, p.y, dir.x, -dir.y, -MathUtils.Curvature(curve.xz, t),
                CurvatureRate(curve, t));
        }

        // Open ends keep their actual tangent. A new branch can turn at
        // the node, so Straight can always follow the chord there.
        internal LanePose JoinPose(LanePose p, LanePose other, bool start, bool curve, bool shared, bool reverse,
            double transition, double clearance = 0, double inset = 0, bool otherFixed = false, bool otherReverse = false)
        {
            if (!AtJunction && !shared && !((Path || Rail) && Along)) return p;
            var chord = new double2(other.X - p.X, other.Y - p.Y) * (start ? 1 : -1);
            if (math.lengthsq(chord) <= .0001) return p;
            var direction = math.normalize(chord);
            if (curve && (Path || Rail))
                direction = BranchHeading(p, other, start, direction, reverse, otherFixed, otherReverse,
                    math.length(chord) * transition, clearance, inset);
            else if (curve && shared)
            {
                var tangent = new double2(p.Tx, p.Ty);
                if (Opposite > 0)
                {
                    // Project the normal onto the host to bow both ends in
                    // the same direction regardless of edge storage order.
                    var normal = new double2(-direction.y, direction.x);
                    double side = math.dot(tangent, normal) * (start ? 1 : -1);
                    tangent *= reverse ? -side : side;
                }
                direction = math.normalize(2 * direction + tangent);
            }
            return new LanePose(p.X, p.Y, p.Z, direction.x, direction.y);
        }

        private double2 BranchHeading(LanePose p, LanePose other, bool start, double2 direction,
            bool reverse, bool otherFixed, bool otherReverse, double lead, double clearance, double inset)
        {
            var tangent = math.normalize(new double2(p.Tx, p.Ty));
            var target = math.normalize(new double2(other.Tx, other.Ty));
            var normal = new double2(-direction.y, direction.x);
            double alignment = math.dot(tangent, target);
            bool parallel = math.abs(alignment) >= math.cos(math.radians(5.0));
            bool returning = alignment < 0;
            if (parallel && Opposite > 0)
            {
                // Use the same axis at both picks. A pair across the gap
                // makes a U, a staggered pair makes a crossover. Flipping
                // either end exchanges these shapes, flipping both mirrors it.
                var axis = math.normalize(tangent + math.sign(alignment) * target);
                double along = math.dot(axis, direction);
                double across = math.dot(axis, normal);
                bool acrossGap = math.abs(across) > math.abs(along);
                double facing = otherFixed ? math.sign(alignment) * (acrossGap ? -1 : 1) :
                    math.sign(acrossGap ? (start ? across : -across) : along);
                tangent *= reverse ? -facing : facing;
                returning = acrossGap ^ reverse ^ (!otherFixed && otherReverse);
            }
            else if (!parallel && Opposite > 0)
            {
                double side = math.dot(tangent, normal) * (start ? 1 : -1);
                double along = math.dot(tangent, direction);
                if (Rail) side = math.sign(math.abs(along) > .001 ? along : side);
                tangent *= reverse ? -side : side;
            }

            // At a through junction the new branch must fan out a little.
            // Leave the tangents opposed enough for the return-curve solver
            // even with 5° of skew. A long approach needs a shallower angle
            // so the straight part of the return stays inside the gap.
            double forward = math.dot(tangent, direction);
            double bearing = math.atan2(tangent.x * direction.y - tangent.y * direction.x, forward);
            double2 Turn(double angle)
            {
                double turn = math.clamp(bearing, -angle, angle);
                return math.cos(turn) * tangent + math.sin(turn) * new double2(-tangent.y, tangent.x);
            }
            if (parallel && (returning || math.abs(forward) <= .1))
            {
                double opening = math.acos(math.min(1, math.abs(forward)));
                return Turn(math.min(math.radians(12.0), opening * .5));
            }

            if (Rail && forward >= -.001)
            {
                // Aim to clear both track beds before the first spiral
                // boundary. The native node cut reaches back into that span.
                if (clearance == 0)
                {
                    double radius = math.max(4, section.Width * .5);
                    clearance = section.Width * .5 + radius + .1;
                    inset = radius * .5;
                }
                double run = math.max(.01, math.min(NativeFit.MaxLength, lead) - inset);
                double divergence = math.asin(math.min(.5, clearance / run));
                return Turn(math.min(math.abs(bearing) * 2 / 3, divergence));
            }
            // A flipped branch can face away from the target.
            return math.normalize((Rail ? .25 - forward : 2) * direction + tangent);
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
            if ((snap || node) && outgoing.HasValue && TryConnectNode(em, edge, hit, outgoing.Value, leftHand, out road))
            {
                error = "";
                return true;
            }
            if (!em.HasComponent<Game.Net.Edge>(edge))
            {
                if (!FreeEnd(em, edge)) return false;
                edge = em.GetBuffer<ConnectedEdge>(edge, true)[0].m_Edge;
            }

            if (outgoing.HasValue && (!em.HasComponent<Road>(edge) || Pathway.IsEdge(em, edge)))
                return TryAxisPoint(em, edge, hit, outgoing.Value, snap || node, out road, out error);
            var lanes = new List<Piece>();
            if (!ReadLanes(em, edge, lanes, null)) return false;
            var ends = em.GetComponentData<Game.Net.Edge>(edge);
            return TryFromCurves(edge, hit, (snap || node) && FreeEnd(em, ends.m_Start), (snap || node) && FreeEnd(em, ends.m_End),
                lanes, out road, out error, outgoing);
        }

        private static bool TryAxisPoint(EntityManager em, Entity edge, float3 hit, bool outgoing, bool snap,
            out HighwayLanes result, out string error)
        {
            result = null;
            error = PickHighway;
            var section = HighwaySection.Read(em, edge, true);
            if (section == null || !section.Rail && !section.Path) return false;
            var axis = section.Axis;
            bool end = math.distancesq(hit.xz, axis.d.xz) < math.distancesq(hit.xz, axis.a.xz);
            float3 mouth = end ? axis.d : axis.a;
            var node = end ? section.Ends.m_End : section.Ends.m_Start;
            float radius = snap ? math.max(SnapMetres, section.Width * .5f) : 1;
            radius = math.min(radius, math.distance(axis.a.xz, axis.d.xz) * .3f);
            if (HighwaySection.Degree(em, node) == 1 && math.distance(mouth.xz, hit.xz) <= radius)
                return TryOpenEnd(section, end, outgoing, out result, out error);
            error = section.Path ? "Pick a point on the path." : "Pick a point on the track.";
            if (MathUtils.Distance(axis.xz, hit.xz, out float t) > math.max(3, section.Width * .5f) || t <= 0 || t >= 1)
                return false;
            result = BranchPoint(section, t);
            error = "";
            return true;
        }

        // Keep the actual node and the chosen approach separate. The new
        // branch attaches to the node, without cutting or sliding any arm.
        internal static bool AtNode(HighwaySection section, Entity node, float3 position, int degree,
            bool outgoing, out HighwayLanes result, bool continuedEnd = false)
        {
            bool end = section.Ends.m_End == node;
            result = null;
            if (degree < (continuedEnd ? 1 : 2) || !end && section.Ends.m_Start != node) return false;
            // A one-way road can face away from a new connection. Its real
            // lane end is still a valid anchor, just as at an open end.
            if (section.Rail || section.Path)
            {
                if (!TryEnd(section, end, outgoing, out result, out _)) return false;
            }
            else if (!TryOpenEnd(section, end, outgoing, out result, out _)) return false;
            result.JunctionNode = node;
            result.JunctionPosition = position;
            result.junctionDegree = degree;
            return true;
        }

        // A return ramp and the main road can both leave a node on the same
        // side after bulldozing its continuation. Extend the wider arm along
        // its own centreline, even if the shared node has been recentered.
        internal static bool TryRoundStub(Entity node, float3 position, HighwaySection a, HighwaySection b,
            float3 hit, bool outgoing, out HighwayLanes result)
        {
            result = null;
            float2 Away(HighwaySection road) => road.Ends.m_Start == node ?
                road.Axis.b.xz - road.Axis.a.xz : road.Axis.c.xz - road.Axis.d.xz;
            if (a.Rail || b.Rail || a.Path || b.Path || math.dot(Away(a), Away(b)) <= 0) return false;
            var main = a.Width == b.Width ?
                (math.min(a.Forward, a.Backward) >= math.min(b.Forward, b.Backward) ? a : b) :
                (a.Width > b.Width ? a : b);
            if (!AtNode(main, node, position, 2, outgoing, out result)) return false;
            var stub = result;
            var offsets = stub.stubOffsets = new float[main.Snapshot.Count];
            foreach (int index in stub.order)
            {
                var lane = main.Snapshot[index].Curve;
                offsets[index] = LaneOffset(main.Axis, stub.t == 1 ? lane.d.xz : lane.a.xz, stub.Reversed);
            }
            stub.order.Sort((i, j) => offsets[i].CompareTo(offsets[j]));
            stub.NearestLane = stub.StubLane(hit);
            return true;
        }

        internal HighwayLanes DragStub(float3 hit)
        {
            int lane = StubLane(hit);
            if (lane == NearestLane) return this;
            var moved = (HighwayLanes)MemberwiseClone();
            moved.NearestLane = lane;
            return moved;
        }

        private int StubLane(float3 hit)
        {
            var axis = section.Axis;
            var normal = MathUtils.Right(math.normalizesafe(MathUtils.Tangent(axis.xz, Station))) * (Reversed ? -1 : 1);
            float across = math.dot(hit.xz - MathUtils.Position(axis.xz, Station), normal);
            int nearest = 0;
            for (int i = 1; i < Count; ++i)
                if (math.abs(stubOffsets[order[i]] - across) < math.abs(stubOffsets[order[nearest]] - across)) nearest = i;
            return nearest + 1;
        }

        internal static bool TryConnectNode(EntityManager em, Entity target, float3 hit, bool outgoing, bool leftHand,
            out HighwayLanes result)
        {
            // Preserve lane maths at a normal taper. Removing one arm of a
            // junction can leave two roads that aren't a through pair, e.g.
            // a one-way ramp turning back alongside a two-way highway.
            if (TrySnapTransition(em, target, hit, outgoing, leftHand, out result, includeStub: true)) return true;
            bool direct = em.HasComponent<Node>(target);
            var node = target;
            if (!direct && !HighwaySection.TryNearestEnd(em, target, hit, out node, out _, out _)) return false;
            int degree = HighwaySection.Degree(em, node);
            if (degree < 2) return false;
            var position = em.GetComponentData<Node>(node).m_Position;
            if (!direct)
            {
                // Test the surface under the pointer before reading every
                // lane in the junction, including the other side of a bend.
                var surface = HighwaySection.ReadHeight(em, target);
                if (surface == null || JunctionDistance(surface, node, position, hit) > SnapMetres) return false;
            }
            float best = float.PositiveInfinity;
            bool bestFacing = false;
            HighwaySection first = null, second = null;
            foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
            {
                var section = HighwaySection.Read(em, link.m_Edge, true);
                if (degree == 2 && section?.Rail == true)
                {
                    if (first == null) first = section;
                    else second = section;
                }
                if (section == null || !AtNode(section, node, position, degree, outgoing, out var candidate)) continue;
                float distance = link.m_Edge == target ? -1 : MathUtils.Distance(section.Axis.xz, hit.xz, out _);
                // At the exact centre several arms may tie. Prefer a lane
                // facing the requested way without ruling the others out.
                bool facing = (candidate.Station == 1) == (outgoing != candidate.Reversed);
                if (distance > best || distance == best && (bestFacing || !facing)) continue;
                result = candidate;
                best = distance;
                bestFacing = facing;
            }
            if (second != null) result?.SetTrackDeparture(outgoing, result.section == first ? second : first);
            return result != null;
        }

        internal void SetTrackDeparture(bool outgoing, HighwaySection other)
        {
            if (Rail && junctionDegree == 2 && other.Track == Track)
            {
                trackDeparture = outgoing ? other : section;
                TrackApproach = outgoing ? section : other;
            }
        }

        // On a two-way track, Split narrows the arm beside the new branch.
        // Combine widens the common stem opposite it. The connector heading
        // points into B, so its branch projects backwards there.
        internal bool ChangeTrackApproach(LanePose host, LanePose heading, bool outgoing, int change)
        {
            if (Opposite == 0 || change == 0) return false;
            double along = (outgoing ? 1 : -1) * (host.Tx * heading.Tx + host.Ty * heading.Ty);
            return change > 0 ? along > 0 : along < 0;
        }

        internal static bool TryOpenEnd(HighwaySection section, bool end, bool outgoing, out HighwayLanes result, out string error)
        {
            if (section.Forward == 0 || section.Backward == 0) outgoing = end == (section.Forward > 0);
            return TryEnd(section, end, outgoing, out result, out error);
        }

        internal static bool TryEnd(HighwaySection section, bool end, bool outgoing, out HighwayLanes result, out string error)
        {
            result = null;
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
            result = new HighwayLanes(section.Id, section.Snapshot, indices, indices[0], outgoing ? 1 : 0)
            {
                section = section, Opposite = outgoing == end ? section.Backward : section.Forward
            };
            error = "";
            return true;
        }

        internal static HighwayLanes BranchPoint(HighwaySection host, float t)
        {
            // Track lane curves are trimmed at both ends. Use the full
            // centreline parameter for the cut, as for a path.
            bool reverse = host.Forward == 0;
            var piece = reverse ? new Piece(MathUtils.Invert(host.Axis), new float2(1, 0)) :
                new Piece(host.Axis, new float2(0, 1));
            return new HighwayLanes(host.Id, new[] { piece }, new List<int> { 0 }, 0, reverse ? 1 - t : t)
                { section = host, Opposite = reverse ? 0 : host.Backward };
        }

        internal bool IsCurrent(EntityManager em) => Transition != null ? Transition.Current(em) :
            section != null ? section.Current(em) && (trackDeparture == null ||
                (trackDeparture == section ? TrackApproach : trackDeparture).Current(em)) && (!AtJunction ||
                HighwaySection.Degree(em, JunctionNode) == junctionDegree &&
                em.GetComponentData<Node>(JunctionNode).m_Position.Equals(JunctionPosition)) :
            ReadLanes(em, Edge, null, pieces);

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
                // An auxiliary lane may already have been deleted when the
                // game refreshes the buffer. Revalidate every selected lane
                // by identity, geometry and count against the live snapshot.
                if (!rail && !Live(em, lane)) continue;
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
