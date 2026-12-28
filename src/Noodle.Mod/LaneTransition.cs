using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // The existing node, both physical roads and the car lanes are one
    // selection. The logical node can be offset from either road mouth.
    internal sealed class LaneTransition
    {
        // Wide is the selected approach at A or departure at B. In Ramp
        // it always has the extra lanes. In Connect it can be either side.
        internal HighwaySection Wide, Narrow;
        internal Entity Node;
        internal float3 Position, Mouth;
        internal float2 Forward;
        internal bool Exit;
        internal int Through, ReturnThrough;
        internal bool ReturnChanges;
        internal float[] Offsets, NarrowOffsets;

        internal bool Continuous => Through == Offsets.Length && !ReturnChanges;
        internal bool Shared => Through >= Offsets.Length;
        internal bool SharedTaper => Through > Offsets.Length;
        internal bool NarrowEnd => Narrow.Ends.m_End == Node;
        internal Entity Far => NarrowEnd ? Narrow.Ends.m_Start : Narrow.Ends.m_End;

        // A centred 3-to-2 taper displaces both surviving lanes by half
        // a lane. Align their outside lane (opposite the ramp), allowing
        // for any existing shift and for non-standard shoulders. Measure
        // at the real mouths, not at the recentered logical junction.
        internal float Correction(bool right)
        {
            if (Shared || ReturnChanges) return 0;
            var axis = Narrow.Axis;
            var other = NarrowEnd ? axis.d : axis.a;
            var tangent = math.normalizesafe(NarrowEnd ? axis.d.xz - axis.c.xz : axis.b.xz - axis.a.xz)
                * (NarrowEnd == Exit ? -1 : 1);
            var normal = MathUtils.Right(Forward);
            float wide = right ? Offsets[0] : Offsets[Offsets.Length - 1];
            float narrow = right ? NarrowOffsets[0] : NarrowOffsets[NarrowOffsets.Length - 1];
            float shift = wide - math.dot(other.xz - Mouth.xz + MathUtils.Right(tangent) * narrow, normal);
            return math.abs(shift) < .01f ? 0 : shift;
        }

        internal NetCourse Aligned(float shift, bool holdFar, float3 farNode)
        {
            // A connected node has its own logical position. Holding it
            // must not bend the pavement back towards the old centreline.
            var c = RoadPlan.OffsetAxis(Narrow.Axis, NarrowEnd == Exit ? -shift : shift);
            var course = RoadPlan.Course(c, Narrow.Ends.m_Start, Narrow.Ends.m_End, 0, 1);
            if (NarrowEnd) course.m_EndPosition.m_Position = Position;
            else course.m_StartPosition.m_Position = Position;
            if (holdFar)
            {
                if (NarrowEnd) course.m_StartPosition.m_Position = farNode;
                else course.m_EndPosition.m_Position = farNode;
            }
            return course;
        }

        internal bool Current(EntityManager em) => HighwaySection.Degree(em, Node) == 2 &&
            em.GetComponentData<Node>(Node).m_Position.Equals(Position) && Wide.Current(em) && Narrow.Current(em);

        internal LanePose Pose(int lane)
        {
            float2 at = Mouth.xz + MathUtils.Right(Forward) * Offsets[lane - 1];
            return new LanePose(at.x, -at.y, Mouth.y, Forward.x, -Forward.y);
        }
    }

    internal sealed partial class HighwayLanes
    {
        internal LaneTransition Transition { get; private set; }
        internal int ChangedLanes => Transition == null || Transition.Shared ? 0 : Count - Transition.Through;
        internal Entity Attachment(EntityManager em, bool outgoing) => AtJunction ? JunctionNode : Transition != null && Transition.Exit == outgoing
            ? Transition.Node : FreeNode(em, outgoing);

        // Follow a drag through ordinary nodes on this road. Walking the
        // graph avoids jumping to an unrelated carriageway or overpass.
        // Only step to a closer neighbour, so reversing direction works
        // immediately and even fast movements can cross several sections.
        internal bool TrySlide(EntityManager em, float3 hit, bool exit, bool leftHand, bool snap,
            out HighwayLanes result)
        {
            result = null;
            if (!math.all(math.isfinite(hit)) || !em.HasComponent<Curve>(Edge)) return false;
            // A sideways drag at a rounded end moves across its lanes.
            // Only walk onto another section once we leave the mouth.
            if (RoundStub && SnapDistance(hit, exit) <= SnapMetres)
            {
                result = DragStub(hit);
                return true;
            }
            Entity edge = Edge;
            float Distance(Entity id) => MathUtils.Distance(em.GetComponentData<Curve>(id).m_Bezier.xz, hit.xz, out _);
            float best = Distance(edge);
            for (int i = 0; i < NativeFit.MaxSegments; ++i)
            {
                var ends = em.GetComponentData<Game.Net.Edge>(edge);
                var next = edge;
                void Check(Entity node)
                {
                    if (HighwaySection.Degree(em, node) != 2) return;
                    var pair = em.GetBuffer<ConnectedEdge>(node, true);
                    var other = pair[0].m_Edge == edge ? pair[1].m_Edge : pair[0].m_Edge;
                    if (other == edge || !em.HasComponent<Curve>(other) || !Live(em, other)) return;
                    float d = Distance(other);
                    if (d + .01f >= best) return;
                    var candidate = HighwaySection.Read(em, other, Path || Rail);
                    if (candidate == null || candidate.Path != Path || candidate.Track != Track) return;
                    next = other;
                    best = d;
                }
                Check(ends.m_Start);
                Check(ends.m_End);
                if (next == edge) break;
                edge = next;
            }
            return TryPick(em, edge, hit, out result, out _, exit, leftHand, snap);
        }

        // Keep a usable target at city zoom without making the middle of
        // short sections unavailable. The lane test still handles tapers
        // and the outside lanes of wide roads beyond this centre target.
        internal static bool InNodeRange(float3 centre, float3 far, float3 surface, float3 projected, float radius)
        {
            float max = math.min(24f, .3f * math.distance(centre.xz, far.xz));
            float range = math.min(max, math.max(1.5f * SnapMetres, radius));
            return math.abs(surface.y - centre.y) <= 6 && math.distancesq(projected.xz, centre.xz) <= range * range;
        }

        internal static bool TrySnapTransition(EntityManager em, Entity target, float3 hit,
            bool exit, bool leftHand, out HighwayLanes road, bool path = false, bool includeStub = false)
        {
            road = null;
            bool direct = em.HasComponent<Node>(target);
            Entity node = target;
            if (!direct && !HighwaySection.TryNearestEnd(em, target, hit, out node, out _, out _, startOnTie: true))
                return false;
            if (HighwaySection.Degree(em, node) != 2) return false;
            var connected = em.GetBuffer<ConnectedEdge>(node, true);
            var first = connected[0].m_Edge;
            var second = connected[1].m_Edge;
            if (first == second || !direct && first != target && second != target) return false;
            var pos = em.GetComponentData<Node>(node).m_Position;
            if (!direct && (math.abs(hit.y - pos.y) > 6 || math.distancesq(hit.xz, pos.xz) > 64 * 64)) return false;
            var u = HighwaySection.Read(em, first, path);
            var v = HighwaySection.Read(em, second, path);
            if (u == null || v == null || u.Path != path || v.Path != path) return false;
            if (includeStub && TryRoundStub(node, pos, u, v, hit, exit, out var stub))
            {
                if (!direct && stub.SnapDistance(hit, exit) > SnapMetres) return false;
                road = stub;
                return true;
            }
            // A regular two-way node has two valid approaches. Use the
            // nearer carriageway instead of the buffer's storage order.
            TryTransition(node, pos, u, v, hit, exit, leftHand, direct, out road, allowShared: true);
            if (TryTransition(node, pos, v, u, hit, exit, leftHand, direct, out var other, allowShared: true) &&
                (road == null || other.SnapDistance(hit, exit) < road.SnapDistance(hit, exit))) road = other;
            return road != null;
        }

        // A needs an incoming lane and B an outgoing lane. For Connect a
        // taper the other way shares the outside lane with through traffic.
        // Ramp still uses the surplus to infer whether it is an on/off-ramp.
        internal static bool TryTransition(Entity node, float3 pos, HighwaySection wide, HighwaySection narrow,
            float3 hit, bool exit, bool leftHand, bool direct, out HighwayLanes road, bool allowShared = false)
        {
            road = null;
            bool atEnd = wide.Ends.m_End == node, otherEnd = narrow.Ends.m_End == node;
            if (atEnd == (wide.Ends.m_Start == node) || otherEnd == (narrow.Ends.m_Start == node)) return false;
            bool reverse = atEnd != exit, otherReverse = otherEnd == exit;
            int count = reverse ? wide.Backward : wide.Forward;
            int through = otherReverse ? narrow.Backward : narrow.Forward;
            int opposite = reverse ? wide.Forward : wide.Backward;
            int returning = otherReverse ? narrow.Forward : narrow.Backward;
            if (count <= 0 || through <= 0 || count > DesignValue.MaxLanes || through > DesignValue.MaxLanes ||
                opposite > DesignValue.MaxLanes || returning > DesignValue.MaxLanes ||
                (opposite == 0) != (returning == 0) ||
                !allowShared && (count <= through || opposite != returning)) return false;
            var axis = wide.Axis;
            float3 mouth = atEnd ? axis.d : axis.a;
            float2 forward = math.normalizesafe(atEnd ? axis.d.xz - axis.c.xz : axis.b.xz - axis.a.xz)
                * (reverse ? -1 : 1);
            if (math.lengthsq(forward) < .99f) return false;
            var right = MathUtils.Right(forward);
            float2 relative = hit.xz - mouth.xz;
            float across = math.dot(relative, right);
            var order = new List<int>(count);
            var offsets = new float[wide.Snapshot.Count];
            float trim = 0;
            for (int i = 0; i < wide.Snapshot.Count; ++i)
            {
                var piece = wide.Snapshot[i];
                if ((exit ? piece.Delta.y : piece.Delta.x) != (atEnd ? 1 : 0)) continue;
                float2 end = exit ? piece.Curve.d.xz : piece.Curve.a.xz;
                // Lane curves are trimmed at the start of the node mesh.
                // Carry their lateral offsets up to the actual road mouth.
                offsets[i] = LaneOffset(axis, end, reverse);
                if (!math.isfinite(offsets[i])) return false;
                trim = math.max(trim, math.abs(math.dot(end - mouth.xz, forward)));
                order.Add(i);
            }
            if (order.Count != count) return false;
            order.Sort((i, j) => offsets[i].CompareTo(offsets[j]));
            var lanes = new float[count];
            for (int i = 0; i < count; ++i)
            {
                lanes[i] = offsets[order[i]];
                if (i > 0 && lanes[i] - lanes[i - 1] < .1f) return false;
            }
            float along = math.dot(relative, forward) * (exit ? -1 : 1);
            var common = new float[through];
            int n = 0;
            float far = 0;
            foreach (var piece in narrow.Snapshot)
            {
                if ((exit ? piece.Delta.x : piece.Delta.y) != (otherEnd ? 1 : 0)) continue;
                var end = exit ? piece.Curve.a.xz : piece.Curve.d.xz;
                far = math.max(far, math.dot(end - mouth.xz, forward) * (exit ? 1 : -1));
                MathUtils.Distance(narrow.Axis.xz, end, out float t);
                var d = math.normalizesafe(MathUtils.Tangent(narrow.Axis.xz, t)) * (otherReverse ? -1 : 1);
                float offset = math.dot(end - MathUtils.Position(narrow.Axis.xz, t), MathUtils.Right(d));
                if (n >= through || !math.isfinite(offset) || math.lengthsq(d) < .99f) return false;
                common[n++] = offset;
            }
            if (n != through) return false;
            System.Array.Sort(common);
            if (!direct)
            {
                if (along > trim + SnapMetres || math.abs(across) > math.max(wide.Width, narrow.Width) / 2 + 3) return false;
                // Either mesh can be cut back for a taper. Measure the
                // gap on the narrow side as well so the magnet covers
                // either visible lane end, even with asymmetric shoulders.
                if (along < -far - SnapMetres) return false;
            }
            // The centre of a symmetric taper has no unique lost lane.
            // Prefer the edge already exposed, then the local traffic side.
            var other = otherEnd ? narrow.Axis.d : narrow.Axis.a;
            float shift = math.dot(other.xz - mouth.xz, right);
            float side = across - (lanes[0] + lanes[count - 1]) / 2;
            bool useRight = math.abs(side) > .75f ? side > 0 : math.abs(shift) > .25f ? shift < 0 : !leftHand;
            int selected = order[useRight ? count - 1 : 0];
            road = new HighwayLanes(wide.Id, wide.Snapshot, order, selected, exit ? 1 : 0)
            {
                section = wide.Path ? wide : null,
                Opposite = opposite,
                Transition = new LaneTransition { Node = node, Wide = wide, Narrow = narrow, Exit = exit,
                    Position = pos, Mouth = mouth, Forward = forward, Through = through, ReturnThrough = returning,
                    ReturnChanges = returning != opposite, Offsets = lanes, NarrowOffsets = common }
            };
            return true;
        }
    }
}
