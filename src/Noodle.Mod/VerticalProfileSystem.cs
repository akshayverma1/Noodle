using Colossal.Mathematics;
using Game;
using Game.Common;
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
            if (plan == null) return;
            using (var definitions = pending.ToEntityArray(Allocator.Temp))
            foreach (var entity in definitions)
            {
                var creation = EntityManager.GetComponentData<CreationDefinition>(entity);
                if (creation.m_Prefab == Entity.Null || (creation.m_Flags & CreationFlags.Delete) != 0) continue;
                var course = EntityManager.GetComponentData<NetCourse>(entity);
                var current = course.m_Curve;
                Bezier4x3 requested = default;
                float2 interval = default;
                bool matched = EntityManager.HasComponent<PlannedCurve>(entity) &&
                    CourseSlice.Match(EntityManager.GetComponentData<PlannedCurve>(entity).Curve, current,
                        out interval, out requested);
                if (!matched && creation.m_Original == Entity.Null)
                {
                    for (int i = 0; i < plan.Courses.Length; ++i)
                    {
                        if (plan.TypeAt(i) != creation.m_Prefab || plan.OriginalAt(i) != Entity.Null ||
                            !CourseSlice.Match(plan.Courses[i].m_Curve, current, out interval, out requested)) continue;
                        matched = interval.x > 0 || interval.y < 1;
                        if (matched) break;
                    }
                }
                if (!matched) continue;
                // Adjacent parts share exactly the same new node. Use the
                // interpolated road height at internal cuts, never change
                // the height of an external attachment.
                if (interval.x > 0 && course.m_StartPosition.m_Entity == Entity.Null)
                    course.m_Curve.a.y = course.m_StartPosition.m_Position.y = requested.a.y;
                if (interval.y < 1 && course.m_EndPosition.m_Entity == Entity.Null)
                    course.m_Curve.d.y = course.m_EndPosition.m_Position.y = requested.d.y;
                if (math.abs(course.m_Curve.a.y - requested.a.y) > .025f ||
                    math.abs(course.m_Curve.d.y - requested.d.y) > .025f) continue;
                course.m_Curve.b.y = requested.b.y;
                course.m_Curve.c.y = requested.c.y;
                course.m_Length = MathUtils.Length(course.m_Curve);
                EntityManager.SetComponentData(entity, course);
            }
        }
    }
}
