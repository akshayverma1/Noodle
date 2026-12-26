// Smoke only. Run a real game-selected traffic car on the game's own route.
// The test map is never saved. Only the initial spawn is authored here.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Simulation;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private Entity driver, lastLane;
        private List<Entity> itinerary;
        private int reached, firstLane, finalLane;
        private float3 lastPoint;
        private float travelled, firstClock;
        private int observed;
        private TrafficTrail trafficTrail;
        private readonly List<int> checkPassage = new List<int>();

        private void StartTraffic()
        {
            var path = new List<PathElement>();
            if (!PathProbe.Check(World, a.Edge, b.Edge, out string report, path) || path.Count < 3)
                throw new InvalidOperationException("No driving route " + report);
            itinerary = RouteProbe.Chain(EntityManager, a.Edge, b.Edge);
            foreach (var item in path)
                Mod.Log.Info($"Drive lane {item.m_Target.Index} on {EntityManager.GetComponentData<Owner>(item.m_Target).m_Owner.Index} " +
                    $"length {EntityManager.GetComponentData<Curve>(item.m_Target).m_Length:F2} m, delta {item.m_TargetDelta} {item.m_Flags}");
            var originLane = EntityManager.GetComponentData<Curve>(path[0].m_Target).m_Bezier;
            var location = path[0].m_TargetDelta;
            // Multilane pathfinding starts on a virtual master lane. Spawn
            // on the selected physical lane, leaving the AI free to change it.
            if (!HighwayLanes.TryPick(EntityManager, a.Edge, MathUtils.Position(originLane, location.x),
                out var originRoad, out var msg)) throw new InvalidOperationException(msg);
            originLane = originRoad.Curve(connector.Start.Lane);
            driver = TrafficCar.Spawn(this, path, b.Edge, originLane, 0, out lastPoint);
            trafficTrail = new TrafficTrail(lastPoint);
            tool.Command("cancel");
            firstClock = UnityEngine.Time.realtimeSinceStartup;
            quitAt = firstClock + 120;
            reached = -2;
            frame = 600;
            World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 1;
            Mod.Log.Info($"Driving {path.Count} path elements on {(itinerary.Count+1)/2} road edges, vehicle {driver.Index}");
        }

        private void TrackTraffic()
        {
            if (!EntityManager.HasComponent<CarCurrentLane>(driver) || EntityManager.HasComponent<Deleted>(driver))
                throw new InvalidOperationException($"Car left the simulation after {travelled:F1} m, section {reached/2+1}");
            var lane = EntityManager.GetComponentData<CarCurrentLane>(driver).m_Lane;
            var point = EntityManager.GetComponentData<Transform>(driver).m_Position;
            if (observed % 60 == 0)
            {
                var state = EntityManager.GetComponentData<CarCurrentLane>(driver);
                var ownerPath = EntityManager.GetComponentData<PathOwner>(driver);
                float speed = math.length(EntityManager.GetComponentData<Game.Objects.Moving>(driver).m_Velocity);
                var target = EntityManager.GetComponentData<CarNavigation>(driver).m_TargetPosition;
                Mod.Log.Info($"Drive sample {observed} {point} speed {speed:F1}, target {target}, lane {lane.Index} " +
                    $"{state.m_CurvePosition} {state.m_LaneFlags}, path {ownerPath.m_ElementIndex} {ownerPath.m_State}");
            }
            float delta = math.distance(point, lastPoint);
            if (!(delta < 25)) throw new InvalidOperationException($"Car position jumped by {delta} m");
            travelled += delta;
            lastPoint = point;
            trafficTrail.Record(EntityManager, driver, lane, point);
            ++observed;
            if (UnityEngine.Time.realtimeSinceStartup > firstClock + 100)
                throw new TimeoutException($"Car stopped at {point}, after {travelled:F1} m, lane {lane.Index}");
            if (!EntityManager.HasComponent<Owner>(lane)) return;
            var owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            if (!EntityManager.HasComponent<Edge>(owner)) return;
            if (MathUtils.Distance(EntityManager.GetComponentData<Curve>(lane).m_Bezier.xz, point.xz, out _) > 45f)
                throw new InvalidOperationException("Car separated from its lane at " + point);
            if (lane != lastLane)
            {
                int step = itinerary.IndexOf(owner);
                // A short lane can enter and leave the navigation queue
                // between two CurrentLane samples. Check the actual crossing
                // against the complete trajectory before accepting the trip.
                if (step == reached + 4 && reached >= 0 && step < itinerary.Count && step % 2 == 0)
                    checkPassage.Add(step - 2);
                else if (step < 0 || step % 2 != 0 || step < reached || step > reached + 2)
                    throw new InvalidOperationException($"Off route at {owner.Index}, step {step} after {reached}");
                reached = step;
                lastLane = lane;
                var c = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
                if (!HighwayLanes.TryPick(EntityManager, owner, MathUtils.Position(c, .5f), out var section, out string msg))
                    throw new InvalidOperationException(msg);
                int number = section.NearestLane;
                if (reached == 0) firstLane = number;
                if (reached == itinerary.Count - 1) finalLane = number;
                Mod.Log.Info($"Car section {step/2+1} lane {number}/{section.Count} at {travelled:F1} m");
            }
            if (reached != itinerary.Count - 1 || observed < 12 || travelled < connector.Reference.Length * .8) return;
            if (Has("Branch") && (firstLane != connector.Start.Lane || finalLane != connector.End.ReceivingLane))
                throw new InvalidOperationException($"Expected the selected outer lanes. Saw A{firstLane} to B{finalLane}");
            float previous = 0;
            foreach (int step in checkPassage)
            {
                bool reverse = EntityManager.GetComponentData<Edge>(itinerary[step]).m_Start != itinerary[step - 1];
                var measured = trafficTrail.MeasuredLane(EntityManager, itinerary, step, reverse, out float at);
                if (at <= previous || at >= travelled) throw new InvalidOperationException("Out of order lane crossing");
                Mod.Log.Info($"Car section {step/2+1} verified by position and navigation on lane {measured.Index} at {at:F1} m");
                previous = at;
            }
            World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
            Mod.Log.Info($"PASS moving car A{firstLane} to B{finalLane}, {travelled:F1} m, " +
                $"{reached/2+1} road edges in order, {observed} frames");
            frame = 500;
            quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
        }
    }
}
