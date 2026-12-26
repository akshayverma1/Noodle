// Test assemblies only. Measure the game's placed pillar geometry on a
// disposable map, independently of the planner and the deck composition.
using System;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Curve = Game.Net.Curve;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    internal static class SupportProbe
    {
        internal static float Margin(EntityManager em, Entity lower, float3 crossing, bool preview, Action<string> log)
        {
            var type = em.GetComponentData<PrefabRef>(lower).m_Prefab;
            float half = em.GetComponentData<NetGeometryData>(type).m_DefaultWidth * .5f;
            var road = em.GetComponentData<Curve>(lower).m_Bezier;
            int count = 0, posts = 0;
            float margin = float.PositiveInfinity;
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Objects.Pillar>(),
                ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>()))
            using (var entities = q.ToEntityArray(Allocator.Temp))
            foreach (var id in entities)
            {
                var pose = em.GetComponentData<Transform>(id);
                if (math.distance(pose.m_Position.xz, crossing.xz) > 78) continue;
                if (em.HasComponent<Temp>(id))
                {
                    if (!preview || (em.GetComponentData<Temp>(id).m_Flags & (TempFlags.Delete | TempFlags.Cancel)) != 0) continue;
                }
                else if (preview && em.HasComponent<Hidden>(id)) continue;
                var prefab = em.GetComponentData<PrefabRef>(id).m_Prefab;
                ++count;
                if (!em.HasComponent<PillarData>(prefab) || !em.HasComponent<ObjectGeometryData>(prefab)) continue;
                var kind = em.GetComponentData<PillarData>(prefab).m_Type;
                if (kind != PillarType.Vertical && kind != PillarType.Standalone && kind != PillarType.Base) continue;
                ++posts;
                var shape = em.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
                var centre = pose.m_Position + math.rotate(pose.m_Rotation, (shape.max + shape.min) * .5f);
                float distance = MathUtils.Distance(road.xz, centre.xz, out float t);
                // Project the oriented bounds onto the normal to the lower
                // centreline. Include the full carriageway and both shoulders.
                float2 direction = math.normalizesafe(centre.xz - MathUtils.Position(road.xz, t), new float2(1, 0));
                float3 axis = math.rotate(math.inverse(pose.m_Rotation), new float3(direction.x, 0, direction.y));
                float extent = math.dot(math.abs(axis), (shape.max - shape.min) * .5f);
                float clear = distance - extent - half;
                if (clear < margin)
                {
                    margin = clear;
                    if (clear < 1) log($"Near pillar {id.Index} {kind} at {centre}, half size {extent:F2}, width {2 * half}, free {clear:F2} m");
                }
            }
            log($"Support survey at {crossing}, {count} parts, {posts} posts, minimum margin {margin:F2} m" +
                (preview ? " in preview" : ""));
            return margin;
        }

        internal static void Check(EntityManager em, Entity lower, float3 at, bool preview, Action<string> log)
        {
            float margin = Margin(em, lower, at, preview, log);
            if (!math.isfinite(margin) || margin < 0)
                throw new InvalidOperationException($"Bridge support clearance {margin} m");
            log($"PASS clear supports, {margin:F2} m beyond the lower road or rail edge");
        }
    }
}
