using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // Exists on our transient tool definitions only. No component is added to
    // any network element, so the built road has no dependency on Noodle.
    internal struct PlannedCurve : IComponentData
    {
        internal Bezier4x3 Curve;
        internal int Index;
    }

    public sealed partial class VerticalProfileSystem : GameSystemBase
    {
        private EntityQuery pending;
        private ConnectTool tool;

        protected override void OnCreate()
        {
            base.OnCreate();
            tool = World.GetOrCreateSystemManaged<ConnectTool>();
            pending = GetEntityQuery(ComponentType.ReadOnly<Updated>(),
                ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadWrite<NetCourse>());
            RequireForUpdate(pending);
        }

        // Course splitting re-samples height handles and may create extra
        // definitions without PlannedCurve. Restore only horizontal matches
        // on this submitted road, before nodes, costs and lanes are computed.
        protected override void OnUpdate()
        {
            var plan = tool.Submitted;
            if (plan == null || plan.Drawing?.Ground == true) return;
            List<Cut> cuts = null;
            using (var definitions = pending.ToEntityArray(Allocator.Temp))
            foreach (var entity in definitions)
            {
                var creation = EntityManager.GetComponentData<CreationDefinition>(entity);
                if (creation.m_Prefab == Entity.Null || (creation.m_Flags & CreationFlags.Delete) != 0) continue;
                var course = EntityManager.GetComponentData<NetCourse>(entity);
                var current = course.m_Curve;
                Bezier4x3 requested = default;
                float2 interval = default;
                bool tagged = EntityManager.HasComponent<PlannedCurve>(entity);
                var tag = tagged ? EntityManager.GetComponentData<PlannedCurve>(entity) : default;
                bool matched = tagged && CourseSlice.Match(tag.Curve, current, out interval, out requested);
                bool preserve = creation.m_Original == Entity.Null &&
                    (plan.Restore != null || plan.CopySources != null || plan.Move?.Added > 0 || plan.RunCuts != null);
                int index = matched ? tag.Index : -1;
                if (!matched && creation.m_Original == Entity.Null)
                {
                    for (int i = 0; i < plan.Courses.Length; ++i)
                    {
                        if (plan.TypeAt(i) != creation.m_Prefab || plan.OriginalAt(i) != Entity.Null ||
                            !CourseSlice.Match(plan.Courses[i].m_Curve, current, out var span, out var piece)) continue;
                        if (span.x == 0 && span.y == 1 && plan.Move?.Added != 1) continue;
                        index = i;
                        interval = span;
                        requested = piece;
                        matched = true;
                        break;
                    }
                }
                if (!matched) continue;
                // CourseSplit also resamples a new one-sided wall. Keep its
                // explicit edge profile even when no source is being copied.
                if (index >= 0 && index < plan.Courses.Length)
                {
                    var sides = plan.Courses[index].m_Elevation;
                    preserve |= sides.x != sides.y;
                }
                // CourseSplit recalculates the left and right elevation from
                // terrain on every new definition, including a Move grip.
                // Restore the source metadata before GenerateNodes reads it.
                if (preserve && index >= 0 && index < plan.Courses.Length && plan.TypeAt(index) == creation.m_Prefab)
                {
                    var original = plan.Courses[index];
                    var profile = new StructureProfile(original.m_StartPosition.m_Elevation,
                        original.m_Elevation, original.m_EndPosition.m_Elevation);
                    profile.Apply(ref course, EntityManager.GetComponentData<NetGeometryData>(creation.m_Prefab),
                        interval.x > 0, interval.y < 1);
                    var source = plan.CopySources?[index] ?? plan.SplitSource(index);
                    if (source != Entity.Null)
                        RoadAttachments.Restore(EntityManager, entity, source, plan.Move?.Removed == 2
                            ? RoadAttachments.Reversed(EntityManager, source, original) : plan.CopyFlipped);
                    if (interval.x > 0 || interval.y < 1)
                        (cuts ??= new List<Cut>()).Add(new Cut(index, entity, interval));
                }
                // Adjacent parts share exactly the same new node. Use the
                // interpolated road height at internal cuts, never change
                // the height of an external attachment.
                // The mouth of a pitched junction is at road height. The
                // shared node has its own height and must have bit-identical
                // coordinates on every approach for GenerateNodes to join it.
                if ((interval.x > 0 || preserve) && course.m_StartPosition.m_Entity == Entity.Null)
                {
                    course.m_Curve.a.y = requested.a.y;
                    course.m_StartPosition.m_Position.y = interval.x > 0 || index < 0 ? requested.a.y :
                        plan.Courses[index].m_StartPosition.m_Position.y;
                }
                if ((interval.y < 1 || preserve) && course.m_EndPosition.m_Entity == Entity.Null)
                {
                    course.m_Curve.d.y = requested.d.y;
                    course.m_EndPosition.m_Position.y = interval.y < 1 || index < 0 ? requested.d.y :
                        plan.Courses[index].m_EndPosition.m_Position.y;
                }
                if (preserve && plan.Move?.Added == 1 && interval.x == 0 && interval.y == 1 &&
                    course.m_StartPosition.m_Entity == plan.Courses[index].m_StartPosition.m_Entity &&
                    course.m_EndPosition.m_Entity == plan.Courses[index].m_EndPosition.m_Entity)
                {
                    // Recreating one section can have different mouth and
                    // node heights. Keep both when undoing a split.
                    course.m_Curve.a.y = requested.a.y;
                    course.m_Curve.d.y = requested.d.y;
                }
                if (math.abs(course.m_Curve.a.y - requested.a.y) > .025f ||
                    math.abs(course.m_Curve.d.y - requested.d.y) > .025f) continue;
                course.m_Curve.b.y = requested.b.y;
                course.m_Curve.c.y = requested.c.y;
                course.m_Length = MathUtils.Length(course.m_Curve);
                EntityManager.SetComponentData(entity, course);
            }
            if (cuts != null) RestoreCourses(plan, cuts);
        }

        private readonly struct Cut
        {
            internal readonly int Index;
            internal readonly Entity Id;
            internal readonly float2 Interval;
            internal Cut(int index, Entity id, float2 interval)
            { Index = index; Id = id; Interval = interval; }
        }

        // Terrain under a copied, dragged or restored road may suggest a new quay or portal.
        // Rejoin only that kind of cut in our transient definitions. Leave
        // actual junctions, length limits and auxiliary networks alone.
        private void RestoreCourses(RoadPlan plan, List<Cut> cuts)
        {
            cuts.Sort((a, b) => a.Interval.x.CompareTo(b.Interval.x));
            int first = plan.Move?.Cut ?? 0;
            int count = plan.Move?.Added ?? plan.Courses.Length;
            for (int i = first; i < first + count; i++)
            {
                var parts = cuts.FindAll(c => c.Index == i);
                if (parts.Count < 2 || !EntityManager.HasComponent<PlannedCurve>(parts[0].Id)) continue;
                var course = plan.Courses[i];
                int seed = (int)math.hash(course.m_Curve.a);
                // Undoing Add restores a previously single native edge.
                // Only remove automatic cuts, never real junctions.
                bool undoSplit = plan.Move?.Added == 1 && plan.Move.Seed.Before.Count == plan.Move.Target.Count;
                bool Automatic(CoursePos at) => StructureProfile.TerrainCut(at) ||
                    undoSplit && at.m_Entity == Entity.Null && (at.m_Flags & CoursePosFlags.FreeHeight) != 0;
                bool Complete()
                {
                    float t = 0;
                    for (int j = 0; j < parts.Count; ++j)
                    {
                        var part = parts[j];
                        var creation = EntityManager.GetComponentData<CreationDefinition>(part.Id);
                        var piece = EntityManager.GetComponentData<NetCourse>(part.Id);
                        if (creation.m_RandomSeed != unchecked(seed + j) || creation.m_Owner != Entity.Null ||
                            math.abs(t - part.Interval.x) > .0002f) return false;
                        if (j == 0 ? piece.m_StartPosition.m_Entity != course.m_StartPosition.m_Entity :
                            !Automatic(piece.m_StartPosition)) return false;
                        if (j == parts.Count - 1 ? piece.m_EndPosition.m_Entity != course.m_EndPosition.m_Entity :
                            !Automatic(piece.m_EndPosition)) return false;
                        t = part.Interval.y;
                    }
                    return t == 1;
                }
                if (!Complete()) continue;
                RoadPlan.PreserveJunctions(ref course);
                EntityManager.SetComponentData(parts[0].Id, course);
                for (int j = 1; j < parts.Count; ++j) EntityManager.DestroyEntity(parts[j].Id);
            }
        }
    }
}
