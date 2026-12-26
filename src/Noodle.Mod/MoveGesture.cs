using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Simulation;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed class MoveGesture
    {
        internal readonly MoveFrame Before;
        internal readonly int Pivot, Insert;
        internal readonly bool Whole, Single, Interior;
        internal readonly double? Start, End;
        internal readonly LanePose[] Knots;
        internal readonly double[] Stations;
        internal readonly float3 Origin;
        internal readonly bool[] Grips;
        private readonly bool group;
        internal bool CanAdjust
        {
            get
            {
                if (Whole || Single) return false;
                for (int i = 0; i < Grips.Length; ++i)
                    if (!Grips[i] && (i > 0 || !Start.HasValue) && (i < Grips.Length - 1 || !End.HasValue)) return true;
                return false;
            }
        }

        internal MoveGesture(EntityManager em, RoadRun run, NetworkDesign design, HighwayPick pick, HashSet<Entity> selection)
        {
            Before = new MoveFrame(em, run, design.Corners);
            group = selection.Count > 1;
            Origin = pick.Position;
            Interior = pick.Interior;
            Single = !design.Spread && !design.Whole;
            Bezier4x3 first = run.Axis(0), last = run.Axis(run.Count-1);
            double? Grade(Entity at, float3 v) => HighwaySection.Degree(em, at) == 1 ? (double?)null :
                100.0 * v.y / math.length(v.xz);
            Start = Grade(run.Start, first.b - first.a);
            End = Grade(run.End, last.d - last.c);
            Whole = design.Whole;
            Pivot = run.Pivot;
            Insert = Whole ? -1 : run.Insert;
            int size = run.Count + (Insert < 0 ? 1 : 2);
            Knots = new LanePose[size];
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
                Add(Grips[k] ? Before.Positions[i] : c.a, c.b.xz - c.a.xz, s);
                if (i == Insert)
                {
                    float t = run.Reverse[i] ? 1 - pick.T : pick.T;
                    Grips[k] = true;
                    Add(Origin, MathUtils.Tangent(c.xz, t), s + ThroughSolver.MeasureRun(points, t));
                }
                s += ThroughSolver.MeasureRun(points);
            }
            Grips[k] = selection.Contains(Before.Nodes[run.Count]);
            Add(Grips[k] ? Before.Positions[run.Count] : last.d, last.d.xz - last.c.xz, s);
        }

        internal string Build(NetworkDesign d, RoadRun run, MoveFrame current, float3 delta, out MoveEdit edit)
        {
            edit = null;
            var goal = current.Count == Knots.Length - 1 ? current.Copy() : current.Copy(Insert);
            if (goal.Count != Knots.Length - 1) return "The number of road sections has changed. Pick the road again.";
            if (Whole || group && Array.TrueForAll(Grips, selected => selected))
            {
                if (Start.HasValue || End.HasValue) return "This road is attached at one end. Use Elastic to keep the junction in place.";
                for (int i = 0; i <= goal.Count; ++i) goal.Positions[i] = Before.Positions[i] + delta;
                for (int i = 0; i < goal.Count; i++)
                {
                    var old = Before.Axes[i];
                    goal.Axes[i] = new Bezier4x3(old.a + delta, old.b + delta, old.c + delta, old.d + delta);
                }
            }
            else
            {
                if (!group && Pivot > 0 && Pivot < goal.Count) goal.Corner[Pivot] = d.Sharp;
                var at = Origin + delta;
                var target = new LanePose(at.x, -at.z, at.y, 1, 0);
                if (!ThroughSolver.TryElastic(Knots, Stations, Pivot, target, d.Stiffness, Single, goal.Corner,
                    Start, End, out var parts, group ? Grips : null))
                    return "That drag would fold the road. Lower the stiffness or pull a shorter distance.";
                for (int i = 0; i < goal.Count; i++) goal.Axes[i] = RoadPlan.Cubic(parts[i], false);
                for (int i = 0; i <= goal.Count; ++i)
                {
                    // Fixed junctions can sit off the centreline.
                    if (i == 0 && Start.HasValue || i == goal.Count && End.HasValue) continue;
                    goal.Positions[i] = i == goal.Count ? goal.Axes[i - 1].d : goal.Axes[i].a;
                }
            }
            edit = new MoveEdit(current, goal, run, this);
            return null;
        }
    }

    internal sealed partial class NetworkDesign
    {
        internal double Stiffness = 45;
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

        private string PrepareGesture(EntityManager em, TerrainSystem terrain, out RoadPlan plan)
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
                return MoveEdit.Prepare(em, terrain, this, edits.ToArray(), out plan);
            }
            if (math.distance(Target, Pick.Position) < .001f && (!CanMark || Sharp == Corners.Contains(Pick.Node)))
                return "Drag the road or change an offset.";
            var selected = new HashSet<Entity>();
            foreach (var node in Selection) selected.Add(node.Node);
            var covered = new HashSet<Entity>();
            var edges = new HashSet<Entity>();
            foreach (var node in Pick.Interior ? new[] { Pick } : Selection)
            {
                if (covered.Contains(node.Node)) continue;
                var run = RoadRun.Around(em, node, Reach, !Spread && !Whole, Whole, selected);
                if (run == null) return "Choose a continuous section of road or track.";
                foreach (var road in run.Sections)
                    if (!edges.Add(road.Id)) return "The selected stretches overlap. Shorten Move reach or select fewer nodes.";
                for (int i = 0; i <= run.Count; ++i) covered.Add(run.NodeAt(i));
                var seed = new MoveGesture(em, run, this, node, selected);
                string error = seed.Build(this, run, seed.Before, Target - Pick.Position, out var change);
                if (error != null) return error;
                edits.Add(change);
            }
            if (edits.Count == 0) return "Select at least one node.";
            Chain = edits[0].Run;
            return MoveEdit.Prepare(em, terrain, this, edits.ToArray(), out plan);
        }
    }
}
