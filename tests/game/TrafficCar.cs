// Test builds only. Place a car on its initial physical lane, then hand
// the unaltered pathfinder route to the regular traffic simulation.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    internal struct TestDriver : IComponentData
    {
        internal int Index;
    }

    internal static class TrafficCar
    {
        internal static Entity Spawn(SystemBase system, List<PathElement> path, Entity destination,
            Bezier4x3 originLane, int index, out float3 lastPoint)
        {
            var manager = system.EntityManager;
            float2 location = path[0].m_TargetDelta;
            lastPoint = MathUtils.Position(originLane, location.x);
            float3 direction = MathUtils.Tangent(originLane, location.x) * math.sign(location.y - location.x);
            var start = new Transform { m_Position = lastPoint, m_Rotation = quaternion.LookRotationSafe(direction, math.up()) };
            var random = new Unity.Mathematics.Random(5181u + (uint)index);
            var prefabs = new PersonalCarSelectData(system);
            using (var query = manager.CreateEntityQuery(PersonalCarSelectData.GetEntityQueryDesc()))
            using (var commands = new EntityCommandBuffer(Allocator.TempJob))
            {
                prefabs.PreUpdate(system, system.World.GetExistingSystemManaged<Game.City.CityConfigurationSystem>(),
                    query, Allocator.TempJob, out var job);
                job.Complete();
                Entity car;
                try
                {
                    car = prefabs.CreateVehicle(commands, ref random, 1, 0, true, true, false, start,
                        Entity.Null, Entity.Null, PersonalCarFlags.DummyTraffic, false, 0);
                }
                finally { prefabs.PostUpdate(default); }
                if (car == Entity.Null) throw new InvalidOperationException("No traffic car prefab");
                commands.SetComponent(car, new Target(destination));
                // The regular spawn pass normally seeds the navigation target.
                // Starting a car directly on the road also needs that initial
                // reference at the spawn position, before the first AI tick.
                commands.SetComponent(car, new CarNavigation { m_TargetPosition = lastPoint });
                commands.SetComponent(car, new CarCurrentLane { m_LaneFlags = Game.Vehicles.CarLaneFlags.ResetSpeed });
                commands.SetComponent(car, new PathOwner(0, PathFlags.Updated));
                var route = commands.SetBuffer<PathElement>(car);
                foreach (var item in path) route.Add(item);
                commands.AddComponent(car, new TestDriver { Index = index });
                commands.Playback(manager);
            }
            using (var cars = manager.CreateEntityQuery(ComponentType.ReadOnly<TestDriver>()))
            using (var entities = cars.ToEntityArray(Allocator.Temp))
                foreach (var entity in entities)
                    if (manager.GetComponentData<TestDriver>(entity).Index == index) return entity;
            throw new InvalidOperationException("Missing test car " + index);
        }
    }
}
