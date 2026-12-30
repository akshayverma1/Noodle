using System;
using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Record one geometry gesture, never a simulation snapshot. A new
    // building, node, road type or curve makes the recorded edit stale.
    internal sealed class MoveRecord : EditRecord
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
        internal readonly string Description;
        internal bool Elastic => math.lengthsq(Delta) > .000001f && Array.Exists(Parts, p => p.Seed.CanAdjust);

        internal MoveRecord(RoadPlan plan)
        {
            Parts = Array.ConvertAll(plan.Moves, edit => new Part(edit));
            var d = plan.Design;
            Description = d.NodeEdit == NodeAction.Add ? "Add node" :
                d.NodeEdit == NodeAction.Remove ? "Remove node" :
                d.NodeEdit == NodeAction.Slide ? (Parts.Length > 1 ? "Slide junction" : "Slide node") :
                d.Adjusting ? "Stiffness change" : "Move";
            Delta = d.Recent?.Delta ?? d.Target - d.Pick.Position;
            Stiffness = d.Stiffness;
            PreviousStiffness = d.Recent?.Stiffness ?? Stiffness;
        }

        internal override WorkMode Mode => WorkMode.Move;

        internal override void ReplaceId(Entity old, Entity next)
        {
            foreach (var p in Parts)
            {
                p.Source.ReplaceId(old, next);
                p.Target.ReplaceId(old, next);
            }
        }

        internal override string Prepare(EntityManager em, bool redo, bool anarchy, out RoadPlan plan)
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
            return MoveEdit.Prepare(em, design, edits, out plan, replay: true);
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
        private readonly List<EditRecord> history = new List<EditRecord>();
        private EditRecord replay, confirming;
        private MoveEdit[] pendingMove;
        private bool replayForward, retuneLast;
        private int historyIndex, confirmDirection;
        internal bool MoveBusy => replay != null || confirming != null || commitOnValidation;
        internal bool CanUndo => historyIndex > 0 && !MoveBusy;
        internal bool CanRedo => historyIndex < history.Count && !MoveBusy;
        internal bool CanRetune => retuneLast && CanUndo && Design.Pick != null && Design.Spread &&
            (!Design.Placed || Design.Adjusting) && history[historyIndex - 1] is MoveRecord move && move.Elastic;
        internal string MoveNote { get; private set; } = "";
        private string historyNotice;
        private float historyNoticeUntil;
        internal string HistoryNotice => UnityEngine.Time.realtimeSinceStartup < historyNoticeUntil ? historyNotice : "";

        private void ClearHistory()
        {
            history.Clear();
            historyNoticeUntil = 0;
            Design.Corners.Clear();
            historyIndex = 0;
            pendingMove = null;
            retuneLast = false;
            confirming = replay = null;
            MoveNote = "";
        }

        internal bool HistoryTool => Design.Mode == WorkMode.Connect || Design.Mode == WorkMode.Move ||
            Design.Mode == WorkMode.Smooth || Design.Mode == WorkMode.Slope || Design.Mode == WorkMode.SuperNode;

        private void ReplayEdit(bool redo)
        {
            if (!HistoryTool || Design.Mode == WorkMode.Move && Design.Placed || Dragging || Editing ||
                !(redo ? CanRedo : CanUndo)) return;
            var record = history[redo ? historyIndex : historyIndex - 1];
            Replacing = Repick.None;
            Session.Reset();
            if (Design.Mode != record.Mode)
            {
                Design.Switch(record.Mode);
                ApplyPreferences();
            }
            else Design.Clear();
            retuneLast = false;
            hoverMove = null;
            RefreshDesign();
            replayForward = redo;
            replay = record;
            commitOnValidation = true;
            MoveNote = "";
        }

        private void StartRetune()
        {
            if (!CanRetune || Design.Adjusting) return;
            var last = (MoveRecord)history[historyIndex - 1];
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
            nodePress = nodeHover = null;
            if (Design.NodeEdit != NodeAction.Move) Design.Clear();
            else Design.DiscardMove();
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

        private void RecordEdit()
        {
            if (replay != null) FrameHistoryEdit(plan);
            pendingMove = plan.Moves;
            confirming = replay ?? (plan.Junction ? (EditRecord)new JunctionRecord(EntityManager, plan, geometry) :
                plan.Start != null ? (EditRecord)new ConnectRecord(EntityManager, plan, geometry) :
                plan.RunCuts != null ? new RunCutRecord(EntityManager, plan, geometry) :
                pendingMove == null ? (EditRecord)new RunRecord(EntityManager, plan) : new MoveRecord(plan));
            confirmDirection = replay == null ? 0 : replayForward ? 1 : -1;
        }

        // Recreating an edge during Undo gives it a new entity id.
        // Rebind only after finding the exact directed curve, prefab,
        // and unchanged connection counts on the new route.
        private void ConfirmEdit()
        {
            if (confirming == null) return;
            var pending = confirming;
            var edits = pendingMove;
            confirming = null;
            pendingMove = null;
            void RestoreRunPreview()
            {
                ApplyPreferences();
                BuildStatus = "";
                // Undo restores the selected geometry, but the replay plan is
                // gone. Validate a new Smooth proposal against the live edges.
                if (confirmDirection < 0 && Design.Mode == WorkMode.Smooth) RefreshDesign();
            }
            void Advance()
            {
                if (confirmDirection != 0)
                {
                    historyIndex += confirmDirection;
                    string edit = pending is MoveRecord move ? move.Description :
                        pending.Mode == WorkMode.Slope ? "Slope change" :
                        pending.Mode == WorkMode.Smooth ? "Curve smoothing" : "Connection";
                    historyNotice = (confirmDirection < 0 ? "Undo: " : "Redo: ") + edit;
                    historyNoticeUntil = UnityEngine.Time.realtimeSinceStartup + 2.3f;
                }
                else
                {
                    historyNoticeUntil = 0;
                    history.RemoveRange(historyIndex, history.Count - historyIndex);
                    history.Add(pending);
                    ++historyIndex;
                }
            }

            if (pending is TopologyRecord change)
            {
                retuneLast = false;
                if (!change.Capture(EntityManager, confirmDirection >= 0, Rebind))
                {
                    MoveNote = change is RunCutRecord ?
                        "The built route changed. Noodle couldn’t record it for undo." :
                        "The built connection changed. Noodle couldn’t record it for undo.";
                    Mod.Log.Warn(MoveNote);
                    return;
                }
                Advance();
                if (change is RunCutRecord changedRun && confirmDirection != 0 && Design.Mode == change.Mode)
                {
                    changedRun.Select(EntityManager, Design, confirmDirection > 0, Highways);
                    RestoreRunPreview();
                }
                MoveNote = "";
                return;
            }
            if (pending is RunRecord route)
            {
                retuneLast = false;
                var run = route.Capture(EntityManager, confirmDirection >= 0, Rebind, out var issue);
                if (run == null)
                {
                    MoveNote = issue;
                    Mod.Log.Warn(issue);
                    return;
                }
                Advance();
                if (confirmDirection != 0 && Design.Mode == route.Mode)
                {
                    route.Select(EntityManager, Design, run, Highways);
                    RestoreRunPreview();
                }
                MoveNote = "";
                return;
            }
            var record = (MoveRecord)pending;
            var actual = new RoadRun[edits.Length];
            for (int i = 0; i < edits.Length; ++i)
            {
                var edit = edits[i];
                actual[i] = edit.Target.Read(EntityManager, edit.Pivot, edit.Cut, edit.Added, confirming: true);
                if (actual[i] != null) continue;
                MoveNote = "The game changed the road. Check the move before continuing.";
                retuneLast = false;
                return;
            }
            void Rebind(Entity old, Entity next)
            {
                if (old == Entity.Null || old == next) return;
                foreach (var m in history) m.ReplaceId(old, next);
            }
            var selected = new List<HighwayPick>();
            var grips = new HashSet<Entity>();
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
                    // After every directed curve and connection has matched,
                    // save the game's centre for selection and strict replay.
                    target.Positions[i] = EntityManager.GetComponentData<Node>(node).m_Position;
                    if (target.Corner[i]) Design.Corners.Add(node);
                    else Design.Corners.Remove(node);
                    // Undoing an insertion removes the only grip.
                    if (edit.Seed.Grips.Length != target.Nodes.Length || !edit.Seed.Grips[i] || !grips.Add(node)) continue;
                    if (HighwayPick.TryPick(EntityManager, node, target.Positions[i], WorkMode.Move,
                        config.leftHandTraffic, out var pick, out _))
                    {
                        if (j == 0 && i == edit.Pivot) selected.Insert(0, pick);
                        else selected.Add(pick);
                    }
                }
            }
            Advance();
            retuneLast = !edits[0].Seed.NodeOnly && selected.Count > 0 && historyIndex > 0 && history[historyIndex - 1] is MoveRecord previous &&
                ReferenceEquals(previous.Parts[0].Seed, record.Parts[0].Seed);
            if (Design.Mode == WorkMode.Move && !edits[0].Seed.NodeOnly)
            {
                Design.Whole = edits[0].Seed.Whole;
                Design.Spread = !Design.Whole && !edits[0].Seed.Single;
                Design.SelectNodes(selected.ToArray());
                // A rigid motion and an undone insertion both leave the grip
                // between nodes. Re-pick that point on the surviving edge.
                var seed = edits[0].Seed;
                if (seed.Interior && (seed.Whole || edits[0].Removed == 2))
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
            Mod.Log.Info($"Move history confirmed {confirmDirection}, position {historyIndex}/{history.Count}, {selected.Count} grips");
#endif
        }
    }
}
