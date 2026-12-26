using System;
using System.Collections.Generic;
using Game.Net;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Record one geometry gesture, never a simulation snapshot. A new
    // building, node, road type or curve makes the recorded edit stale.
    internal sealed class MoveRecord
    {
        internal const string Stale = "This road has changed since the move. Its current shape has been kept.";
        internal sealed class Part
        {
            internal readonly MoveFrame Source, Target;
            internal readonly MoveGesture Seed;
            internal int Pivot => Seed.Pivot;

            internal Part(MoveEdit edit)
            {
                // A stiffness edit starts from the *applied* shape. Its
                // solver still uses the original gesture to avoid drift.
                Source = edit.Source;
                Target = edit.Target;
                Seed = edit.Seed;
            }
        }

        internal readonly Part[] Parts;
        internal readonly float3 Delta;
        internal readonly double Stiffness, PreviousStiffness;
        internal bool Elastic => math.lengthsq(Delta) > .000001f && Array.Exists(Parts, p => p.Seed.CanAdjust);

        internal MoveRecord(RoadPlan plan)
        {
            Parts = Array.ConvertAll(plan.Moves, edit => new Part(edit));
            var d = plan.Design;
            Delta = d.Recent?.Delta ?? d.Target - d.Pick.Position;
            Stiffness = d.Stiffness;
            PreviousStiffness = d.Recent?.Stiffness ?? Stiffness;
        }

        internal string Prepare(EntityManager em, TerrainSystem terrain, bool redo, bool anarchy, out RoadPlan plan)
        {
            plan = null;
            var edits = new MoveEdit[Parts.Length];
            for (int i = 0; i < Parts.Length; ++i)
            {
                var p = Parts[i];
                var source = redo ? p.Source : p.Target;
                var run = source.Read(em, p.Pivot);
                if (run == null) return Stale;
                edits[i] = new MoveEdit(source, redo ? p.Target : p.Source, run, p.Seed);
            }
            var design = new NetworkDesign();
            design.RestoreMove(em, edits[0].Run);
            design.Anarchy = anarchy;
            return MoveEdit.Prepare(em, terrain, design, edits, out plan);
        }
    }

    internal sealed partial class NetworkDesign
    {
        // During replay an inserted grip might not exist yet. Use a real
        // endpoint as the validation anchor and check every recorded run.
        internal void RestoreMove(EntityManager em, RoadRun run)
        {
            Mode = WorkMode.Move;
            Clear();
            var c = run.Axis(0);
            Pick = new HighwayPick { First = run.Sections[0], FromEnd = run.Reverse[0],
                Node = run.Start, Out = run.Forward, In = run.Backward, Position = c.a,
                Direction = math.normalizesafe(c.b.xz - c.a.xz),
                BoundaryDegree = HighwaySection.Degree(em, run.Start) };
            Chain = run;
            Placed = true;
        }

        internal void AdjustMove(MoveRecord original)
        {
            Recent = original;
            Adjusting = Placed = true;
        }
    }

    public sealed partial class ConnectTool
    {
        private readonly List<MoveRecord> moves = new List<MoveRecord>();
        private MoveRecord replay, confirming;
        private MoveEdit[] pendingMove;
        private bool replayForward, retuneLast;
        private int moveIndex, confirmDirection;
        internal bool MoveBusy => replay != null || confirming != null || commitOnValidation;
        internal bool CanUndo => moveIndex > 0 && !MoveBusy;
        internal bool CanRedo => moveIndex < moves.Count && !MoveBusy;
        internal bool CanRetune => retuneLast && CanUndo && Design.Pick != null && Design.Spread &&
            (!Design.Placed || Design.Adjusting) && moves[moveIndex - 1].Elastic;
        internal string MoveNote { get; private set; } = "";

        private void ClearMoves()
        {
            moves.Clear();
            Design.Corners.Clear();
            moveIndex = 0;
            pendingMove = null;
            retuneLast = false;
            confirming = replay = null;
            MoveNote = "";
        }

        private void ReplayMove(bool redo)
        {
            if (Design.Mode != WorkMode.Move || Design.Placed || Dragging || Editing ||
                !(redo ? CanRedo : CanUndo)) return;
            Design.Clear();
            RefreshDesign();
            replayForward = redo;
            replay = moves[redo ? moveIndex : moveIndex - 1];
            commitOnValidation = true;
            MoveNote = "";
        }

        private void StartRetune()
        {
            if (!CanRetune || Design.Adjusting) return;
            var last = moves[moveIndex - 1];
            foreach (var p in last.Parts)
                if (p.Target.Read(EntityManager, p.Pivot) == null)
                {
                    MoveNote = MoveRecord.Stale;
                    retuneLast = false;
                    return;
                }
            Design.AdjustMove(last);
        }

        private void DiscardMove()
        {
            dragging = default;
            Design.DiscardMove();
            MoveNote = "";
            RefreshDesign();
        }

        internal void ReleaseMove(bool moved, bool overMap)
        {
            if (!moved || !overMap || Design.Mode != WorkMode.Move || !Design.Placed || Editing ||
                cancelRequested || Dragging || MoveBusy) return;
            // Even a release without a final pointer update must rebuild
            // from the original gesture if the previous preview was invalid.
            if (plan == null) roadChanged = true;
            commitOnValidation = true;
        }

        private void RecordMove()
        {
            pendingMove = plan.Moves;
            confirming = replay ?? new MoveRecord(plan);
            confirmDirection = replay == null ? 0 : replayForward ? 1 : -1;
        }

        // Recreating an edge during Undo gives it a new entity id.
        // Rebind only after finding the exact directed curve, prefab,
        // unchanged outer nodes and complete lane counts on the new route.
        private void ConfirmMove()
        {
            if (confirming == null) return;
            var record = confirming;
            var edits = pendingMove;
            confirming = null;
            pendingMove = null;
            var actual = new RoadRun[edits.Length];
            for (int i = 0; i < edits.Length; ++i)
            {
                var edit = edits[i];
                actual[i] = edit.Target.Read(EntityManager, edit.Pivot, edit.Cut, edit.Added);
                if (actual[i] != null) continue;
                MoveNote = "The game changed the road. Check the move before continuing.";
                retuneLast = false;
                return;
            }
            void Rebind(Entity old, Entity next)
            {
                if (old == Entity.Null || old == next) return;
                foreach (var m in moves)
                foreach (var p in m.Parts)
                {
                    p.Source.ReplaceId(old, next);
                    p.Target.ReplaceId(old, next);
                }
            }
            var selected = new List<HighwayPick>();
            for (int j = 0; j < edits.Length; ++j)
            {
                var edit = edits[j];
                var target = edit.Target;
                for (int i = 0; i < target.Count; ++i)
                {
                    var id = actual[j].Sections[i].Id;
                    Rebind(target.Ids[i], id);
                    target.Ids[i] = id;
                }
                if (edit.Removed == 2) Design.Corners.Remove(edit.Source.Nodes[edit.Pivot]);
                for (int i = 0; i <= target.Count; ++i)
                {
                    var node = actual[j].NodeAt(i);
                    Rebind(target.Nodes[i], node);
                    target.Nodes[i] = node;
                    if (target.Corner[i]) Design.Corners.Add(node);
                    else Design.Corners.Remove(node);
                    // Undoing an insertion removes the only grip.
                    if (edit.Seed.Grips.Length != target.Nodes.Length || !edit.Seed.Grips[i]) continue;
                    if (HighwayPick.TryPick(EntityManager, node, target.Positions[i], WorkMode.Move,
                        config.leftHandTraffic, out var pick, out _))
                    {
                        if (j == 0 && i == edit.Pivot) selected.Insert(0, pick);
                        else selected.Add(pick);
                    }
                }
            }
            if (confirmDirection != 0) moveIndex += confirmDirection;
            else
            {
                moves.RemoveRange(moveIndex, moves.Count - moveIndex);
                moves.Add(record);
                ++moveIndex;
            }
            retuneLast = selected.Count > 0 && moveIndex > 0 &&
                ReferenceEquals(moves[moveIndex - 1].Parts[0].Seed, record.Parts[0].Seed);
            if (Design.Mode == WorkMode.Move)
            {
                Design.SelectNodes(selected.ToArray());
                // Whole-road drags never split the grabbed section. Re-pick
                // the same point along that section after a rigid motion.
                var seed = edits[0].Seed;
                if (seed.Whole && seed.Interior)
                {
                    float3 at = confirmDirection < 0 ? seed.Origin : seed.Origin + record.Delta;
                    var edge = actual[0].Sections[seed.Pivot - 1];
                    if (HighwayPick.TryPick(EntityManager, edge.Id, at, WorkMode.Move, config.leftHandTraffic,
                        out var held, out _, snap: false)) Design.Select(held);
                }
                Design.Stiffness = confirmDirection < 0 ? record.PreviousStiffness : record.Stiffness;
            }
            hoverMove = null;
            MoveNote = "";
#if NOODLE_SMOKE
            Mod.Log.Info($"Move history confirmed {confirmDirection}, position {moveIndex}/{moves.Count}, {selected.Count} grips");
#endif
        }
    }
}
