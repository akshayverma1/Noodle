using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A free end reuses its real node. An interior pick references the edge
    // at a centreline parameter so the game's tool pipeline owns both cuts.
    internal sealed class JoinPoint
    {
        internal HighwayLanes Source;
        internal int Lane;
        internal Entity Node, Prefab;
        internal bool Outgoing;
        internal float T;
        internal Bezier4x3 Centre;
        internal LanePose Pose;
        internal Entity Junction, Entering, Leaving;
        internal bool AtJunction => Source.AtJunction;
        internal bool CanFlip;
        private bool freeHeading;
        internal readonly Dictionary<Entity, Entity> Arms = new Dictionary<Entity, Entity>();
        internal bool Interior => Node == Entity.Null;
        internal bool Existing => Source.Transition != null;
        internal bool SharedTaper => Source.Transition?.SharedTaper == true;
        internal bool Moved;
        internal double Room, Turn;
        internal Entity Anchor => Interior && After == null ? Source.Edge : Node;
        internal HighwayCatalog.Entry After;
        internal int EntryCount => Existing && !Outgoing ? Source.Transition.Through : Source.Count;
        internal int ExitCount => Existing && Outgoing ? Source.Transition.Through : After?.Lanes ?? Source.Count;
        internal bool RightSide { get; private set; }
        internal int ReceivingLane => After == null ? Lane : RightSide ? ExitCount : 1;
        internal readonly List<Bezier4x3> Guides = new List<Bezier4x3>(2);
        internal float3? Contact;
        internal double ThroughShift;
        internal bool Realigned => Existing && ThroughShift != 0;
        private NetCourse adjusted;
        private bool holdFar;
        internal Bezier4x3 NarrowCurve => Realigned ? adjusted.m_Curve : Source.Transition.Narrow.Axis;
        private NetCourse beforeCut, afterCut;
        private bool removed;
#if NOODLE_SMOKE
        internal string Trace => $"anchor {Anchor.Index}, removed {removed}, entering {Entering.Index}, " +
            $"leaving {Leaving.Index}, junction {Junction.Index}, position {Position}, contact {Contact}, " +
            $"side {RightSide}, through shift {ThroughShift:F2}, incoming lanes {Source.Count}, after {ExitCount}";
#endif
        private Edge parents;
        private Bezier4x3 trimmed;
        private float3 openNode;
        private float nodeClearance, nodeInset, mergeMargin;
        private List<(Bezier4x3 axis, float clearance)> switchArms;
        internal bool TrackSwitch => switchArms != null;
        internal double LevelRun => Existing || Interior || TrackSwitch ? 2 * nodeClearance : 0;

        // Measure after any slide, in the connector's direction of travel.
        // At a fork, project the through-road grade onto the branch.
        internal double ContactGrade()
        {
            if (AtJunction || Interior && (Source.Path || Source.Rail)) return 0;
            var t = MathUtils.Tangent(Centre, T);
            double run = math.length(t.xz);
            return run > .0001 ? (Source.Reversed ? -100 : 100) * t.y * Math.Cos(Turn) / run : 0;
        }
        internal Bezier4x3 Retained => Moved && !Interior ? trimmed : Centre;
        // A shared logical junction may have several off-centre road mouths.
        internal float3 Position => AtJunction ? Source.JunctionPosition :
            Existing ? Source.Transition.Position : Interior ? MathUtils.Position(Centre, T) : openNode;

        internal static string Read(EntityManager em, ConnectSession session, bool outgoing,
            HighwayCatalog.Entry road, out JoinPoint point)
        {
            var source = outgoing ? session.A : session.B;
            int lane = outgoing ? session.LaneA : session.LaneB;
            var other = outgoing ? session.B.Pose(session.LaneB) : session.A.Pose(session.LaneA);
            bool loop = session.Loop;
            double angleDegrees = outgoing ? session.AngleA : session.AngleB;
            var edge = source.Edge;
            var free = source.Attachment(em, outgoing);
            var selected = source.Pose(lane);
            var axis = em.GetComponentData<Curve>(edge).m_Bezier;
            point = new JoinPoint { Source = source, Node = free, Outgoing = outgoing, Lane = lane,
                Centre = axis, Prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab,
                parents = em.GetComponentData<Edge>(edge) };
            string id = outgoing ? "A" : "B";
            if (em.HasComponent<Owner>(edge) || em.HasComponent<Fixed>(edge) ||
                free != Entity.Null && em.HasComponent<Owner>(free))
                return $"Choose a road at {id} that isn’t part of another structure.";
            float3 pos;
            float sign = source.Reversed ? -1 : 1;
            double turn = 0;
            float width = em.GetComponentData<NetGeometryData>(point.Prefab).m_DefaultWidth;
            // The native splitter tests both road footprints. Prefer a first
            // junction beyond them, including the 4 m end of a narrow ramp.
            // On a 2 -> 3 exit (or 3 -> 2 entry) the selected lane
            // belongs to the smaller arm. The first new node has to clear
            // the larger pavement, including the cut back towards the fork.
            if (point.SharedTaper) width = math.max(width, source.Transition.Narrow.Width);
            float endRadius = math.max(4f, road.Width * .5f);
            point.nodeClearance = width * .5f + endRadius + .1f;
            point.nodeInset = endRadius * .5f;
            if (source.Rail && (point.Interior || point.AtJunction))
            {
                // At an existing node the selected edge can run away from
                // the branch. The new track must clear the other arm too.
                point.switchArms = new List<(Bezier4x3, float)> { (axis, point.nodeClearance) };
                if (point.AtJunction)
                    foreach (var adjacent in em.GetBuffer<ConnectedEdge>(point.Node, true))
                    {
                        if (adjacent.m_Edge == edge) continue;
                        var arm = HighwaySection.ReadHeight(em, adjacent.m_Edge);
                        if (arm == null || arm.Track != source.Track) continue;
                        float clearance = arm.Width * .5f + endRadius + .1f;
                        point.switchArms.Add((arm.Axis, clearance));
                        point.nodeClearance = math.max(point.nodeClearance, clearance);
                    }
            }
            bool shared = !loop && road.Back > 0 && (outgoing ? session.CanReverseA : session.CanReverseB);
            if (point.AtJunction || (source.Path || source.Rail) && point.Interior || shared)
            {
                point.CanFlip = shared && !session.Straight;
                point.T = source.Station;
                if (point.Interior && road.Road)
                    MathUtils.Distance(axis.xz, new float2((float)selected.X, -(float)selected.Y), out point.T);
                // Both physical contacts must be known before aiming. The
                // selected lanes can be several metres off the cut axes.
                point.freeHeading = true;
                pos = point.Position;
                point.Pose = new LanePose(pos.x, -pos.z, pos.y, selected.Tx, selected.Ty);
                return null;
            }
            if (point.Existing)
            {
                var change = source.Transition;
                if (change.Exit != outgoing || free == Entity.Null || !change.Current(em))
                    return $"The node at {id} has changed. Pick it again.";
                if (lane != 1 && lane != source.Count) return $"Choose the left or right edge at {id}.";
                if (!change.Shared && (road.Lanes != source.ChangedLanes || road.Back != 0))
                    return $"The lane change at {id} needs a one-way connector with {source.ChangedLanes} " +
                        (source.ChangedLanes == 1 ? "lane." : "lanes.");
                double side = selected.Tx * (other.Y - selected.Y) - selected.Ty * (other.X - selected.X);
                bool right = change.Shared && source.Count == 1 ? side > 0 : lane == source.Count;
                if (change.Shared && !loop && (right ? side : -side) < -width)
                    return $"Pick lane {(right ? 1 : source.Count)} at {id} to face the ramp.";
                point.T = outgoing != source.Reversed ? 1 : 0;
                point.RightSide = right;
                turn = (outgoing ? 1 : -1) * (right ? 1 : -1) * angleDegrees * Math.PI / 180;
                var contact = new float3((float)selected.X, (float)selected.Z, -(float)selected.Y);
                var normal = MathUtils.Right(change.Forward);
                if (change.Shared && road.Back > 0) pos = change.Position;
                else
                {
                    point.Contact = contact;
                    pos = contact - new float3(normal.x, 0, normal.y) *
                        (float)ParallelFork.OutsideLane(road.DrivingOffsets, right);
                }
            }
            else if (point.Interior)
            {
                if (source.Station == 0 || source.Station == 1)
                    return outgoing ? "Pick the downstream end of A, or a point along it." :
                        "Pick the upstream end of B, or a point along it.";
                if (lane > 1 && lane < source.Count)
                    return $"Choose an outside lane on {id} for a ramp.";
                // Lane cubics are trimmed around junctions. Their parameter is
                // not a position on the full edge, especially on long curves.
                MathUtils.Distance(axis.xz, new float2((float)selected.X, -(float)selected.Y), out point.T);
                pos = MathUtils.Position(axis, point.T);
                // An automatic slide should not eat the last road mouth.
                // The player can still select any noncoincident point by hand.
                if (HighwayLanes.Straight(axis))
                    point.Room = math.max(0, math.distance(pos.xz,
                        outgoing != source.Reversed ? axis.a.xz : axis.d.xz) - point.nodeClearance);
                // Fan out just enough to leave room for a real native gore.
                // At B we approach a lane from its outside, reversing the turn.
                double side = selected.Tx * (other.Y - selected.Y) - selected.Ty * (other.X - selected.X);
                int requested = source.Count == 1 ? (side > 0 ? 1 : -1) : lane == 1 ? -1 : 1;
                if (!loop && side * requested < -width)
                    return $"Pick lane {(requested > 0 ? 1 : source.Count)} at {id} to face the ramp.";
                point.RightSide = requested > 0;
                turn = (outgoing ? 1 : -1) * requested * angleDegrees * Math.PI / 180;
            }
            else
            {
                point.T = outgoing != source.Reversed ? 1 : 0;
                pos = point.openNode = em.GetComponentData<Node>(free).m_Position;
                if (loop && !road.Rail && road.DrivingOffsets?.Length > 0)
                {
                    pos = source.LoopMouth(axis, lane, road.DrivingOffsets, out var contact);
                    point.Contact = contact;
                }
                if (HighwayLanes.Straight(axis) && !ElevationProfile.BelowGround(em, free) &&
                    !ElevationProfile.BelowGround(em, edge) && !em.HasComponent<Fixed>(free))
                    point.Room = math.max(0, math.distance(axis.a.xz, axis.d.xz) - point.nodeClearance);
            }
            var tangent = sign * math.normalize(MathUtils.Tangent(axis.xz, point.T));
            point.Turn = turn;
            double angle = Math.Atan2(-tangent.y, tangent.x) + turn;
            point.Pose = new LanePose(pos.x, -pos.z, pos.y, Math.Cos(angle), Math.Sin(angle),
                point.Existing || point.Interior || point.Room > 0 ? 0 : -sign * MathUtils.Curvature(axis.xz, point.T),
                point.Existing || point.Interior || point.Room > 0 ? 0 : HighwayLanes.CurvatureRate(axis, point.T));
            return null;
        }

        internal void AimBranch(ConnectSession session, LanePose other)
        {
            if (!freeHeading) return;
            var selected = Pose;
            Pose = session.BranchHeading(Outgoing, selected, other, !session.Loop && !session.Straight,
                CanFlip || session.Straight, nodeClearance, nodeInset);
            if (AtJunction || Source.Rail || Source.Path) return;
            Turn = Math.Atan2(selected.Tx * Pose.Ty - selected.Ty * Pose.Tx, selected.Tx * Pose.Tx + selected.Ty * Pose.Ty);
            RightSide = (Turn > 0) == Outgoing;
        }

        internal LanePose Move(double shift)
        {
            if (shift < 0 || shift > Room + .00001) throw new InvalidOperationException("Beyond straight runway.");
            double d = Outgoing ? -shift : shift;
            double x = Pose.X + d * (Pose.Tx * Math.Cos(Turn) + Pose.Ty * Math.Sin(Turn));
            double y = Pose.Y + d * (Pose.Ty * Math.Cos(Turn) - Pose.Tx * Math.Sin(Turn));
            var original = Position;
            MathUtils.Distance(Centre.xz, new float2((float)x, -(float)y), out T);
            var position = MathUtils.Position(Centre, T);
            if (!Interior) openNode = position;
            if (Contact.HasValue) Contact = Contact.Value + position - original;
            Pose = new LanePose(x, y, position.y, Pose.Tx, Pose.Ty);
            Moved = true;
            if (Interior) return Pose;
            bool tail = Outgoing != Source.Reversed;
            trimmed = MathUtils.Cut(Centre, tail ? new float2(0, T) : new float2(T, 1));
            if (tail) trimmed.d = Position;
            else trimmed.a = Position;
            return Pose;
        }

        // Assess the level mouth at the contact height. The tentative
        // slope is replaced after the first clear station is known.
        internal bool AllowsLevelNode(LanePose p) => AllowsNode(p, false, true, true);

        // Anarchy can suppress the native InvalidShape error at a shared
        // fork. On a straight, check the ramp's footprint at the next
        // through node, including the game's cut back from the ramp node.
        // A shallow tangent can otherwise run past the entire retained arm
        // before it clears the through road.
        internal bool CrowdedFork()
        {
            if (!Interior || After != null || !HighwayLanes.Straight(Centre)) return false;
            var far = Outgoing != Source.Reversed ? Centre.d : Centre.a;
            double run = math.distance(Position.xz, far.xz) / Math.Cos(Turn);
            double d = Outgoing ? run : -run;
            return !AllowsLevelNode(new LanePose(Pose.X + d * Pose.Tx, Pose.Y + d * Pose.Ty,
                Pose.Z, Pose.Tx, Pose.Ty));
        }

        // At a shallow fork a short spiral can put two cuts inside the
        // mainline. Locate the first clear node on the chosen lane's
        // tangent, allowing for the native cut and the receiving shoulder.
        internal double LoopTangent()
        {
            if (!Interior || !HighwayLanes.Straight(Centre)) return 0;
            bool Clear(double length)
            {
                double d = Outgoing ? length : -length;
                return AllowsLevelNode(new LanePose(Pose.X + d * Pose.Tx, Pose.Y + d * Pose.Ty,
                    Pose.Z, Pose.Tx, Pose.Ty));
            }
            if (Clear(LevelRun) || !Clear(NativeFit.MaxLength)) return 0;
            double low = LevelRun, high = NativeFit.MaxLength;
            while (high - low > .01)
            {
                double mid = (low + high) * .5;
                if (Clear(mid)) high = mid;
                else low = mid;
            }
            return Math.Ceiling(high);
        }

        internal bool AllowsNode(LanePose p, bool clearOpenEnds, bool inset, bool level = false)
        {
            var position = new float3((float)p.X, (float)(level ? Pose.Z : p.Z), -(float)p.Y);
            if (!AllowsNode(position, clearOpenEnds)) return false;
            // The game's cut extends back from a new node. A centre just
            // outside the through road can still leave a folded shoulder.
            // Reserve half the node radius along the approach tangent.
            if (!TrackSwitch && (!inset || !Interior && !SharedTaper)) return true;
            float along = Outgoing ? -nodeInset : nodeInset;
            return AllowsNode(position + along * new float3((float)p.Tx, 0, -(float)p.Ty), false, mergeMargin);
        }

        // The game can snap an intermediate ramp node back to a through
        // road, displacing the selected junction and losing a whole course.
        // Change only the cubic partition. Keep every attachment and grade.
        internal bool AllowsNode(float3 position, bool clearOpenEnds, float margin = 0)
        {
            if (TrackSwitch)
            {
                foreach (var arm in switchArms)
                    if (MathUtils.Distance(arm.axis.xz, position.xz, out float at) < arm.clearance &&
                        ElevationProfile.Low(math.abs(position.y - MathUtils.Position(arm.axis, at).y))) return false;
                return true;
            }
            if (Existing)
            {
                bool Clear(Bezier4x3 c) => MathUtils.Distance(c.xz, position.xz, out float t) >= nodeClearance ||
                    !ElevationProfile.Low(math.abs(position.y - MathUtils.Position(c, t).y));
                return Clear(Centre) && Clear(Source.Transition.Narrow.Axis);
            }
            if (!Interior)
            {
                if (clearOpenEnds && math.distancesq(position.xz, Position.xz) < nodeClearance * nodeClearance &&
                    ElevationProfile.Low(math.abs(position.y - Position.y))) return false;
                if (!Moved) return true;
                var oldEnd = Outgoing != Source.Reversed ? Centre.d : Centre.a;
                return math.distancesq(position.xz, oldEnd.xz) >= 16f;
            }
            return MathUtils.Distance(Centre.xz, position.xz, out float t) >= nodeClearance + margin ||
                !ElevationProfile.Low(math.abs(position.y - MathUtils.Position(Centre, t).y));
        }

        internal string AlignLanes(EntityManager em, HighwayCatalog catalog, int delta, int choice,
            HighwayCatalog.Entry connector, bool align)
        {
            if (AtJunction || Source.Path || Source.Rail) return null;
            string id = Outgoing ? "A" : "B";
            if (Existing && align)
            {
                var change = Source.Transition;
                ThroughShift = change.Correction(RightSide);
                if (ThroughShift == 0) return null;
                if (!em.HasComponent<Node>(change.Far))
                    return $"The narrower road at {id} changed. Pick that end again.";
                holdFar = HighwaySection.Degree(em, change.Far) != 1;
                adjusted = change.Aligned((float)ThroughShift, holdFar, em.GetComponentData<Node>(change.Far).m_Position);
                return null;
            }
            if (!Interior) return null;
            if (delta == 0)
            {
                // Even a shared exit starts at the actual outside lane. The
                // node itself stays at the network's logical centre.
                if (connector.Back == 0)
                {
                    var lanePose = Source.Pose(Lane);
                    var right = MathUtils.Right(math.normalizesafe(MathUtils.Tangent(Centre.xz, T))) *
                        (Source.Reversed ? -1 : 1);
                    double offset = ParallelFork.OutsideLane(connector.DrivingOffsets, RightSide);
                    Contact = new float3((float)lanePose.X, Position.y, -(float)lanePose.Y);
                    Pose = new LanePose(lanePose.X - right.x * offset, lanePose.Y + right.y * offset,
                        Position.y, Pose.Tx, Pose.Ty);
                }
                return null;
            }
            if (Source.Count + delta < 1) return $"Keep at least one through lane after {id}.";
            After = catalog.Variant(Prefab, Source.Count + delta, Source.Opposite, choice);
            if (After == null || !HighwayCatalog.Available(em, After.Prefab))
                return $"Choose a compatible road with {Source.Count + delta} through lanes after {id}.";
            ThroughShift = After.ShiftFrom(catalog.Find(Prefab), em.GetComponentData<NetGeometryData>(Prefab).m_DefaultWidth,
                Source.Reversed, After.Reverse, RightSide);
            // At a lane gain the wide end of the merge reaches farther
            // into the arriving connector than the original road did.
            if (!Outgoing && delta > 0) mergeMargin = (float)Math.Abs(ThroughShift);
            var p = Position;
            var forward = math.normalize(MathUtils.Tangent(Centre.xz, T)) * (Source.Reversed ? -1 : 1);
            var normal = MathUtils.Right(forward);
            // A takes the outside lane of the original road. B receives
            // traffic on the replacement road, measured from its new axis.
            // Allow for the connector's own shoulder and outer lane too.
            var current = Source.Pose(Lane);
            double oldLane = math.dot(new float2((float)current.X, -(float)current.Y) - p.xz, normal);
            double lane = Outgoing ? oldLane : ThroughShift + ParallelFork.OutsideLane(After.DrivingOffsets, RightSide);
            double shift = ParallelFork.ConnectorOffset(lane, connector.DrivingOffsets, RightSide);
            Contact = p + new float3(normal.x, 0, normal.y) * (float)lane;
            Pose = new LanePose(p.x + normal.x * shift, -p.z - normal.y * shift, p.y, Pose.Tx, Pose.Ty);
            return null;
        }

        internal void PrepareCuts(EntityManager em, ref TerrainHeightData terrain)
        {
            if (Realigned)
            {
                ElevationProfile.SetOffsets(ref terrain, ref adjusted,
                    em.GetComponentData<NetGeometryData>(Source.Transition.Narrow.Type).m_ElevationLimit);
                return;
            }
            if (Moved && !Interior)
            {
                adjusted = RoadPlan.Course(trimmed, parents.m_Start, parents.m_End, 0, 1);
                ElevationProfile.SetOffsets(ref terrain, ref adjusted, em.GetComponentData<NetGeometryData>(Prefab).m_ElevationLimit);
                return;
            }
            if (After == null) return;
            RoadPlan.Cut(Centre, parents, T, Position, Source.Reversed, After.Reverse, out beforeCut, out afterCut);
            OffsetThrough(em, ref afterCut, After.Reverse, ThroughShift);
            ElevationProfile.SetOffsets(ref terrain, ref beforeCut, em.GetComponentData<NetGeometryData>(Prefab).m_ElevationLimit);
            ElevationProfile.SetOffsets(ref terrain, ref afterCut, em.GetComponentData<NetGeometryData>(After.Prefab).m_ElevationLimit);
        }

        // CoursePos is the logical junction. Non-strict road prefabs permit
        // the physical curve to meet it off-centre, preserving the outer edge
        // on the very first metre. Reuse a shared far junction. The game
        // can centre the node between two offset mouths after the upgrade.
        internal static void OffsetThrough(EntityManager em, ref NetCourse outgoing, bool reverse, double offset)
        {
            float delta = (float)(reverse ? -offset : offset);
            var c = RoadPlan.OffsetAxis(outgoing.m_Curve, delta);
            outgoing.m_Curve = c;
            outgoing.m_Length = MathUtils.Length(c);
            if (reverse && HighwaySection.Degree(em, outgoing.m_StartPosition.m_Entity) == 1)
                outgoing.m_StartPosition.m_Position = c.a;
            if (!reverse && HighwaySection.Degree(em, outgoing.m_EndPosition.m_Entity) == 1)
                outgoing.m_EndPosition.m_Position = c.d;
        }

        internal bool ReversedCut(EntityManager em, bool before) =>
            RoadAttachments.Reversed(em, Source.Edge, before ? beforeCut : afterCut);

        internal void SubmitTrim(EntityManager em, EntityCommandBuffer output)
        {
            if (Realigned)
            {
                var narrow = Source.Transition.Narrow;
                RoadPlan.Define(output, adjusted, narrow.Type, narrow.Id, CreationFlags.Relocate);
                return;
            }
            if (After != null)
            {
                RoadPlan.Define(output, RoadPlan.Course(Centre, parents.m_Start, parents.m_End, 0, 1),
                    Entity.Null, Source.Edge, CreationFlags.Delete);
                RoadAttachments.Copy(em, output, RoadPlan.Define(output, beforeCut, Prefab), Source.Edge, Prefab, beforeCut);
                RoadAttachments.Copy(em, output, RoadPlan.Define(output, afterCut, After.Prefab), Source.Edge, After.Prefab, afterCut);
                return;
            }
            if (!Moved || Interior) return;
            RoadPlan.Define(output, adjusted, Prefab, Source.Edge, CreationFlags.Relocate);
        }

        internal void Attach(ref CoursePos position)
        {
            position.m_Entity = Anchor;
            // A moved open end is a relocated node at the end of the
            // retained road. Only a split on an existing edge needs its t.
            position.m_SplitPosition = After != null ? 0 : Moved && !Interior ?
                (Outgoing != Source.Reversed ? 1 : 0) : T;
            position.m_Position = Position;
        }

        internal void BeginCheck()
        {
            Junction = Entering = Leaving = Entity.Null;
            Arms.Clear();
            Guides.Clear();
            removed = false;
        }

        internal bool MatchRemoval(EntityManager em, Entity entity, Temp temp)
        {
            if (After == null || removed || temp.m_Original != Source.Edge ||
                (temp.m_Flags & (TempFlags.Delete | TempFlags.Combine | TempFlags.Cancel)) != TempFlags.Delete ||
                !em.HasComponent<Road>(entity) || !em.HasComponent<Edge>(entity) ||
                !HighwayCatalog.Available(em, After.Prefab) ||
                em.GetComponentData<PrefabRef>(entity).m_Prefab != Prefab ||
                !em.GetComponentData<Edge>(Source.Edge).Equals(parents) ||
                !em.GetComponentData<Curve>(Source.Edge).m_Bezier.Equals(Centre)) return false;
            removed = true;
            return true;
        }

        internal bool MatchCut(EntityManager em, Entity road, Temp temp)
        {
            if (After == null || temp.m_Original != Entity.Null) return false;
            var type = em.GetComponentData<PrefabRef>(road).m_Prefab;
            var axis = em.GetComponentData<Curve>(road).m_Bezier;
            var ends = em.GetComponentData<Edge>(road);
            bool Match(NetCourse expected) => Same(axis, expected.m_Curve) &&
                EndsAt(em, ends.m_Start, expected.m_StartPosition.m_Entity) &&
                EndsAt(em, ends.m_End, expected.m_EndPosition.m_Entity);
            if (type == Prefab && Entering == Entity.Null && Match(beforeCut)) Entering = road;
            else if (type == After.Prefab && Leaving == Entity.Null && Match(afterCut)) Leaving = road;
            else return false;
            return true;
        }

        internal bool MatchNode(EntityManager em, Entity node, Temp temp)
        {
            if (temp.m_Original != Anchor || Junction != Entity.Null) return false;
            var centre = em.GetComponentData<Node>(node).m_Position;
            // A new arm recentres the shared node inside the intersection.
            // The centre can shift when a connector follows an outer lane.
            // MatchParent checks both axes against their exact proposals,
            // ConfirmCut requires all three edges at this exact node and
            // PreviewLinks verifies the actual through and connector lanes.
            if (!math.all(math.isfinite(centre))) return false;
            if (!AtJunction && !Existing && !Interior && math.distance(centre, Position) > .025f)
            {
                // The two physical ends straddle the logical node on an
                // outer-lane loop. Accept recentering only on the short
                // segment joining those exact mouths, with no length drift.
                if (!Contact.HasValue) return false;
                var delta = new float3((float)Pose.X, (float)Pose.Z, -(float)Pose.Y) - Position;
                float t = math.saturate(math.dot(centre - Position, delta) / math.max(1e-8f, math.lengthsq(delta)));
                if (math.distance(centre, Position + delta * t) > .025f) return false;
            }
            if (Interior && After == null && ((temp.m_Flags & TempFlags.Replace) == 0 ||
                math.abs(temp.m_CurvePosition - T) > .0001f)) return false;
            Junction = node;
            return true;
        }

        // Verify the shared junction of the two approved cut curves and
        // connector. For a lane gain its node can be off the original axis.
        internal bool ConfirmCut(EntityManager em, Entity connector, bool reverse)
        {
            if (Existing || Interior && After == null)
            {
                if (!Complete || Entering == Entity.Null || Leaving == Entity.Null) return false;
                var link = em.GetComponentData<Edge>(connector);
                bool Connected(Entity id)
                {
                    var edge = em.GetComponentData<Edge>(id);
                    return edge.m_Start == Junction || edge.m_End == Junction;
                }
                return (Outgoing != reverse ? link.m_Start : link.m_End) == Junction &&
                    Connected(Entering) && Connected(Leaving);
            }
            if (After == null)
            {
                if (!Complete) return false;
                var parent = em.GetComponentData<Edge>(Outgoing ? Entering : Leaving);
                var link = em.GetComponentData<Edge>(connector);
                return (Outgoing != Source.Reversed ? parent.m_End : parent.m_Start) == Junction &&
                    (Outgoing != reverse ? link.m_Start : link.m_End) == Junction;
            }
            if (!removed || Entering == Entity.Null || Leaving == Entity.Null) return false;
            var incoming = em.GetComponentData<Edge>(Entering);
            var outgoing = em.GetComponentData<Edge>(Leaving);
            var ramp = em.GetComponentData<Edge>(connector);
            var node = Source.Reversed ? incoming.m_Start : incoming.m_End;
            if (node != (After.Reverse ? outgoing.m_End : outgoing.m_Start) ||
                node != (Outgoing != reverse ? ramp.m_Start : ramp.m_End) ||
                !em.HasComponent<Temp>(node) || em.GetComponentData<Temp>(node).m_Original != Entity.Null ||
                !em.HasComponent<Node>(node)) return false;
            Junction = node;
            return true;
        }

        internal bool MatchParent(EntityManager em, Entity road, Temp temp)
        {
            if (AtJunction && em.HasComponent<Edge>(temp.m_Original))
            {
                var old = em.GetComponentData<Edge>(temp.m_Original);
                if (old.m_Start == Node || old.m_End == Node) Arms[temp.m_Original] = road;
            }
            if (Existing)
            {
                var change = Source.Transition;
                bool wide = temp.m_Original == Source.Edge;
                var saved = wide ? change.Wide : change.Narrow;
                if (temp.m_Original != saved.Id || em.GetComponentData<PrefabRef>(road).m_Prefab != saved.Type ||
                    !Same(em.GetComponentData<Curve>(road).m_Bezier, wide ? saved.Axis : NarrowCurve)) return false;
                if (!wide && Realigned && holdFar != (HighwaySection.Degree(em, change.Far) != 1)) return false;
                var actualEnds = em.GetComponentData<Edge>(road);
                if (!EndsAt(em, actualEnds.m_Start, saved.Ends.m_Start) ||
                    !EndsAt(em, actualEnds.m_End, saved.Ends.m_End)) return false;
                if ((wide == Outgoing ? Entering : Leaving) != Entity.Null) return false;
                if (wide == Outgoing) Entering = road;
                else Leaving = road;
                return true;
            }
            if (After != null || em.GetComponentData<PrefabRef>(road).m_Prefab != Prefab) return false;
            var ends = em.GetComponentData<Edge>(road);
            var actual = em.GetComponentData<Curve>(road).m_Bezier;
            var before = em.GetComponentData<Edge>(Source.Edge);
            bool incoming;
            if (Interior)
            {
                if (temp.m_Original != Entity.Null) return false;
                bool first = EndsAt(em, ends.m_End, Anchor) && EndsAt(em, ends.m_Start, before.m_Start);
                bool last = EndsAt(em, ends.m_Start, Anchor) && EndsAt(em, ends.m_End, before.m_End);
                if (!first && !last) return false;
                var expected = MathUtils.Cut(Centre, first ? new float2(0, T) : new float2(T, 1));
                if (!Same(actual, expected)) return false;
                incoming = first != Source.Reversed;
            }
            else
            {
                if (temp.m_Original != Source.Edge || !Same(actual, Retained) ||
                    !EndsAt(em, ends.m_Start, before.m_Start) || !EndsAt(em, ends.m_End, before.m_End)) return false;
                incoming = Outgoing;
            }
            if ((incoming ? Entering : Leaving) != Entity.Null) return false;
            if (incoming) Entering = road;
            else Leaving = road;
            return true;
        }

        internal bool Complete => (After == null || removed) && Junction != Entity.Null && (Entering != Entity.Null || (!Interior && !Outgoing))
            && (Leaving != Entity.Null || (!Interior && Outgoing));

        internal static bool Same(Bezier4x3 actual, Bezier4x3 expected) =>
            math.distance(actual.a, expected.a) < .025f && math.distance(actual.d, expected.d) < .025f &&
            math.distance(actual.b, expected.b) < .05f && math.distance(actual.c, expected.c) < .05f;

        internal static bool EndsAt(EntityManager em, Entity actual, Entity requested) =>
            actual == requested || em.HasComponent<Temp>(actual) &&
                em.GetComponentData<Temp>(actual).m_Original == requested;
    }
}
