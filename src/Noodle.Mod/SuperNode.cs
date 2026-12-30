using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Color = UnityEngine.Color;

namespace Noodle.Mod
{
    // A logical junction can have several distinct physical mouths. Retain
    // each arm's cubic, prefab, upgrades and structure at its own mouth.
    // Only the CoursePos shared by GenerateNodes moves to the first pick.
    internal sealed class SuperNode
    {
        internal readonly List<Entity> Nodes = new List<Entity>();
        internal readonly List<Entity> Arms = new List<Entity>();
        internal bool Separate, Level;
        internal float Gap = 12;
        internal bool Ready => Separate ? Nodes.Count == 1 : Nodes.Count >= 2;

        internal void Clear()
        {
            Nodes.Clear();
            Arms.Clear();
        }

        internal bool Back()
        {
            var list = Arms.Count > 0 ? Arms : Nodes;
            if (list.Count == 0) return false;
            list.RemoveAt(list.Count - 1);
            return true;
        }

        internal void Edit(string command)
        {
            if (command == "joinNodes" || command == "splitNodes")
            {
                Separate = command == "splitNodes";
                Clear();
            }
            else if (command == "junctionLevel") Level = true;
            else if (command == "junctionGrade") Level = false;
            else if (DesignValue.Read(command, out var name, out double value) && name == "mouthGap" && value >= 0)
                Gap = (float)value;
            else if (command == "mouthGap+") Gap += 1;
            else if (command == "mouthGap-") Gap = math.max(0, Gap - 1);
        }

        internal void Toggle(Entity id, bool arm)
        {
            var selection = arm ? Arms : Nodes;
            if (!selection.Remove(id)) selection.Add(id);
            if (!arm) Arms.Clear();
        }

        internal string Prepare(EntityManager em, out RoadPlan plan)
        {
            plan = null;
            if (!Ready) return "";
            var selected = new HashSet<Entity>(Nodes);
            var seen = new HashSet<Entity>();
            var removed = new List<TopologyRecord.Section>();
            var kept = new List<TopologyRecord.Section>();
            var mouths = new List<float3>();
            foreach (var node in Nodes)
            {
                if (HighwaySection.Degree(em, node) <= 0) return "Choose an existing node on a road, track or path.";
                foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                {
                    var id = link.m_Edge;
                    if (!seen.Add(id)) continue;
                    if (!HighwaySection.HeightEdge(em, id)) return "One approach can’t be edited with this tool.";
                    var part = new TopologyRecord.Section(em, id);
                    removed.Add(part);
                    bool start = selected.Contains(part.Start);
                    if (start && selected.Contains(part.End)) continue;
                    kept.Add(part);
                    mouths.Add(start ? part.Course.m_Curve.a : part.Course.m_Curve.d);
                }
            }
            if (kept.Count < 2) return "Choose nodes with at least two outside approaches.";
            var centre = em.GetComponentData<Node>(Nodes[0]).m_Position;
            var locations = new List<float3>();
            var courses = new NetCourse[kept.Count];
            var types = new Entity[kept.Count];
            bool manual = Separate && Arms.Count > 0;
            float3? branch = null;
            if (manual && (Arms.Count >= kept.Count || Arms.Exists(id => !kept.Exists(part => part.Id == id))))
                return "Select the approaches to detach and leave at least one at the junction.";
            for (int i = 0; i < kept.Count; ++i)
            {
                var part = kept[i];
                types[i] = part.Type;
                var course = part.Course;
                bool start = selected.Contains(part.Start);
                // Work outward for either direction of travel. For a regular
                // node without offsets, trim the chosen arms along the existing
                // curve. An offset mouth already contains its own split point.
                var c = start ? course.m_Curve : MathUtils.Invert(course.m_Curve);
                var point = centre;
                if (Separate && !manual)
                {
                    point = mouths[i];
                    foreach (var at in locations)
                        if (math.distance(at, point) < .25f) { point = at; break; }
                }
                else if (manual && Arms.Contains(part.Id))
                {
                    if (math.distance(c.a, centre) < .25f && Gap > 0)
                    {
                        if (Gap >= course.m_Length) return "Reduce the gap to leave room on the selected approach.";
                        float low = 0, high = 1;
                        for (int k = 0; k < 15; ++k)
                        {
                            float t = (low + high) * .5f;
                            if (MathUtils.Length(MathUtils.Cut(c, new float2(0, t))) < Gap) low = t;
                            else high = t;
                        }
                        c = MathUtils.Cut(c, new float2(high, 1));
                    }
                    branch ??= c.a;
                    point = branch.Value;
                }
                else if (!Separate && Level) c.a.y = c.b.y = centre.y;
                if (!locations.Contains(point)) locations.Add(point);
                var pos = start ? course.m_StartPosition : course.m_EndPosition;
                pos.m_Entity = Entity.Null;
                pos.m_Position = point;
                pos.m_Rotation = NetUtils.GetNodeRotation(start ? c.b - c.a : c.a - c.b);
                if (start) course.m_StartPosition = pos;
                else course.m_EndPosition = pos;
                course.m_Curve = start ? c : MathUtils.Invert(c);
                course.m_Length = MathUtils.Length(c);
                courses[i] = course;
            }
            if (Separate && locations.Count < 2)
                return "Click the approaches to detach and set a gap.";
            plan = new RoadPlan(types[0], courses, types: types, originals: new Entity[kept.Count])
            { Remove = removed, Restore = kept, Junction = true };
            return Separate ? "Checking the separated approaches…" : "Checking the combined junction…";
        }
    }

