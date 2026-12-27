// Paused, disposable gallery scenes only. These cars are staged for a still
// photograph. The moving traffic tests use TrafficCar and a pathfinder route.
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private void GalleryCars(int shot)
        {
            if (shot != 1 && shot != 5 && shot != 6) return;
            if (World.GetExistingSystemManaged<Game.Simulation.SimulationSystem>().selectedSpeed != 0) return;

            // Sample the physical lanes of the completed roads. Their directed
            // curves include offsets, tapers and heights on the interchange.
            var centre = sites[shot].xz;
            var extent = new float2(461, 252) * MetresPerPixel[shot];
            var random = Unity.Mathematics.Random.CreateFromIndex((uint)(709 + shot));
            var choices = new List<(Entity lane, float t, Transform pose)>();
            var pieces = new List<HighwayLanes.Piece>();
            using (var edges = roads.ToEntityArray(Allocator.Temp))
            foreach (var edge in edges)
            {
                var axis = EntityManager.GetComponentData<Game.Net.Curve>(edge).m_Bezier;
                if (MathUtils.Distance(axis.xz, centre, out _) > math.length(extent) + 10) continue;
                pieces.Clear();
                if (!HighwayLanes.ReadLanes(EntityManager, edge, pieces, null)) continue;
                foreach (var piece in pieces)
                {
                    float length = EntityManager.GetComponentData<Game.Net.Curve>(piece.Entity).m_Length;
                    if (length < 12) continue;
                    int count = math.max(1, (int)(length / 12));
                    for (int i = 0; i < count; ++i)
                    {
                        float t = math.lerp(5 / length, 1 - 5 / length, (i + random.NextFloat()) / count);
                        var p = MathUtils.Position(piece.Curve, t);
                        if (math.any(math.abs(p.xz - centre) > extent)) continue;
                        var forward = math.normalize(MathUtils.Tangent(piece.Curve, t));
                        choices.Add((piece.Entity, t, new Transform
                        {
                            m_Position = p, m_Rotation = quaternion.LookRotationSafe(forward, math.up())
                        }));
                    }
                }
            }

            // Keep the silhouettes separate, including at grade-separated crossings.
            int target = shot == 1 ? 208 : shot == 5 ? 14 : 16;
            var placed = new List<float2>();
            var cars = new PersonalCarSelectData(this);
            using var query = EntityManager.CreateEntityQuery(PersonalCarSelectData.GetEntityQueryDesc());
            cars.PreUpdate(this, World.GetExistingSystemManaged<Game.City.CityConfigurationSystem>(),
                query, Allocator.TempJob, out var job);
            job.Complete();
            try
            {
                var commands = World.GetExistingSystemManaged<Game.EndFrameBarrier>().CreateCommandBuffer();
                while (choices.Count > 0 && placed.Count < target)
                {
                    int pick = random.NextInt(choices.Count);
                    var car = choices[pick];
                    choices[pick] = choices[choices.Count - 1];
                    choices.RemoveAt(choices.Count - 1);
                    var at = car.pose.m_Position.xz;
                    if (placed.Exists(p => math.distancesq(at, p) < 16 * 16)) continue;
                    var id = cars.CreateVehicle(commands, ref random, 1, 0, true, true, false,
                        car.pose, Entity.Null, Entity.Null, PersonalCarFlags.DummyTraffic, true, 0);
                    if (id == Entity.Null) break;
                    commands.SetComponent(id, new ParkedCar(car.lane, car.t));
                    placed.Add(at);
                }
            }
            finally { cars.PostUpdate(default); }
            Mod.Log.Info($"Gallery {shot} requested {placed.Count} stationary cars on driving lanes");
        }
    }
}
