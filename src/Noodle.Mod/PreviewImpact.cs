using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Buffer = Game.Rendering.OverlayRenderSystem.Buffer;

namespace Noodle.Mod
{
    // Changes to other assets need confirmation.
    // Track the originals and the action, so an old button cannot consent to
    // a different demolition on a later frame.
    internal sealed class PreviewImpact
    {
        internal enum Change { RemoveBuilding, RemoveSection, ChangeSection, MergeNode }
        private HashSet<(Entity Id, Change Kind)> current = new HashSet<(Entity, Change)>();
        private HashSet<(Entity Id, Change Kind)> previous = new HashSet<(Entity, Change)>();
        internal int Revision { get; private set; }
        internal bool RequiresConsent => current.Count > 0;
        internal string UpgradeNote;
        internal bool Access;
        internal bool Upgrades => UpgradeNote != null;

        internal void Begin()
        {
            (previous, current) = (current, previous);
            current.Clear();
            Access = false;
            UpgradeNote = null;
        }

        internal void Note(Entity id, Change kind)
        {
            if (id != Entity.Null) current.Add((id, kind));
        }

        internal void Finish()
        {
            if (!previous.SetEquals(current)) ++Revision;
        }

        internal bool Inspect(EntityManager em, RoadPlan plan, PreviewGeometry geometry)
        {
            bool Check(Entity source, Entity first, Entity last, bool reverseA, bool reverseB)
            {
                Access |= RoadAttachments.HasAccess(em, source);
                UpgradeNote ??= RoadAttachments.UpgradeWarning(em, source, first, reverseA);
                if (last != first) UpgradeNote ??= RoadAttachments.UpgradeWarning(em, source, last, reverseB);
                return RoadAttachments.KeepsBranches(em, source, first, last);
            }
            bool End(JoinPoint join) => join == null || !join.Interior || !join.Complete ||
                Check(join.Source.Edge, join.Entering, join.Leaving, join.After != null && join.ReversedCut(em, true),
                    join.After != null && join.ReversedCut(em, false));
            if (!End(plan.Start) || !End(plan.End)) return false;
            if (plan.Drawing != null)
                foreach (var join in plan.Drawing.Junctions)
                    if (!End(join)) Note(join.Source.Edge, Change.ChangeSection);
            if (plan.CopySources != null)
            {
                int part = 0;
                for (int i = 0; i < plan.CopySources.Length; ++i)
                {
                    int end = i + 1 == plan.CopySources.Length ? geometry.Count : geometry.First(i + 1);
                    while (part < end)
                    {
                        UpgradeNote ??= RoadAttachments.UpgradeWarning(em, plan.CopySources[i], geometry.Roads[part], plan.CopyFlipped, true);
                        ++part;
                    }
                }
            }
            if (plan.RunCuts != null)
            {
                var sections = plan.Design.Chain.Sections;
                foreach (var group in plan.RunCuts.Changes)
                {
                    int first = geometry.First(group.Start);
                    int last = (group.End == plan.Courses.Length ? geometry.Count : geometry.First(group.End)) - 1;
                    var middle = last > first + 1 ? new System.ArraySegment<Entity>(geometry.Roads, first + 1, last - first - 1) : default;
                    for (int j = group.From; j < group.To; ++j)
                    {
                        var id = sections[j].Id;
                        for (int k = first; k <= last; ++k) InspectEdit(em, id, geometry.Roads[k], false);
                        if (!RoadAttachments.KeepsBranches(em, id, geometry.Roads[first], geometry.Roads[last], middle)) return false;
                    }
                }
            }
            if (plan.Design?.Mode == WorkMode.Smooth || plan.Move != null || plan.RunCuts != null)
            {
                // Local connections along a section are regenerated from
                // distance. Check these separately from endpoint junctions.
                for (int i = 0; i < plan.Courses.Length; ++i)
                {
                    var original = plan.OriginalAt(i);
                    if (original == Entity.Null) continue;
                    var road = geometry.Roads[geometry.First(i)];
                    if (!RoadAttachments.KeepsBranches(em, original, road, road)) return false;
                }
            }
            if (plan.Replaced != null || plan.Move?.Removed > 0)
            {
                int start = plan.Replaced != null ? 0 : plan.Move.Cut;
                int next = plan.Replaced != null ? plan.Design.SecondPart : start + plan.Move.Added;
                var first = geometry.Roads[geometry.First(start)];
                var last = geometry.Roads[(next == plan.Courses.Length ? geometry.Count : geometry.First(next)) - 1];
                int count = plan.Replaced != null ? 1 : plan.Move.Removed;
                for (int i = 0; i < count; ++i)
                {
                    var source = plan.Replaced?.Id ?? plan.Move.Run.Sections[start + i].Id;
                    if (plan.Move != null)
                    {
                        Access |= RoadAttachments.HasAccess(em, source);
                        if (!RoadAttachments.KeepsBranches(em, source, first, last)) return false;
                        continue;
                    }
                    if (!Check(source, first, last, RoadAttachments.Reversed(em, source, plan.Courses[start]),
                        RoadAttachments.Reversed(em, source, plan.Courses[next - 1]))) return false;
                }
            }
            return true;
        }

        internal void InspectEdit(EntityManager em, Entity source, Entity preview, bool inverted)
        {
            if (source == Entity.Null || !em.HasComponent<Edge>(source)) return;
            Access |= RoadAttachments.HasAccess(em, source);
            UpgradeNote ??= RoadAttachments.UpgradeWarning(em, source, preview, inverted);
        }

        internal string Message()
        {
            int buildings = 0, roads = 0, removals = 0, nodes = 0;
            foreach (var item in current)
            {
                switch (item.Kind)
                {
                    case Change.RemoveBuilding: ++buildings; break;
                    case Change.RemoveSection: ++removals; break;
                    case Change.ChangeSection: ++roads; break;
                    case Change.MergeNode: ++nodes; break;
                }
            }
            string note = "";
            if (buildings > 0) note += buildings == 1 ? "Removes 1 building. " : $"Removes {buildings} buildings. ";
            if (removals > 0) note += removals == 1 ? "Removes 1 extra section. " : $"Removes {removals} extra sections. ";
            if (roads > 0) note += roads == 1 ? "Changes 1 extra section. " : $"Changes {roads} extra sections. ";
            if (nodes > 0) note += nodes == 1 ? "Merges 1 extra node. " : $"Merges {nodes} extra nodes. ";
            if (Upgrades) note += UpgradeNote + " ";
            if (Access) note += "Nearby buildings may need a new road connection. ";
            return note.TrimEnd();
        }

        internal void Highlight(EntityManager em, Buffer buffer)
        {
            var color = new Color(1f, .36f, .12f, .9f);
            var lift = new float3(0, .65f, 0);
            foreach (var item in current)
            {
                var id = item.Id;
                if (!em.Exists(id)) continue;
                if (em.HasComponent<Curve>(id))
                {
                    var c = em.GetComponentData<Curve>(id).m_Bezier;
                    buffer.DrawCurve(color, new Colossal.Mathematics.Bezier4x3(c.a + lift, c.b + lift, c.c + lift, c.d + lift), 2.8f);
                }
                else if (em.HasComponent<Node>(id)) buffer.DrawCircle(color, em.GetComponentData<Node>(id).m_Position + lift, 6);
                else if (em.HasComponent<Game.Objects.Transform>(id))
                    buffer.DrawCircle(color, em.GetComponentData<Game.Objects.Transform>(id).m_Position + lift, 12);
            }
        }
    }
}