    internal sealed class JunctionRecord : TopologyRecord
    {
        internal override WorkMode Mode => WorkMode.SuperNode;

        internal JunctionRecord(EntityManager em, RoadPlan plan, PreviewGeometry preview)
        {
            before.AddRange(plan.Remove);
            for (int i = 0; i < preview.Count; ++i) AddPreview(em, preview.Roads[i]);
        }

        internal override string Prepare(EntityManager em, bool redo, bool anarchy, out RoadPlan plan)
        {
            plan = RestoreFrame(em, redo);
            if (plan != null) plan.Junction = true;
            return plan == null ? "The junction has changed. Your later edits were kept." : "Restoring the junction…";
        }
    }

    internal sealed partial class NetworkDesign
    {
        internal readonly SuperNode Junction = new SuperNode();
    }

    public sealed partial class ConnectTool
    {
        private JobHandle UpdateJunction(JobHandle deps)
        {
            var junction = Design.Junction;
            Entity hover = Entity.Null;
            bool arm = false;
            Hint = "";
            if (OverMap && !Editing && GetRaycastResult(out Entity entity, out RaycastHit hit))
            {
                if (EntityManager.HasComponent<Temp>(entity))
                    entity = EntityManager.GetComponentData<Temp>(entity).m_Original;
                if (junction.Separate && junction.Nodes.Count == 1 && EntityManager.HasComponent<Edge>(entity))
                {
                    var ends = EntityManager.GetComponentData<Edge>(entity);
                    arm = ends.m_Start == junction.Nodes[0] || ends.m_End == junction.Nodes[0];
                }
                if (arm) hover = entity;
                else if (EntityManager.HasComponent<Node>(entity)) hover = entity;
                else HighwaySection.TryNearestEnd(EntityManager, entity, hit.m_HitPosition, out hover, out _, out _);
                if (!arm && HighwaySection.Degree(EntityManager, hover) <= 0) hover = Entity.Null;
                if (hover != Entity.Null)
                {
                    Hint = arm ? "Click to include or exclude this approach." :
                        junction.Nodes.Contains(hover) ? "Click to deselect this node." :
                        junction.Separate ? "Select this junction." : "Include this node in the junction.";
                    if (pressed)
                    {
                        if (!arm && junction.Separate && !junction.Nodes.Contains(hover)) junction.Clear();
                        junction.Toggle(hover, arm);
                        RefreshDesign();
                    }
                }
            }
            deps = UpdatePlan(deps);
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            var lift = new float3(0, .6f, 0);
            var selected = new Color(.13f, .83f, 1);
            void Mark(Entity id, Color color)
            {
                if (EntityManager.HasComponent<Node>(id))
                    buffer.DrawCircle(color, EntityManager.GetComponentData<Node>(id).m_Position + lift, 9);
                else if (EntityManager.HasComponent<Curve>(id))
                {
                    var c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                    buffer.DrawCurve(color, new Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 2);
                }
            }
            foreach (var node in junction.Nodes) Mark(node, selected);
            foreach (var edge in junction.Arms) Mark(edge, selected);
            if (hover != Entity.Null) Mark(hover, Color.white);
            return ShowSlopeNodes(buffer, deps, null);
        }
    }
}
