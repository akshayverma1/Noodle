// Smoke only, after the disposable mixed-mode stack has been reloaded.
// Discover the ends again from the live city, independently of MCP handles.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private float3 plannerSite;
        private List<PlannerTrip> trips;
        private bool stoppedDriving;
        private sealed class PlannerTrip
        {
            internal Entity Car;
            internal List<Entity> Chain;
            internal float3 Position;
            internal float Distance;
            internal int Last = -2;
        }

        private void CheckPlannerTraffic()
        {
            if (stoppedDriving) return;
            var simulation = World.GetExistingSystemManaged<SimulationSystem>();
            if (trips == null)
            {
                trips = new List<PlannerTrip>();
                using var ids = roads.ToEntityArray(Allocator.Temp);
                foreach (var id in ids)
                {
                    var axis = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                    if (math.distance(axis.a.xz, plannerSite.xz) > 800 ||
                        HighwaySection.Degree(EntityManager, EntityManager.GetComponentData<Edge>(id).m_Start) != 1)
                        continue;
                    int prior = trips.Count;
                    FollowApproach(new List<Entity> { id });
                    if (trips.Count != prior + 3) throw new Exception($"Expected three ways out from {id}.");
                }
                if (trips.Count != 12) throw new Exception($"Expected twelve stack movements, found {trips.Count}.");
                firstClock = UnityEngine.Time.realtimeSinceStartup;
                simulation.selectedSpeed = 2;
                Mod.Log.Info("Driving 12 routes from the four stack approaches");
                return;
            }
            int arrived = 0;
            float total = 0;
            foreach (var trip in trips)
            {
                if (trip.Last == trip.Chain.Count - 1) { ++arrived; total += trip.Distance; continue; }
                if (!EntityManager.HasComponent<CarCurrentLane>(trip.Car) || EntityManager.HasComponent<Deleted>(trip.Car))
                    throw new Exception($"Car {trip.Car} left the stack at {trip.Distance:F1} m.");
                var pos = EntityManager.GetComponentData<Transform>(trip.Car).m_Position;
                float delta = math.distance(pos, trip.Position);
                if (!(delta < 25)) throw new Exception($"Car {trip.Car} jumped by {delta} m.");
                trip.Distance += delta;
                trip.Position = pos;
                if (UnityEngine.Time.realtimeSinceStartup - firstClock > 140)
                    throw new TimeoutException($"Car {trip.Car} stopped at {pos} after {trip.Distance:F1} m.");
                var lane = EntityManager.GetComponentData<CarCurrentLane>(trip.Car).m_Lane;
                if (!EntityManager.HasComponent<Owner>(lane)) continue;
                var owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
                if (!EntityManager.HasComponent<Edge>(owner)) continue;
                int at = trip.Chain.IndexOf(owner);
                if (at < 0 || at < trip.Last) throw new Exception($"Car {trip.Car} left its route at {pos}.");
                trip.Last = at;
                if (at != trip.Chain.Count - 1) continue;
                if (trip.Distance < 800) throw new Exception("The car did not cross the interchange.");
                Mod.Log.Info($"Stack trip {trip.Chain[0].Index} to {owner.Index} arrived after {trip.Distance:F1} m");
            }
            if (arrived < trips.Count) return;
            simulation.selectedSpeed = 0;
            stoppedDriving = true;
            Mod.Log.Info($"PASS Planner 12 cars reached their intended exits after reload, {total:F0} m driven");
        }

        // All road sections on this pad are stock one-way carriageways.
        // Require the game's own pathfinder to agree with each directed chain
        // before giving the untouched route to a simulated car.
        private void FollowApproach(List<Entity> chain)
        {
            var last = chain[chain.Count - 1];
            var node = EntityManager.GetComponentData<Edge>(last).m_End;
            if (HighwaySection.Degree(EntityManager, node) != 1)
            {
                var next = new List<Entity>();
                foreach (var arm in EntityManager.GetBuffer<ConnectedEdge>(node, true))
                    if (EntityManager.GetComponentData<Edge>(arm.m_Edge).m_Start == node)
                        next.Add(arm.m_Edge);
                foreach (var edge in next)
                {
                    if (chain.Contains(edge)) throw new Exception("Cycle on a direct stack route.");
                    FollowApproach(new List<Entity>(chain) { node, edge });
                }
                return;
            }
            if (chain.Count < 3) throw new Exception("An approach still has two loose ends after reload.");
            var first = chain[0];
            var path = new List<PathElement>();
            if (!PathProbe.Check(World, first, last, out string why, path, corridor: chain))
                throw new Exception($"No matching path {first} to {last}. {why}");
            float2 Axis(Entity road)
            {
                var c = EntityManager.GetComponentData<Curve>(road).m_Bezier;
                return math.normalizesafe(c.d.xz - c.a.xz);
            }
            float turn = math.dot(MathUtils.Right(Axis(first)), Axis(last));
            int index = turn < -.5f ? 0 : turn > .5f ? 2 : 1;
            var lane = TrafficTrail.Lanes(EntityManager, first)[index];
            var curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
            var trip = new PlannerTrip { Chain = chain };
            trip.Car = TrafficCar.Spawn(this, path, last, curve, trips.Count, out trip.Position);
            trips.Add(trip);
        }
    }
}
