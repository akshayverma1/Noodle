using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A simple path of existing edges. Storage order is independent of the
    // click order and the driving direction. All edits reuse the original
    // entities, including the nodes between the picks.
    internal sealed class RoadRun
    {
        internal readonly List<HighwaySection> Sections = new List<HighwaySection>();
        internal readonly List<bool> Reverse = new List<bool>();
        internal int Pivot, Forward, Backward;
        internal int[] Degrees;
        internal List<HighwaySection> Branches;
        internal int Insert = -1;
        internal Entity NodeAt(int i) => i == Count ? End : From(i);
        internal int Count => Sections.Count;
        internal Entity Start => From(0);
        internal Entity End => To(Count - 1);
        private Entity From(int i) => Reverse[i] ? Sections[i].Ends.m_End : Sections[i].Ends.m_Start;
        internal Entity To(int i) => Reverse[i] ? Sections[i].Ends.m_Start : Sections[i].Ends.m_End;
        internal Bezier4x3 Axis(int i) => Reverse[i] ? MathUtils.Invert(Sections[i].Axis) : Sections[i].Axis;

        // The selected edge can already have a kink at its boundary. Match
        // the piece that will stay in the city, signed in A-to-B order.
        // At a junction there is no single continuation to follow.
        internal double? BoundaryGrade(EntityManager em, bool first)
        {
            var node = first ? Start : End;
            int degree = HighwaySection.Degree(em, node);
            if (degree == 1) return null;
            int i = first ? 0 : Count - 1;
            var current = Axis(i);
            var v = first ? current.b - current.a : current.d - current.c;
            if (degree == 2)
            {
                var pair = em.GetBuffer<ConnectedEdge>(node, true);
                var other = pair[pair[0].m_Edge == Sections[i].Id ? 1 : 0].m_Edge;
                if (em.HasComponent<Curve>(other) && em.HasComponent<Edge>(other))
                {
                    var c = em.GetComponentData<Curve>(other).m_Bezier;
                    bool ends = em.GetComponentData<Edge>(other).m_End == node;
                    var tangent = ends ? c.d - c.c : c.a - c.b;
                    if (math.lengthsq(tangent.xz) > .000001f &&
                        math.abs((ends ? c.d : c.a).y - (first ? current.a : current.d).y) < .025f)
                        v = first ? tangent : -tangent;
                }
            }
            return 100.0 * v.y / Math.Max(.001, math.length(v.xz));
        }

        private static HighwaySection Next(EntityManager em, Entity node, HighwaySection prior)
        {
            if (HighwaySection.Degree(em, node) != 2) return null;
            var edges = em.GetBuffer<ConnectedEdge>(node, true);
            var next = edges[edges[0].m_Edge == prior.Id ? 1 : 0].m_Edge;
            var road = HighwaySection.Read(em, next, prior.Rail);
            return road?.Type == prior.Type ? road : null;
        }

        private bool Extend(HighwaySection road, bool reverse, bool before, bool moveJoin = false)
        {
            if (road == null || Count >= NativeFit.MaxSegments || Sections.Exists(s => s.Id == road.Id)) return false;
            int f = reverse ? road.Backward : road.Forward, b = reverse ? road.Forward : road.Backward;
            if (Count == 0) { Forward = f; Backward = b; }
            else
            {
                if (Sections[0].Type != road.Type || Forward != f || Backward != b) return false;
                var next = reverse ? MathUtils.Invert(road.Axis) : road.Axis;
                var first = before ? next.d : Axis(Count - 1).d;
                var second = before ? Axis(0).a : next.a;
                // A through node can join offset mouths after a lane change.
                // Only a deliberately selected, degree-two Move node may
                // close that seam. Never propagate a drag through it by proximity.
                if (math.distance(first, second) > .025f &&
                    (!moveJoin || math.abs(first.y - second.y) > .025f ||
                     math.distance(first.xz, second.xz) > road.Width * .5f)) return false;
                var node = before == reverse ? road.Ends.m_End : road.Ends.m_Start;
                if (node == (before ? End : Start)) return false;
            }
            int index = before ? 0 : Count;
            Sections.Insert(index, road);
            Reverse.Insert(index, reverse);
            return true;
        }

        internal static RoadRun Around(EntityManager em, HighwayPick pick, double reach, bool single, bool whole,
            HashSet<Entity> selection = null)
        {
            var run = new RoadRun();
            if (!run.Extend(pick.First, !pick.FromEnd, false)) return null;
            if (pick.Second != null && !run.Extend(pick.Second, pick.Second.Ends.m_End == pick.Node, false, true)) return null;
            run.Pivot = 1;
            if (pick.Interior) run.Insert = 0;
            bool group = selection?.Count > 1;
            if (single && !group) return run;

            // Walk by network connectivity, never by proximity. A deck
            // crossing itself or a tunnel below a road is still one path.
            double range = group || whole || reach == 0 ? double.PositiveInfinity : reach;
            double left = MathUtils.Length(pick.First.Axis.xz), right = pick.Second == null ? 0 : MathUtils.Length(pick.Second.Axis.xz);
            if (pick.Interior)
            {
                left = MathUtils.Length(MathUtils.Cut(run.Axis(0), new float2(0, pick.FromEnd ? pick.T : 1 - pick.T)).xz);
                right = MathUtils.Length(pick.First.Axis.xz) - left;
            }
            bool Visit(bool before, ref double distance)
            {
                if (distance >= range || run.Count + (pick.Interior ? 1 : 0) >= NativeFit.MaxSegments) return false;
                var at = before ? run.Start : run.End;
                var next = Next(em, at, run.Sections[before ? 0 : run.Count - 1]);
                if (next == null || !run.Extend(next, before ? next.Ends.m_Start == at : next.Ends.m_End == at, before,
                    selection?.Contains(at) == true))
                    return false;
                if (before)
                {
                    ++run.Pivot;
                    if (pick.Interior) ++run.Insert;
                }
                distance += MathUtils.Length(next.Axis.xz);
                return true;
            }
            bool walkA = true, walkB = pick.Interior || pick.Second != null;
            while (walkA || walkB)
            {
                if (walkA) walkA = Visit(true, ref left);
                if (walkB) walkB = Visit(false, ref right);
            }
            if (group && !whole && (single || reach > 0))
            {
                // The requested reach starts outside the outermost grips.
                // Keep at least one incident edge on either side, even for
                // Selection mode, to preserve connections to fixed nodes.
                int a = run.Pivot, b = a;
                for (int i = 0; i <= run.Count; ++i)
                    if (selection.Contains(run.NodeAt(i))) { a = Math.Min(a, i); b = Math.Max(b, i); }
                double limit = single ? 0 : reach;
                for (double d = 0; a > 0 && (d == 0 || d < limit);) d += MathUtils.Length(run.Axis(--a).xz);
                for (double d = 0; b < run.Count && (d == 0 || d < limit);) d += MathUtils.Length(run.Axis(b++).xz);
                run.Reverse.RemoveRange(b, run.Count - b);
                run.Sections.RemoveRange(b, run.Count - b);
                run.Reverse.RemoveRange(0, a);
                run.Sections.RemoveRange(0, a);
                run.Pivot -= a;
            }
            return run;
        }

        // Enumerating targets and resolving a click must stop at exactly the
        // same places, including a junction that can be an end but not a bend.
        internal static RoadRun Between(EntityManager em, HighwayPick start, HighwayPick finish, bool allowSingle = false,
            HashSet<Entity> targets = null)
        {
            if (start.Node == finish?.Node || HighwaySection.Degree(em, start.Node) < 1) return null;
            var adjacent = em.GetBuffer<ConnectedEdge>(start.Node, true);
            RoadRun best = null;
            for (int i = 0; i < adjacent.Length; ++i)
            {
                var run = new RoadRun();
                Entity at = start.Node;
                var edge = HighwaySection.ReadStretch(em, adjacent[i].m_Edge, allowSingle, start.First.Track);
                while (edge != null && run.Extend(edge, edge.Ends.m_End == at, false))
                {
                    at = run.End;
                    if (HighwaySection.Degree(em, at) < 1) break;
                    if (allowSingle || run.Count >= 2) targets?.Add(at);
                    if (at == finish?.Node)
                    {
                        if (allowSingle || run.Count >= 2)
                        {
                            if (run.Sections[0].Id == start.First.Id) return run;
                            if (best == null || best.Count > run.Count) best = run;
                        }
                        break;
                    }
                    edge = Next(em, at, edge);
                }
            }
            return best;
        }

        internal bool Current(EntityManager em)
        {
            for (int i = 0; i < Count; ++i)
                if (!Sections[i].Current(em) || (i > 0 && HighwaySection.Degree(em, From(i)) != (Degrees?[i] ?? 2)))
                    return false;
            if (Branches != null)
                foreach (var branch in Branches)
                    if (!branch.Current(em)) return false;
            return true;
        }
    }

    internal sealed partial class NetworkDesign
    {
        private string PrepareRun(EntityManager em, TerrainSystem terrain, out RoadPlan plan)
        {
            plan = null;
            Chain = RoadRun.Between(em, Pick, EndPick);
            if (Chain == null) return "Choose a stretch with at least one node between the ends and no junctions along it.";
            int count = Chain.Count;
            var knots = new LanePose[count + 1];
            var last = Chain.Axis(count - 1);
            for (int i = 0; i <= count; ++i)
            {
                var curve = i == count ? last : Chain.Axis(i);
                float3 p = i == count ? curve.d : curve.a;
                float2 t = math.normalizesafe(i == count ? curve.d.xz - curve.c.xz : curve.b.xz - curve.a.xz);
                knots[i] = new LanePose(p.x, -p.z, p.y, t.x, -t.y);
            }
            double? initial = Chain.BoundaryGrade(em, true);
            double? final = Chain.BoundaryGrade(em, false);
            NativeSegment[] fitted;
            var survey = new LanePose[count][];
            for (int i = 0; i < count; i++) survey[i] = Points(Chain.Axis(i));
            if (!ThroughSolver.TrySmooth(knots, Bend, Eased, EvenGrade, initial, final, out fitted, out _, survey, Smoothing))
                return "This section doubles back too sharply. Pick a shorter stretch or reduce the bend.";
            var courses = new NetCourse[count];
            var originals = new Entity[count];
            var curves = new LanePose[count][];
            var heights = terrain.GetHeightData(true);
            var type = Chain.Sections[0].Type;
            if (!em.HasComponent<PlaceableNetData>(type)) return "Choose an editable road or track.";
            var limit = em.GetComponentData<NetGeometryData>(type).m_ElevationLimit;
            for (int i = 0; i < count; ++i)
            {
                var old = Chain.Sections[i];
                var curve = RoadPlan.Cubic(fitted[i], false);
                curves[i] = Points(curve);
                if (Chain.Reverse[i]) curve = MathUtils.Invert(curve);
                courses[i] = RoadPlan.Course(curve, old.Ends.m_Start, old.Ends.m_End, 0, 1);
                originals[i] = old.Id;
                ElevationProfile.SetOffsets(ref heights, ref courses[i], limit);
            }
            if (!ConnectPath.TryFromBeziers(curves, out Path)) return "Choose a shorter stretch to edit.";
            var range = em.GetComponentData<PlaceableNetData>(type).m_ElevationRange;
            foreach (var p in Path.Points)
            {
                if (Math.Abs(p.Curvature) * Chain.Sections[0].Width * .5 >= 1)
                    return "This turn folds back on itself. Reduce the bend or choose a longer stretch.";
                float3 point = new float3((float)p.X, (float)p.Z, -(float)p.Y);
                float above = point.y - TerrainUtils.SampleHeight(ref heights, point);
                if (!Anarchy && (above < range.min - .05f || above > range.max + .05f))
                    return "Part of the route is too far above or below the ground. Adjust the height.";
            }
            plan = new RoadPlan(type, courses, originals: originals) { Design = this };
            string problem = ElevationProfile.Check(em, terrain, plan, out plan.Separation, Anarchy);
            if (problem != null) { plan = null; return problem; }
            return Chain.Sections[0].Rail ? "Checking track…" : "Checking road…";
        }
    }
}
