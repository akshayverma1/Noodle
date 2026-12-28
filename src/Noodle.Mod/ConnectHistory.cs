using System;
using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // For edits that change section counts the two snapshots have separate
    // edge identities. Only nodes present in both frames are replay anchors.
    internal abstract class TopologyRecord : EditRecord
    {
        protected readonly List<Section> before = new List<Section>(), after = new List<Section>();

        internal sealed class Section
        {
            internal Entity Id, Type;
            internal NetCourse Course;
            internal Entity Start => Course.m_StartPosition.m_Entity;
            internal Entity End => Course.m_EndPosition.m_Entity;
            private int startDegree, endDegree;
            private CompositionFlags upgrades;
            private SubReplacement[] replacements;

            internal Section(EntityManager em, Entity id)
            {
                Id = id;
                Type = em.GetComponentData<PrefabRef>(id).m_Prefab;
                var edge = em.GetComponentData<Edge>(id);
                Course = RoadPlan.Course(em.GetComponentData<Curve>(id).m_Bezier, edge.m_Start, edge.m_End, 0, 1);
                Course.m_StartPosition.m_Position = em.GetComponentData<Node>(edge.m_Start).m_Position;
                Course.m_EndPosition.m_Position = em.GetComponentData<Node>(edge.m_End).m_Position;
                ElevationProfile.KeepOffsets(em, ref Course, id);
                startDegree = HighwaySection.Degree(em, Start);
                endDegree = HighwaySection.Degree(em, End);
                upgrades = RoadAttachments.Flags(em, id);
                if (em.HasBuffer<SubReplacement>(id))
                {
                    var items = em.GetBuffer<SubReplacement>(id, true);
                    replacements = new SubReplacement[items.Length];
                    for (int i = 0; i < items.Length; i++) replacements[i] = items[i];
                }
            }

            internal void Restore(EntityCommandBuffer output, Entity definition)
            {
                if (upgrades != default) output.AddComponent(definition, new Upgraded { m_Flags = upgrades });
                if (replacements == null || replacements.Length == 0) return;
                var items = output.AddBuffer<SubReplacement>(definition);
                foreach (var item in replacements) items.Add(item);
            }

            internal bool Current(EntityManager em)
            {
                var road = HighwaySection.ReadHeight(em, Id);
                if (road == null || road.Type != Type || road.Ends.m_Start != Start || road.Ends.m_End != End ||
                    !JoinPoint.Same(road.Axis, Course.m_Curve) || RoadAttachments.Flags(em, Id) != upgrades ||
                    HighwaySection.Degree(em, Start) != startDegree || HighwaySection.Degree(em, End) != endDegree ||
                    math.distance(em.GetComponentData<Node>(Start).m_Position, Course.m_StartPosition.m_Position) > .025f ||
                    math.distance(em.GetComponentData<Node>(End).m_Position, Course.m_EndPosition.m_Position) > .025f) return false;
                int count = replacements?.Length ?? 0;
                if (!em.HasBuffer<SubReplacement>(Id)) return count == 0;
                var items = em.GetBuffer<SubReplacement>(Id, true);
                if (items.Length != count) return false;
                for (int i = 0; i < count; i++) if (!items[i].Equals(replacements[i])) return false;
                return true;
            }

            internal void Replace(Entity old, Entity next)
            {
                if (Id == old) Id = next;
                if (Start == old) Course.m_StartPosition.m_Entity = next;
                if (End == old) Course.m_EndPosition.m_Entity = next;
            }
        }

        protected void AddPreview(EntityManager em, Entity id)
        {
            // Temp nodes on a native cut refer to the old edge. Only a
            // surviving node can serve as an anchor after Apply.
            Entity Anchor(Entity id)
            {
                if (!em.HasComponent<Temp>(id)) return id;
                var old = em.GetComponentData<Temp>(id).m_Original;
                return em.HasComponent<Node>(old) ? old : id;
            }
            if (id == Entity.Null) return;
            var part = new Section(em, id);
            part.Course.m_StartPosition.m_Entity = Anchor(part.Start);
            part.Course.m_EndPosition.m_Entity = Anchor(part.End);
            part.Id = em.GetComponentData<Temp>(id).m_Original;
            after.Add(part);
        }

        internal override void ReplaceId(Entity old, Entity next)
        {
            foreach (var part in before) part.Replace(old, next);
            foreach (var part in after) part.Replace(old, next);
        }

        // Walk outwards from surviving nodes. Never adopt a neighbouring
        // road just because it happens to be close to the expected join.
        internal bool Capture(EntityManager em, bool applied, Action<Entity, Entity> rebind)
        {
            var frame = applied ? after : before;
            var resolved = new Dictionary<Entity, Entity>();
            var actual = new Section[frame.Count];
            Entity Resolve(Entity node) => resolved.TryGetValue(node, out var next) ? next : node;
            bool Live(Entity node) => em.HasComponent<Node>(node) && !em.HasComponent<Deleted>(node) && !em.HasComponent<Temp>(node);
            int left = frame.Count;
            while (left > 0)
            {
                int prior = left;
                for (int i = 0; i < frame.Count; i++)
                {
                    if (actual[i] != null) continue;
                    var part = frame[i];
                    var a = Resolve(part.Start);
                    var b = Resolve(part.End);
                    var node = Live(a) ? a : b;
                    if (!Live(node)) continue;
                    foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                    {
                        var road = HighwaySection.ReadHeight(em, link.m_Edge);
                        if (road == null || road.Type != part.Type || Live(a) && road.Ends.m_Start != a ||
                            Live(b) && road.Ends.m_End != b || !JoinPoint.SameHorizontal(road.Axis, part.Course.m_Curve)) continue;
                        actual[i] = new Section(em, road.Id);
                        resolved[part.Start] = road.Ends.m_Start;
                        resolved[part.End] = road.Ends.m_End;
                        --left;
                        break;
                    }
                }
                if (prior == left) return false;
            }
            for (int i = 0; i < actual.Length; ++i)
            {
                var old = frame[i].Id;
                if (old == Entity.Null || old == actual[i].Id) continue;
                ReplaceId(old, actual[i].Id);
                rebind(old, actual[i].Id);
            }
            foreach (var pair in resolved)
                if (pair.Key != pair.Value) rebind(pair.Key, pair.Value);
            frame.Clear();
            frame.AddRange(actual);
            return true;
        }

        protected RoadPlan RestoreFrame(EntityManager em, bool redo)
        {
            var source = redo ? before : after;
            var target = redo ? after : before;
            if (source.Exists(part => !part.Current(em))) return null;
            var remove = source.FindAll(old => !target.Exists(part => part.Id == old.Id));
            var courses = new NetCourse[target.Count];
            var types = new Entity[target.Count];
            var originals = new Entity[target.Count];
            for (int i = 0; i < target.Count; i++)
            {
                var part = target[i];
                types[i] = part.Type;
                courses[i] = part.Course;
                if (source.Exists(old => old.Id == part.Id)) originals[i] = part.Id;
                // New split points and connector subdivisions are joined
                // by their logical positions, even for offset lane groups.
                if (!em.HasComponent<Node>(part.Start) || em.HasComponent<Deleted>(part.Start))
                    courses[i].m_StartPosition.m_Entity = Entity.Null;
                if (!em.HasComponent<Node>(part.End) || em.HasComponent<Deleted>(part.End))
                    courses[i].m_EndPosition.m_Entity = Entity.Null;
            }
            return new RoadPlan(types.Length > 0 ? types[0] : source[0].Type, courses, types: types, originals: originals)
                { Restore = target, Remove = remove };
        }
    }

    // The preview already contains the native subdivisions, including the
    // two halves of a cut. Keep only this connection and its approaches.
    internal sealed class ConnectRecord : TopologyRecord
    {
        internal override WorkMode Mode => WorkMode.Connect;

        internal ConnectRecord(EntityManager em, RoadPlan plan, PreviewGeometry preview)
        {
            void Approach(JoinPoint join)
            {
                if (join.AtJunction)
                {
                    if (join.After != null)
                    {
                        before.Add(new Section(em, join.Replacement.Id));
                        AddPreview(em, join.Leaving);
                    }
                    return;
                }
                before.Add(new Section(em, join.Source.Edge));
                if (join.Existing) before.Add(new Section(em, join.Source.Transition.Narrow.Id));
                AddPreview(em, join.Entering);
                AddPreview(em, join.Leaving);
            }
            Approach(plan.Start);
            Approach(plan.End);
            for (int i = 0; i < preview.Count; ++i) AddPreview(em, preview.Roads[i]);
        }

        internal override string Prepare(EntityManager em, bool redo, bool anarchy, out RoadPlan plan)
        {
            plan = RestoreFrame(em, redo);
            if (plan == null) return "The connection or its approaches have changed. Your later edits were kept.";
            return redo ? "Checking the connection…" : "Restoring the approaches…";
        }
    }
}
