using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal abstract class EditRecord
    {
        internal abstract WorkMode Mode { get; }
        internal abstract void ReplaceId(Entity old, Entity next);
        internal abstract string Prepare(EntityManager em, bool redo, bool anarchy, out RoadPlan plan);
    }

    // Slope or Smooth can change several sections in one edit. The proposal is in
    // selection order (followed by the branches), even on reversed roads.
    internal sealed class RunCutRecord : TopologyRecord
    {
        internal override WorkMode Mode { get; }
        private readonly bool followEdge;
        private readonly bool[] reverse;
        private readonly RunCuts cuts;

        internal RunCutRecord(EntityManager em, RoadPlan plan, PreviewGeometry preview)
        {
            Mode = plan.Design.Mode;
            cuts = plan.RunCuts;
            followEdge = plan.Design.EndPick.FollowEdge;
            var run = plan.Design.Chain;
            reverse = run.Reverse.ToArray();
            foreach (var road in run.Sections) before.Add(new Section(em, road.Id));
            if (run.Branches != null)
                foreach (var branch in run.Branches) before.Add(new Section(em, branch.Id));
            for (int i = 0; i < preview.Count; ++i) AddPreview(em, preview.Roads[i]);
        }

        internal void Select(EntityManager em, NetworkDesign design, bool applied, HighwayCatalog catalog = null)
        {
            var frame = applied ? after : before;
            int count = applied ? cuts.Count : reverse.Length;
            var run = new RoadRun { Degrees = new int[count + 1] };
            for (int i = 0; i < frame.Count; ++i)
            {
                var edge = HighwaySection.ReadHeight(em, frame[i].Id);
                if (i >= count) (run.Branches ??= new List<HighwaySection>()).Add(edge);
                else
                {
                    run.Sections.Add(edge);
                    run.Reverse.Add(reverse[applied ? cuts.Source(i) : i]);
                }
            }
            for (int i = 0; i <= count; ++i) run.Degrees[i] = HighwaySection.Degree(em, run.NodeAt(i));
            RunRecord.Select(em, design, run, Mode, followEdge, catalog);
        }

        internal override string Prepare(EntityManager em, bool redo, bool anarchy, out RoadPlan plan)
        {
            plan = RestoreFrame(em, redo);
            if (plan == null) return "This route has changed since the edit. Its current shape has been kept.";
            plan.Design = new NetworkDesign { Anarchy = anarchy };
            Select(em, plan.Design, !redo);
            plan.RunCuts = redo ? cuts : cuts.Inverse();
            plan.Heights = HeightEdits.For(em, plan);
            return "Checking the recorded edit…";
        }
    }

    // Slope and Smooth relocate existing sections. Record the directed
    // cubics and the logical node centres separately, including side roads.
    // Replaying the solver would fit a different curve on every undo.
    internal sealed class RunRecord : EditRecord
    {
        internal override WorkMode Mode { get; }
        private readonly Entity[] ids, types;
        private readonly bool[] reverse;
        private readonly int[] degrees;
        private readonly NetCourse[] before, after;
        private readonly bool followEdge;

        internal RunRecord(EntityManager em, RoadPlan plan)
        {
            var design = plan.Design;
            Mode = design.Mode;
            followEdge = design.EndPick.FollowEdge;
            reverse = design.Chain.Reverse.ToArray();
            ids = (Entity[])plan.Originals.Clone();
            types = new Entity[ids.Length];
            degrees = new int[2 * ids.Length];
            before = new NetCourse[ids.Length];
            after = (NetCourse[])plan.Courses.Clone();
            for (int i = 0; i < ids.Length; ++i)
            {
                types[i] = plan.TypeAt(i);
                var edge = em.GetComponentData<Edge>(ids[i]);
                degrees[2*i] = HighwaySection.Degree(em, edge.m_Start);
                degrees[2*i+1] = HighwaySection.Degree(em, edge.m_End);
                before[i] = Snapshot(em, ids[i], edge);
            }
        }

        private static NetCourse Snapshot(EntityManager em, Entity id, Edge edge)
        {
            var c = RoadPlan.Course(em.GetComponentData<Curve>(id).m_Bezier, edge.m_Start, edge.m_End, 0, 1);
            c.m_StartPosition.m_Position = em.GetComponentData<Node>(edge.m_Start).m_Position;
            c.m_EndPosition.m_Position = em.GetComponentData<Node>(edge.m_End).m_Position;
            return c;
        }

        // Only the first update after Apply may adopt native geometry. At
        // switches the game can adjust the handles or the node centre after
        // the preview. Require the same directed graph, including every
        // side arm. Later undo/redo requests still use the strict Read.
        internal RoadRun Capture(EntityManager em, bool applied, System.Action<Entity, Entity> rebind, out string issue)
        {
            var expected = applied ? after : before;
            var actual = new NetCourse[ids.Length];
            var resolved = new Entity[ids.Length];
            var seen = new HashSet<Entity>();
            for (int i = 0; i < ids.Length; ++i)
            {
                var a = expected[i].m_StartPosition.m_Entity;
                var b = expected[i].m_EndPosition.m_Entity;
                issue = $"Section {i + 1} changed connections while applying {Mode}. Undo could not be recorded.";
                if (!em.HasComponent<Node>(a) || !em.HasComponent<Node>(b) ||
                    HighwaySection.Degree(em, a) != degrees[2*i] || HighwaySection.Degree(em, b) != degrees[2*i+1]) return null;
                bool SameSection(HighwaySection s) => s != null && s.Type == types[i] &&
                    s.Ends.m_Start == a && s.Ends.m_End == b;
                var id = ids[i];
                if (!em.Exists(id) || em.HasComponent<Deleted>(id))
                {
                    // Only rebind a regenerated edge if it has a unique
                    // directed match on the original nodes and curve.
                    id = Entity.Null;
                    foreach (var link in em.GetBuffer<ConnectedEdge>(a, true))
                    {
                        var candidate = HighwaySection.ReadHeight(em, link.m_Edge);
                        if (!SameSection(candidate) || !JoinPoint.Same(candidate.Axis, expected[i].m_Curve)) continue;
                        if (id != Entity.Null) return null;
                        id = candidate.Id;
                    }
                    if (id == Entity.Null) return null;
                }
                var section = HighwaySection.ReadHeight(em, id);
                if (!SameSection(section) || !seen.Add(id)) return null;
                resolved[i] = id;
                actual[i] = Snapshot(em, id, section.Ends);
            }
            for (int i = 0; i < ids.Length; ++i)
            {
                if (ids[i] != resolved[i])
                {
                    rebind(ids[i], resolved[i]);
                    ids[i] = resolved[i];
                }
                expected[i] = actual[i];
            }
            issue = "";
            return Read(em, applied);
        }

        internal override void ReplaceId(Entity old, Entity next)
        {
            void Update(ref CoursePos at)
            {
                if (at.m_Entity == old) at.m_Entity = next;
            }
            for (int i = 0; i < ids.Length; ++i)
            {
                if (ids[i] == old) ids[i] = next;
                Update(ref before[i].m_StartPosition);
                Update(ref before[i].m_EndPosition);
                Update(ref after[i].m_StartPosition);
                Update(ref after[i].m_EndPosition);
            }
        }

        internal RoadRun Read(EntityManager em, bool applied)
        {
            var frame = applied ? after : before;
            var run = new RoadRun { Degrees = new int[reverse.Length + 1] };
            bool Match(Entity node, CoursePos at, int degree) => node == at.m_Entity &&
                HighwaySection.Degree(em, node) == degree &&
                math.distance(em.GetComponentData<Node>(node).m_Position, at.m_Position) < .025f;
            for (int i = 0; i < frame.Length; ++i)
            {
                var edge = HighwaySection.ReadHeight(em, ids[i]);
                var c = frame[i];
                if (edge == null || edge.Type != types[i] || !JoinPoint.Same(edge.Axis, c.m_Curve) ||
                    !Match(edge.Ends.m_Start, c.m_StartPosition, degrees[2*i]) ||
                    !Match(edge.Ends.m_End, c.m_EndPosition, degrees[2*i+1])) return null;
                if (i < reverse.Length)
                {
                    run.Sections.Add(edge);
                    run.Reverse.Add(reverse[i]);
                    run.Degrees[i] = degrees[2*i + (reverse[i] ? 1 : 0)];
                    run.Degrees[i+1] = degrees[2*i + (reverse[i] ? 0 : 1)];
                }
                else (run.Branches ??= new List<HighwaySection>()).Add(edge);
            }
            return run;
        }

        internal void Select(EntityManager em, NetworkDesign design, RoadRun run, HighwayCatalog catalog = null) =>
            Select(em, design, run, Mode, followEdge, catalog);

        internal static void Select(EntityManager em, NetworkDesign design, RoadRun run, WorkMode mode,
            bool followEdge, HighwayCatalog catalog = null)
        {
            HighwayPick Endpoint(bool first)
            {
                int i = first ? 0 : run.Count - 1;
                var edge = run.Sections[i];
                var node = first ? run.Start : run.End;
                bool fromEnd = edge.Ends.m_End == node;
                return new HighwayPick { First = edge, FromEnd = fromEnd, Node = node, T = fromEnd ? 1 : 0,
                    FollowEdge = !first && followEdge, BoundaryDegree = run.Degrees[first ? 0 : run.Count],
                    Position = em.GetComponentData<Node>(node).m_Position,
                    Direction = math.normalizesafe(fromEnd ? edge.Axis.d.xz - edge.Axis.c.xz : edge.Axis.a.xz - edge.Axis.b.xz) };
            }
            design.Switch(mode);
            design.Select(Endpoint(true));
            design.Select(Endpoint(false));
            design.Chain = run;
            // The internal validation plan needs just the picks and chain.
            if (catalog == null) return;
            if (mode == WorkMode.Smooth) design.SmoothGuide = run.SurveyMedians(em, catalog, out _);
            var curves = new LanePose[run.Count][];
            for (int i = 0; i < curves.Length; ++i)
                curves[i] = NetworkDesign.Points(design.SmoothGuide?[i] ?? run.Axis(i));
            design.Path = ConnectPath.ExistingProfile(curves);
            if (mode != WorkMode.Slope) return;
            design.Stations = new double[run.Count + 1];
            for (int i = 0; i < run.Count; ++i)
                design.Stations[i+1] = design.Stations[i] + MathUtils.Length(run.Axis(i).xz);
            design.Slope = new SlopeProfile(design.Stations, run.Axis(0).a.y, run.Axis(run.Count - 1).d.y,
                run.BoundaryGrade(em, true) ?? 0, run.BoundaryGrade(em, false) ?? 0);
        }

        internal override string Prepare(EntityManager em, bool redo, bool anarchy, out RoadPlan plan)
        {
            plan = null;
            var source = Read(em, !redo);
            if (source == null) return "This route has changed since the edit. Its current shape has been kept.";
            var design = new NetworkDesign { Anarchy = anarchy };
            Select(em, design, source);
            var courses = (NetCourse[])(redo ? after : before).Clone();
            for (int i = 0; i < courses.Length; ++i)
                ElevationProfile.KeepOffsets(em, ref courses[i], ids[i]);
            plan = new RoadPlan(types[0], courses, types: types, originals: ids) { Design = design };
            plan.Heights = HeightEdits.For(em, plan);
            return "Checking the recorded edit…";
        }
    }
}
