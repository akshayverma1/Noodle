using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed class MoveGesture
    {
        internal readonly MoveFrame Before;
        internal readonly int Pivot, Insert;
        internal readonly bool Whole, Single, Interior, NodeOnly;
        internal readonly double? Start, End;
        internal readonly LanePose[] Knots;
        internal readonly double[] Stations;
        internal readonly float3 Origin;
        internal readonly bool[] Grips;
        internal readonly LanePose[][] Survey;
        private readonly bool group;
        internal bool CanAdjust
        {
            get
            {
                if (NodeOnly || Whole || Single) return false;
                for (int i = 0; i < Grips.Length; ++i)
                    if (!Grips[i] && (i > 0 || !Start.HasValue) && (i < Grips.Length - 1 || !End.HasValue)) return true;
                return false;
            }
        }

        // A topology edit uses the same native preview and history as a drag,
        // but never needs an elastic fit or a stiffness adjustment.
        internal MoveGesture(MoveFrame before, float3 origin)
        {
            NodeOnly = true;
            Before = before;
            Origin = origin;
            Pivot = 1;
            Grips = new[] { false, true, false };
        }

        internal MoveGesture(EntityManager em, RoadRun run, NetworkDesign design, HighwayPick pick, HashSet<Entity> selection)
        {
            Before = new MoveFrame(em, run, design.Corners);
            group = selection.Count > 1;
            Origin = pick.Position;
            Interior = pick.Interior;
            Single = !design.Spread && !design.Whole;
            Bezier4x3 first = run.Axis(0), last = run.Axis(run.Count-1);
            double? Grade(Entity at, float3 v) => HighwaySection.Degree(em, at) == 1 ||
                selection.Contains(at) ? (double?)null : 100.0 * v.y / math.max(.001f, math.length(v.xz));
            Start = Grade(run.Start, first.b - first.a);
            End = Grade(run.End, last.d - last.c);
            Whole = design.Whole;
            Pivot = run.Pivot;
            Insert = Whole ? -1 : run.Insert;
            int size = run.Count + (Insert < 0 ? 1 : 2);
            Knots = new LanePose[size];
            Survey = new LanePose[size - 1][];
            Stations = new double[size];
            Grips = new bool[size];
            double s = 0;
            int k = 0;
            void Add(float3 point, float2 tangent, double d)
            {
                var t = math.normalizesafe(tangent, new float2(1,0));
                Knots[k] = new LanePose(point.x, -point.z, point.y, t.x, -t.y);
                Stations[k++] = d;
            }
            for (int i = 0; i < run.Count; i++)
            {
                var c = run.Axis(i);
                var points = NetworkDesign.Points(c);
                Grips[k] = selection.Contains(Before.Nodes[i]);
                Add(Before.Positions[i], c.b.xz - c.a.xz, s);
                if (i == Insert)
                {
                    float t = run.Reverse[i] ? 1 - pick.T : pick.T;
                    Survey[k - 1] = NetworkDesign.Points(MathUtils.Cut(c, new float2(0, t)));
                    Survey[k] = NetworkDesign.Points(MathUtils.Cut(c, new float2(t, 1)));
                    Grips[k] = true;
                    Add(Origin, MathUtils.Tangent(c.xz, t), s + ThroughSolver.MeasureRun(points, t));
                }
                else Survey[k - 1] = points;
                s += ThroughSolver.MeasureRun(points);
            }
            Grips[k] = selection.Contains(Before.Nodes[run.Count]);
            Add(Before.Positions[run.Count], last.d.xz - last.c.xz, s);
        }

        internal string Build(NetworkDesign d, RoadRun run, MoveFrame current, float3 delta, out MoveEdit edit)
        {
            edit = null;
            var goal = current.Count == Knots.Length - 1 ? current.Copy() : current.Copy(Insert);
            if (goal.Count != Knots.Length - 1) return "The number of road sections has changed. Pick the road again.";
            if (Whole || group && Array.TrueForAll(Grips, selected => selected))
            {
                if (Start.HasValue || End.HasValue) return run.Count >= NativeFit.MaxSegments ?
                    "Whole can move up to 128 sections. Use Elastic with a shorter reach." :
                    "An end of this stretch is connected. Select the junction too or use Elastic.";
                for (int i = 0; i <= goal.Count; ++i) goal.Positions[i] = Before.Positions[i] + delta;
                for (int i = 0; i < goal.Count; i++)
                {
                    var old = Before.Axes[i];
                    goal.Axes[i] = new Bezier4x3(old.a + delta, old.b + delta, old.c + delta, old.d + delta);
                }
            }
            else
            {
                bool corner = !group && Pivot > 0 && Pivot < goal.Count && Insert < 0;
                if (corner) goal.Corner[Pivot] = d.Sharp;
                var displacement = new LanePose(delta.x, -delta.z, delta.y, 1, 0);
                if (!ThroughSolver.TryDrag(Knots, Stations, Pivot, displacement, d.Stiffness, Single, goal.Corner,
                    Start.HasValue, End.HasValue, Grips, Survey, goal.Degrees[0] > 1, goal.Degrees[goal.Count] > 1,
                    out var moved, out var parts))
                    return "Two nodes would meet or pass each other. Shorten the drag.";
                for (int i = 0; i < goal.Count; i++) goal.Axes[i] = RoadPlan.Cubic(parts[i], false);
                for (int i = 0; i <= goal.Count; ++i)
                    goal.Positions[i] = new float3((float)moved[i].X, (float)moved[i].Z, -(float)moved[i].Y);
                if (corner && Before.Corner[Pivot] != d.Sharp) SetCorner(goal, Pivot, d.Sharp);
            }
            edit = new MoveEdit(current, goal, run, this);
            return null;
        }

        // Toggling a corner changes only the two handles at the selected
        // node. Keep the far ends and the lengths of both handles intact.
        private static void SetCorner(MoveFrame frame, int pivot, bool sharp)
        {
            ref var left = ref frame.Axes[pivot - 1];
            ref var right = ref frame.Axes[pivot];
            var incoming = math.normalizesafe(left.d.xz - left.a.xz);
            var outgoing = math.normalizesafe(right.d.xz - right.a.xz);
            var common = math.normalizesafe(incoming + outgoing, incoming);
            left.c.xz = left.d.xz - (sharp ? incoming : common) * math.distance(left.c.xz, left.d.xz);
            right.b.xz = right.a.xz + (sharp ? outgoing : common) * math.distance(right.b.xz, right.a.xz);
        }
    }

    internal sealed partial class NetworkDesign
    {
        internal double Stiffness = DefaultStiffness;
        internal bool Whole, Sharp, FreePointer, Adjusting;
        internal HighwayPick[] Selection = Array.Empty<HighwayPick>();
        internal MoveEdit[] MovePreview;
        internal MoveGesture MoveSource => MovePreview?[0].Seed;
        internal MoveFrame Moved => MovePreview?[0].Target;
        internal MoveRecord Recent;
        internal readonly HashSet<Entity> Corners = new HashSet<Entity>();
        internal bool CanMark => Mode == WorkMode.Move && Selection.Length == 1 && Pick?.Second != null && !Whole && !Adjusting;

        internal void SelectNodes(HighwayPick[] nodes)
        {
            if (nodes.Length == 0) { Clear(); return; }
            Select(nodes[0]);
            Selection = nodes;
            Sharp = CanMark && Corners.Contains(Pick.Node);
        }

        internal void DiscardMove()
        {
            if (Recent != null) Stiffness = Recent.Stiffness;
            if (Pick?.Interior == true) Select(Pick);
            else SelectNodes(Selection);
        }

        internal bool SelectionCurrent(EntityManager em)
        {
            foreach (var node in Selection) if (!node.Current(em)) return false;
            return true;
        }

        private string PrepareGesture(EntityManager em, out RoadPlan plan)
        {
            plan = null;
            var edits = new List<MoveEdit>();
            if (Recent != null)
            {
                foreach (var part in Recent.Parts)
                {
                    var run = part.Target.Read(em, part.Pivot);
                    if (run == null) return MoveRecord.Stale;
                    string error = part.Seed.Build(this, run, part.Target, Recent.Delta, out var change);
                    if (error != null) return error;
                    edits.Add(change);
                }
                Chain = edits[0].Run;
                return MoveEdit.Prepare(em, this, edits.ToArray(), out plan);
            }
            if (math.distance(Target, Pick.Position) < .001f && (!CanMark || Sharp == Corners.Contains(Pick.Node)))
                return "Drag the road or change an offset.";
            var selected = new HashSet<Entity>();
            foreach (var node in Selection) selected.Add(node.Node);
            var covered = new HashSet<Entity>();
            var edges = new HashSet<Entity>();
            string Add(HighwayPick node)
            {
                var run = RoadRun.Around(em, node, Reach, !Spread && !Whole, Whole, selected);
                if (run == null) return "Choose a connected road, track or path.";
                foreach (var road in run.Sections)
                    if (!edges.Add(road.Id)) return "The selected stretches overlap. Shorten Move reach or select fewer nodes.";
                for (int i = 0; i <= run.Count; ++i)
                {
                    if (!em.HasComponent<Node>(run.NodeAt(i))) return "An approach changed. Select the junction again.";
                    covered.Add(run.NodeAt(i));
                }
                var seed = new MoveGesture(em, run, this, node, selected);
                string error = seed.Build(this, run, seed.Before, Target - Pick.Position, out var change);
                if (error != null) return error;
                edits.Add(change);
                return null;
            }
            foreach (var node in Pick.Interior ? new[] { Pick } : Selection)
            {
                if (node.Second != null || node.BoundaryDegree <= 1)
                {
                    if (covered.Contains(node.Node)) continue;
                    var error = Add(node);
                    if (error != null) return error;
                    continue;
                }
                // Each selected junction is a shared grip. Follow every
                // approach exactly once, including when two selected
                // junctions are joined by a road. Unselected junctions
                // remain fixed at the end of their respective runs.
                var adjacent = em.GetBuffer<ConnectedEdge>(node.Node, true);
                foreach (var contact in adjacent)
                {
                    if (edges.Contains(contact.m_Edge)) continue;
                    var road = HighwaySection.ReadHeight(em, contact.m_Edge);
                    if (road == null) return "A connection at this junction can’t move.";
                    var error = Add(new HighwayPick { First = road, Node = node.Node,
                        Position = node.Position, FromEnd = road.Ends.m_End == node.Node });
                    if (error != null) return error;
                }
            }
            if (edits.Count == 0) return "Select at least one node.";
            // A run can end at the traversal limit or the closing side of
            // a loop. Never move a selected node with an unplanned arm.
            foreach (var grip in selected)
                foreach (var arm in em.GetBuffer<ConnectedEdge>(grip, true))
                    if (!edges.Contains(arm.m_Edge))
                        return "The selection leaves out an approach. Keep each stretch within 128 sections.";
            Chain = edits[0].Run;
            return MoveEdit.Prepare(em, this, edits.ToArray(), out plan);
        }
    }
}
