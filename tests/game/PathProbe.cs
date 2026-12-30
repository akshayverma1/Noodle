// Test assemblies only. Run the game's own searches on its live routing graph.
using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Tools;
using Edge = Game.Net.Edge;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal static class PathProbe
    {
        internal static bool Check(World world, Entity approach, Entity departure, out string report,
            List<PathElement> route = null, bool both = false, List<Entity> corridor = null)
        {
            var em = world.EntityManager;
            var chain = corridor ?? RouteProbe.Chain(em, approach, departure);
            var queue = world.GetExistingSystemManaged<PathfindQueueSystem>();
            var graph = queue.GetDataContainer(out var writer);
            // Both reads finish on this thread before returning. No scheduled readers,
            // path-owner entities or changes to the game's queue or native graph.
            writer.Complete();
            bool fromDirection = em.GetComponentData<Edge>(approach).m_End == chain[1];
            bool toDirection = em.GetComponentData<Edge>(departure).m_Start == chain[chain.Count - 2];
            if (!graph.IsCreated || !Target(em, graph, approach, true, fromDirection, out var a)
                || !Target(em, graph, departure, false, toDirection, out var b))
            {
                report = "PersonalCar routing graph lacks one or both terminal lanes.";
                return false;
            }

            bool forward = Query(em, graph, a, b, chain, out string there, route);
            if (both)
            {
                // Each direction of a two-way drawing has its own archive
                // record, including the correct opposing lane targets.
                report = $"PersonalCar graph lanes {a.m_Entity.Index} to {b.m_Entity.Index}, A->B {there}";
                return forward;
            }
            bool blocked = Query(em, graph, b, a, null, out string back);
            report = $"PersonalCar graph lanes {a.m_Entity.Index} to {b.m_Entity.Index}, A->B {there}, B->A {back}";
            return forward && blocked;
        }

        // LanesModifiedSystem indexes the master lane of a multilane road. Individual
        // physical lane connectivity is checked independently by RouteProbe.
        private static bool Target(EntityManager em, NativePathfindData graph, Entity edge,
            bool firstHalf, bool forward, out PathTarget target)
        {
            target = default;
            foreach (var sub in em.GetBuffer<SubLane>(edge, true))
            {
                var lane = sub.m_SubLane;
                if ((sub.m_PathMethods & PathMethod.Road) == 0 || !em.Exists(lane)
                    || em.HasComponent<Deleted>(lane) || em.HasComponent<Temp>(lane)
                    || !em.HasComponent<EdgeLane>(lane) || !em.HasComponent<CarLane>(lane)
                    || em.HasComponent<SlaveLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                var flags = em.GetComponentData<CarLane>(lane).m_Flags;
                if ((flags & (CarLaneFlags.Forbidden
                    | CarLaneFlags.PublicOnly | CarLaneFlags.SideConnection | CarLaneFlags.Twoway)) != 0) continue;
                var d = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                if ((d.y > d.x) != forward || (firstHalf ? d.x : d.y) == 0.5f || !graph.GetEdge(lane, out _)) continue;
                target = new PathTarget(edge, lane, 0.5f, 0f);
                return true;
            }
            return false;
        }

        internal static bool TrackTarget(EntityManager em, NativePathfindData graph, Entity edge, bool forward,
            bool start, out PathTarget target, int skip = 0)
        {
            target = default;
            foreach (var sub in em.GetBuffer<SubLane>(edge, true))
            {
                var lane = sub.m_SubLane;
                if ((sub.m_PathMethods & PathMethod.Track) == 0 || !em.HasComponent<TrackLane>(lane) ||
                    !em.HasComponent<EdgeLane>(lane) || em.HasComponent<Deleted>(lane) ||
                    em.HasComponent<Temp>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                var range = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                bool reversed = (range.y > range.x) != forward;
                bool shared = (em.GetComponentData<TrackLane>(lane).m_Flags & TrackLaneFlags.Twoway) != 0;
                if (reversed && !shared || ((start != reversed) ? range.x : range.y) == .5f ||
                    !graph.GetEdge(lane, out _)) continue;
                if (skip-- > 0) continue;
                target = new PathTarget(edge, lane, start != reversed ? .1f : .9f, 0f);
                return true;
            }
            return false;
        }

        // Transport trains use track-only paths. An adjacent road or a walk
        // between platforms cannot satisfy this query. Check every section.
        internal static PathfindParameters TrackSearch() => new PathfindParameters
        {
            m_Methods = PathMethod.Track,
            m_MaxSpeed = new float2(120f / 3.6f),
            m_WalkSpeed = new float2(20f / 3.6f),
            m_Weights = new PathfindWeights(1, 1, 1, 1),
            m_PathfindFlags = PathfindFlags.Stable | PathfindFlags.NoHeuristics,
            m_IgnoredRules = RuleFlags.ForbidCombustionEngines | RuleFlags.ForbidHeavyTraffic |
                RuleFlags.ForbidPrivateTraffic | RuleFlags.ForbidSlowTraffic | RuleFlags.AvoidBicycles,
            m_MaxResultCount = 1
        };

        // A positive check must visit every edge in order. A negative check must be
        // an actual unsuccessful search with both targets and no pathfinder error.
        internal static bool Query(EntityManager em, NativePathfindData graph, PathTarget start, PathTarget end,
            List<Entity> expected, out string report, List<PathElement> route = null, PathfindParameters? request = null)
        {
            var car = new Game.Prefabs.CarData
            {
                m_MaxSpeed = 120f / 3.6f,
                m_SizeClass = Game.Vehicles.SizeClass.Medium,
                m_EnergyType = Game.Vehicles.EnergyTypes.Fuel
            };
            var options = request ?? new PathfindParameters
            {
                m_Methods = Game.Vehicles.VehicleUtils.GetPathMethods(car),
                m_VehicleTypes = Game.Vehicles.CarTypes.PersonalCar,
                m_IgnoredRules = Game.Vehicles.VehicleUtils.GetIgnoredPathfindRules(car),
                m_MaxSpeed = new float2(car.m_MaxSpeed),
                m_Weights = new PathfindWeights(1f, 1f, 1f, 1f),
                m_PathfindFlags = PathfindFlags.Stable | PathfindFlags.NoHeuristics,
                m_MaxResultCount = 1
            };
            var action = new PathfindActionData(1, 1, Allocator.Temp, options,
                SetupTargetType.CurrentLocation, SetupTargetType.CurrentLocation);
            try
            {
                action.m_StartTargets[0] = start;
                action.m_EndTargets[0] = end;
                // Public synchronous entry point used by PathfindQueueSystem's workers.
                // No heuristics or public transport modes, so the last three tuning inputs are unused.
                PathfindJobs.PathfindJob.Execute(graph, Allocator.Temp, new Unity.Mathematics.Random(1234u),
                    default, 0f, 0f, ref action);
                if (action.m_Result.Length != 1)
                {
                    report = $"unexpected result count {action.m_Result.Length}";
                    return false;
                }
                var result = action.m_Result[0];
                string distance = result.m_Distance < 0 ? "no route" : $"{result.m_Distance:F2} m";
                report = $"{distance}, {result.m_PathLength} elements, {result.m_GraphTraversal} visited";
                if (result.m_ErrorCode != ErrorCode.None || result.m_TargetAvailability != PathTargetAvailability.HadTargets)
                {
                    report += $" ({result.m_ErrorCode}, {result.m_TargetAvailability})";
                    return false;
                }
                if (expected == null)
                    return result.m_Distance < 0 && result.m_PathLength == 0 && action.m_Path.Length == 0;
                if (!(result.m_Distance > 0) || result.m_PathLength != action.m_Path.Length
                    || result.m_Origin != start.m_Target || result.m_Destination != end.m_Target
                    || (result.m_Methods & options.m_Methods) == 0) return false;

                int index = 0;
                Entity last = Entity.Null;
                for (int i = 0; i < action.m_Path.Length; ++i)
                {
                    var step = action.m_Path[i];
                    route?.Add(new PathElement(step.m_Target, step.m_TargetDelta, step.m_Flags));
                    Entity lane = step.m_Target;
                    if (!em.Exists(lane) || !em.HasComponent<Owner>(lane)) return false;
                    Entity owner = em.GetComponentData<Owner>(lane).m_Owner;
                    if (!em.HasComponent<Game.Net.Edge>(owner) || owner == last) continue;
                    if (index >= expected.Count || expected[index] != owner) return false;
                    index += 2; // The chain alternates edge, node, edge.
                    last = owner;
                }
                return index == expected.Count + 1;
            }
            finally
            {
                action.Dispose();
            }
        }
    }
}
