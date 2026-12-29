using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal enum LaneAlignment { Keep, Left, Center, Right }

    internal sealed partial class RoadRun
    {
        internal static Bezier4x3 TranslateEnds(Bezier4x3 c, float3 start, float3 end) =>
            new Bezier4x3(c.a + start, c.b + start, c.c + end, c.d + end);

        private static Bezier4x3 Recenter(Bezier4x3 c, float3 a, float3 d) =>
            new Bezier4x3(a, c.b + (a - c.a), c.c + (d - c.d), d);

        // Use the active cross-section, including transit-only lanes. The
        // catalog describes a stock placement and can omit elevated variants.
        internal struct Median
        {
            private float2? forward, backward;

            internal void Include(NetCompositionLane lane)
            {
                const LaneFlags ignore = LaneFlags.Master | LaneFlags.Secondary | LaneFlags.Virtual |
                    LaneFlags.Parking | LaneFlags.BicyclesOnly | LaneFlags.Twoway;
                if ((lane.m_Flags & (LaneFlags.Road | ignore)) != LaneFlags.Road) return;
                float x = lane.m_Position.x;
                bool reversed = (lane.m_Flags & LaneFlags.Invert) != 0;
                var range = (reversed ? backward : forward) ?? new float2(x);
                range = new float2(math.min(range.x, x), math.max(range.y, x));
                if (reversed) backward = range;
                else forward = range;
            }

            internal float? Offset(NetCompositionData shape, bool reverse)
            {
                const CompositionState both = CompositionState.HasForwardRoadLanes | CompositionState.HasBackwardRoadLanes;
                float sign = reverse ? -1 : 1;
                // On a divided street the built median may contain platforms,
                // tracks or shoulders of different widths on either side.
                if ((shape.m_State & both) == both && (shape.m_State & CompositionState.SeparatedCarriageways) != 0)
                    return sign * shape.m_MiddleOffset;
                if (!forward.HasValue || !backward.HasValue) return null;
                var f = forward.Value;
                var b = backward.Value;
                if (f.x > b.y) return sign * (f.x + b.y) * .5f;
                if (b.x > f.y) return sign * (b.x + f.y) * .5f;
                return null;
            }
        }

        internal static float MedianOffset(EntityManager em, HighwaySection road, bool reverse, HighwayCatalog catalog)
        {
            if (road.Path || road.Rail) return 0;
            if (em.HasComponent<Composition>(road.Id))
            {
                var type = em.GetComponentData<Composition>(road.Id).m_Edge;
                var median = new Median();
                if (em.HasBuffer<NetCompositionLane>(type))
                    foreach (var lane in em.GetBuffer<NetCompositionLane>(type, true)) median.Include(lane);
                var shape = em.HasComponent<NetCompositionData>(type) ? em.GetComponentData<NetCompositionData>(type) : default;
                if (median.Offset(shape, reverse) is float offset) return offset;
            }
            var entry = catalog.Find(road.Type);
            return entry?.Back > 0 ? entry.Median(reverse) : 0;
        }

        // Positions in travel order across the actual cross-section. A
        // bidirectional rail occupies one physical track. Bus lanes belong
        // to a street, but a second tram lane on top of one does not widen it.
        internal static float[] LaneOffsets(EntityManager em, HighwaySection road, bool reverse, HighwayCatalog catalog) =>
            LaneOffsets(em, road, reverse, catalog, out _);

        private static float[] LaneOffsets(EntityManager em, HighwaySection road, bool reverse, HighwayCatalog catalog,
            out int flow)
        {
            var lanes = new List<float>();
            bool forward = false, backward = false;
            float sign = reverse ? -1 : 1;
            if (em.HasComponent<Composition>(road.Id))
            {
                var type = em.GetComponentData<Composition>(road.Id).m_Edge;
                if (em.HasBuffer<NetCompositionLane>(type))
                    foreach (var lane in em.GetBuffer<NetCompositionLane>(type, true))
                    {
                        var flags = lane.m_Flags;
                        if ((flags & (LaneFlags.Master | LaneFlags.Secondary | LaneFlags.Virtual |
                            LaneFlags.Parking | LaneFlags.BicyclesOnly)) != 0 ||
                            (flags & (road.Rail ? LaneFlags.Track : LaneFlags.Road)) == 0) continue;
                        lanes.Add(sign * lane.m_Position.x);
                        if ((flags & LaneFlags.Twoway) != 0) forward = backward = true;
                        else if ((flags & LaneFlags.Invert) != 0) backward = true;
                        else forward = true;
                    }
            }
            if (lanes.Count == 0 && catalog.Find(road.Type) is HighwayCatalog.Entry entry && entry.Offsets != null)
            {
                foreach (float x in entry.Offsets) lanes.Add(sign * x);
                forward = entry.ForwardOffsets?.Length > 0;
                backward = entry.BackwardOffsets?.Length > 0;
            }
            // Signed in A-to-B order, independent of the stored edge direction.
            flow = forward == backward ? 0 : forward != reverse ? 1 : -1;
            lanes.Sort();
            for (int i = lanes.Count - 1; i > 0; --i)
                if (lanes[i] - lanes[i - 1] < .05f) lanes.RemoveAt(i);
            return lanes.ToArray();
        }

        // A fork is measured in the A-to-B frame of the selected route,
        // regardless of how its three edges are stored. For a 4 -> 2 + 2
        // split the two branch axes lie on opposite sides of the trunk.
        internal readonly struct Fork
        {
            internal readonly Entity Side;
            internal readonly bool TrunkFirst, Dedicated, Aligned;
            internal readonly float SelectedShift, SideShift;

            private Fork(Entity side, bool trunkFirst, float selected, float other, bool dedicated, bool aligned)
            {
                Side = side;
                TrunkFirst = trunkFirst;
                SelectedShift = selected;
                SideShift = other;
                Dedicated = dedicated;
                Aligned = aligned;
            }

            internal static bool TryMatch(Entity side, bool trunkFirst, Bezier4x3 trunk,
                Bezier4x3 selected, Bezier4x3 other, float[] lanes, float[] branch, float[] sibling, out Fork fork,
                bool oneWay = false)
            {
                fork = default;
                if (branch.Length == 0 || sibling.Length == 0 || lanes.Length < 2 ||
                    branch.Length > lanes.Length || sibling.Length > lanes.Length ||
                    branch.Length == lanes.Length && sibling.Length == lanes.Length ||
                    branch.Length + sibling.Length < lanes.Length) return false;
                var tangent = math.normalizesafe(trunkFirst ? trunk.d.xz - trunk.c.xz : trunk.b.xz - trunk.a.xz);
                float2 Direction(Bezier4x3 c) =>
                    math.normalizesafe(trunkFirst ? c.b.xz - c.a.xz : c.d.xz - c.c.xz);
                // Keep actual crossing streets and T junctions independent.
                if (math.dot(tangent, Direction(selected)) < .5f || math.dot(tangent, Direction(other)) < .5f)
                    return false;
                var normal = MathUtils.Right(tangent);
                float2 At(Bezier4x3 c, float distance)
                {
                    float t = math.min(1, distance / math.max(.01f, MathUtils.Length(c.xz)));
                    return MathUtils.Position(c.xz, trunkFirst ? t : 1 - t);
                }
                // Some stock forks have coincident mouths and identical
                // tangents. Follow both approaches away from the switch to
                // distinguish them without depending on buffer order.
                float across = math.dot(At(selected, 16) - At(other, 16), normal);
                if (math.abs(across) < .1f) across = math.dot(At(selected, 64) - At(other, 64), normal);
                if (math.abs(across) < .1f) return false;
                float Shift(float[] arm, bool right)
                {
                    int start = right ? lanes.Length - arm.Length : 0;
                    float sum = 0;
                    for (int i = 0; i < arm.Length; ++i) sum += lanes[start + i] - arm[i];
                    return sum / arm.Length;
                }
                // Divide lets each arm fan out by up to five degrees from
                // its lane group. Don't mistake that separation for a kink.
                bool Fits(Bezier4x3 arm, float shift, bool right)
                {
                    var mouth = trunkFirst ? arm.a.xz - trunk.d.xz : arm.d.xz - trunk.a.xz;
                    var direction = Direction(arm);
                    float outward = math.dot(direction, normal) * (right == trunkFirst ? 1 : -1);
                    return math.distance(mouth, normal * shift) <= .05f &&
                        math.dot(direction, tangent) >= math.cos(math.radians(5.1f)) && outward >= -.002f;
                }
                float mainShift = Shift(branch, across > 0), otherShift = Shift(sibling, across < 0);
                bool dedicated = oneWay && branch.Length + sibling.Length == lanes.Length;
                fork = new Fork(side, trunkFirst, mainShift, otherShift, dedicated,
                    dedicated && Fits(selected, mainShift, across > 0) && Fits(other, otherShift, across < 0));
                return true;
            }

            internal float3 Mouth(Bezier4x3 trunk) => TrunkFirst ? trunk.d : trunk.a;

            // Move the unselected ramp in the local frame of the selected
            // arm. Keep both components of its offset, including overlap,
            // and its angle to that arm. The far controls stay untouched.
            internal Bezier4x3 FollowRoad(Bezier4x3 before, Bezier4x3 after, Bezier4x3 side, bool start)
            {
                bool first = TrunkFirst;
                float2 Forward(Bezier4x3 c) => math.normalizesafe(first ? c.b.xz - c.a.xz : c.d.xz - c.c.xz);
                var oldDir = Forward(before);
                var newDir = Forward(after);
                float2 Move(float2 p)
                {
                    var delta = p - (first ? before.a.xz : before.d.xz);
                    return (first ? after.a.xz : after.d.xz) + newDir * math.dot(delta, oldDir) +
                        MathUtils.Right(newDir) * math.dot(delta, MathUtils.Right(oldDir));
                }
                if (start) { side.a.xz = Move(side.a.xz); side.b.xz = Move(side.b.xz); }
                else { side.d.xz = Move(side.d.xz); side.c.xz = Move(side.c.xz); }
                return side;
            }

            // Change the near control only. Preserve the distant attachment,
            // its tangent, the local handle length and the vertical profile.
            internal Bezier4x3 AlignSide(Bezier4x3 trunk, Bezier4x3 side, bool start)
            {
                var tangent = math.normalizesafe(TrunkFirst ? trunk.d.xz - trunk.c.xz : trunk.b.xz - trunk.a.xz);
                var at = Mouth(trunk);
                at.xz += MathUtils.Right(tangent) * SideShift;
                if (Dedicated) at.y = start ? side.a.y : side.d.y;
                var handle = start ? side.b - side.a : side.c - side.d;
                handle.xz = tangent * (TrunkFirst ? 1 : -1) * math.length(handle.xz);
                if (start) { side.a = at; side.b = at + handle; }
                else { side.d = at; side.c = at + handle; }
                return side;
            }
        }

        // Carry the chosen track pair along the entire approach. Changing
        // the offset just on the last segment would move the kink one node
        // upstream. A uniform extra offset preserves ordinary median joins.
        internal static void FollowForks(float[] offsets, Fork[] forks, int anchor, bool dedicatedOnly = false)
        {
            float correction = 0;
            float initial = 0;
            for (int i = 1; i < offsets.Length; ++i)
            {
                var fork = forks[i];
                if (fork.Side != Entity.Null && (!dedicatedOnly || fork.Dedicated))
                    correction = offsets[i - 1] + (fork.TrunkFirst ? -fork.SelectedShift : fork.SelectedShift) - offsets[i];
                offsets[i] += correction;
                if (i == anchor) initial = correction;
            }
            for (int i = 0; i < offsets.Length; ++i) offsets[i] -= initial;
        }

        internal static float GuideOffset(float[] lanes, LaneAlignment alignment) =>
            lanes.Length == 0 ? 0 : alignment == LaneAlignment.Left ? lanes[0] :
            alignment == LaneAlignment.Right ? lanes[lanes.Length - 1] :
            (lanes[0] + lanes[lanes.Length - 1]) * .5f;

        // At a kink the two mouths can sit slightly apart even on an
        // unchanged road. Fit through the shared node in that case.
        internal static bool KeepCopyOffset(HighwaySection incoming, HighwaySection outgoing,
            int degree, Bezier4x3 a, Bezier4x3 b)
        {
            if (degree == 2 && incoming.Type == outgoing.Type && !incoming.Rail && !incoming.Path &&
                math.abs(incoming.Width - outgoing.Width) < .01f) return false;
            return math.abs(Stagger(a, b)) > .01f;
        }

        // Measure the stagger perpendicular to the join, so an existing
        // off-centre width change survives fitting in either pick order.
        internal static float Stagger(Bezier4x3 a, Bezier4x3 b)
        {
            var forward = math.normalizesafe(math.normalizesafe(a.d.xz - a.c.xz) + math.normalizesafe(b.b.xz - b.a.xz));
            return math.dot(a.d.xz - b.a.xz, MathUtils.Right(forward));
        }

        // Fit a single line between opposing lanes. The prefab axis can lie
        // to either side on asymmetric roads. Meet at the midpoint when an
        // old lane change has two different mouths at the same logical node.
        internal static void CenterMedians(Bezier4x3[] axes, float[] offsets)
        {
            for (int i = 0; i < axes.Length; ++i)
            {
                axes[i] = RoadPlan.OffsetAxis(axes[i], offsets[i]);
                if (i == 0) continue;
                var middle = (axes[i - 1].d + axes[i].a) * .5f;
                axes[i - 1] = Recenter(axes[i - 1], axes[i - 1].a, middle);
                axes[i] = Recenter(axes[i], middle, axes[i].d);
            }
        }
    }
}
