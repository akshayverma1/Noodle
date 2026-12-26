// Smoke build only. Read the regenerated physical lanes of an isolated test chain.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using PathMethod = Game.Pathfind.PathMethod;
using PathNode = Game.Pathfind.PathNode;

namespace Noodle.Mod
{
    internal static class RouteProbe
    {
        private sealed class Stage
        {
            internal readonly List<Lane> Lanes = new List<Lane>();
            internal readonly List<Lane> Caution = new List<Lane>();
            internal readonly List<(PathNode node, float side)> Entry = new List<(PathNode, float)>();
            internal readonly List<(PathNode node, float side)> Exit = new List<(PathNode, float)>();
            internal bool Junction;
            internal int Opposing, Unsafe;
        }

        internal static bool Check(EntityManager em, Entity approachEdge, Entity departureEdge, out string report,
            string requiredPair = null, Entity bidirectional = default, bool both = false, List<Entity> corridor = null)
        {
            try
            {
                var stages = new List<Stage>();
                var edgeIds = new List<int>();
                var chain = corridor ?? Chain(em, approachEdge, departureEdge);
                int opposing = 0, unsafeCount = 0;
                for (int i = 0; i < chain.Count; i += 2)
                {
                    Entity e = chain[i];
                    Edge edge = em.GetComponentData<Edge>(e);
                    bool forward = i == 0 ? edge.m_End == chain[1] : edge.m_Start == chain[i - 1];
                    var section = Read(em, e, false, forward, both || e == bidirectional);
                    opposing += section.Opposing;
                    stages.Add(section);
                    edgeIds.Add(e.Index);
                    if (i + 1 == chain.Count) break;
                    var junction = Read(em, chain[i + 1], true, true);
                    unsafeCount += junction.Unsafe;
                    stages.Add(junction);
                }

                var a = stages[0].Entry;
                var b = stages[stages.Count - 1].Exit;
                a.Sort((x, y) => x.side.CompareTo(y.side));
                b.Sort((x, y) => x.side.CompareTo(y.side));
                var direct = Pairs(stages, a, b, "A", "B");
                var safe = Pairs(stages, a, b, "A", "B", true);
                stages.Reverse();
                var reverse = Pairs(stages, b, a, "B", "A");
                bool matched = a.Count > 0 && a.Count == b.Count;
                for (int i = 1; i <= a.Count; ++i) matched &= direct.Contains($"A{i}->B{i}");
                if (requiredPair != null) matched = direct.Contains(requiredPair);
                report = $"lane graph edges [{string.Join(",", edgeIds)}], A {a.Count} lanes, B {b.Count} lanes, " +
                    $"forward [{string.Join(",", direct)}], reverse [{string.Join(",", reverse)}], " +
                    $"opposing pieces {opposing}, unsafe junction movements {unsafeCount}, " +
                    $"unsafe-only pairs [{string.Join(",", direct.FindAll(pair => !safe.Contains(pair)))}]";
                return matched && reverse.Count == 0 && opposing == 0;
            }
            catch (InvalidOperationException ex)
            {
                report = ex.Message;
                return false;
            }
        }

        // Reverse the order of owners for the reverse probe, never the lane direction.
        // Exact PathNode equality follows LaneSystem's links, including split edges.
        // No lateral lane changes are inferred between parallel lanes.
        private static List<string> Pairs(List<Stage> stages, List<(PathNode node, float side)> starts,
            List<(PathNode node, float side)> ends, string a, string b, bool safe = false)
        {
            var pairs = new List<string>();
            for (int i = 0; i < starts.Count; i++)
            {
                var reached = new HashSet<PathNode> { starts[i].node };
                foreach (var stage in stages)
                {
                    var next = new HashSet<PathNode>();
                    bool changed;
                    do
                    {
                        changed = false;
                        foreach (Lane lane in stage.Lanes)
                            if ((!safe || !stage.Caution.Contains(lane)) &&
                                (reached.Contains(lane.m_StartNode) || next.Contains(lane.m_StartNode)))
                                changed |= next.Add(lane.m_EndNode);
                    } while (changed);
                    // A zero-length junction can share the same path node on both edges.
                    if (stage.Junction) next.UnionWith(reached);
                    reached = next;
                    if (reached.Count == 0) break;
                }
                for (int j = 0; j < ends.Count; ++j)
                    if (reached.Contains(ends[j].node)) pairs.Add($"{a}{i + 1}->{b}{j + 1}");
            }
            return pairs;
        }

        private static bool Live(EntityManager em, Entity entity) =>
            em.Exists(entity) && !em.HasComponent<Deleted>(entity) && !em.HasComponent<Temp>(entity);

        // Alternating edges and their common nodes, starting at A and ending at B.
        internal static List<Entity> Chain(EntityManager em, Entity approach, Entity departure, bool track = false)
        {
            if (!Live(em, approach) || !em.HasComponent<Edge>(approach))
                throw new InvalidOperationException("Missing approach edge.");
            // Resolve the short physical corridor independently of the route
            // search. A ramp may have two continuing through roads at its ends.
            var seen = new HashSet<Entity> { approach };
            var queue = new Queue<List<Entity>>();
            queue.Enqueue(new List<Entity> { approach });
            while (queue.Count != 0 && seen.Count <= 128)
            {
                var chain = queue.Dequeue();
                Entity e = chain[chain.Count - 1];
                if (e == departure && chain.Count > 1) return chain;
                var edge = em.GetComponentData<Edge>(e);
                foreach (var node in new[] { edge.m_Start, edge.m_End })
                {
                    if (chain.Contains(node) || !Live(em, node) || !em.HasBuffer<ConnectedEdge>(node)) continue;
                    foreach (var item in em.GetBuffer<ConnectedEdge>(node, true))
                    {
                        Entity other = item.m_Edge;
                        if (!Live(em, other) || em.HasComponent<Road>(other) == track || !seen.Add(other)) continue;
                        var next = em.GetComponentData<Edge>(other);
                        if (next.m_Start != node && next.m_End != node)
                            throw new InvalidOperationException("Stale connected-edge reference.");
                        queue.Enqueue(new List<Entity>(chain) { node, other });
                    }
                }
            }
            throw new InvalidOperationException("No corridor between the requested edges.");
        }

        private static Stage Read(EntityManager em, Entity owner, bool junction, bool forward, bool allowOpposite = false)
        {
            var stage = new Stage { Junction = junction };
            if (!em.HasBuffer<SubLane>(owner))
                throw new InvalidOperationException($"Missing sublanes on {owner.Index}.");
            Bezier4x3 axis = junction ? default : em.GetComponentData<Curve>(owner).m_Bezier;
            if (!forward) axis = MathUtils.Invert(axis);
            float2 rightIn = MathUtils.Right(axis.b.xz - axis.a.xz);
            float2 rightOut = MathUtils.Right(axis.d.xz - axis.c.xz);
            foreach (var sub in em.GetBuffer<SubLane>(owner, true))
            {
                Entity e = sub.m_SubLane;
                if (!Live(em, e) || (sub.m_PathMethods & PathMethod.Road) == 0
                    || !em.HasComponent<CarLane>(e) || em.HasComponent<MasterLane>(e)
                    || em.HasComponent<SecondaryLane>(e)) continue;
                var car = em.GetComponentData<CarLane>(e);
                Entity prefab = em.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab;
                var data = em.GetComponentData<Game.Prefabs.CarLaneData>(prefab);
                if ((data.m_RoadTypes & RoadTypes.Car) == 0 || (car.m_Flags & CarLaneFlags.SideConnection) != 0)
                    continue;
                if ((car.m_Flags & CarLaneFlags.Twoway) != 0)
                    throw new InvalidOperationException($"Two-way lane {e.Index} on {owner.Index}.");

                Lane lane = em.GetComponentData<Lane>(e);
                if (!junction)
                {
                    if (!em.HasComponent<EdgeLane>(e)) continue;
                    float2 d = em.GetComponentData<EdgeLane>(e).m_EdgeDelta;
                    if (!forward) d = 1f - d;
                    if (allowOpposite && d.y < d.x) continue;
                    if (d.y <= d.x) ++stage.Opposing;
                    Bezier4x3 curve = em.GetComponentData<Curve>(e).m_Bezier;
                    if (d.x == 0) stage.Entry.Add((lane.m_StartNode, math.dot(curve.a.xz - axis.a.xz, rightIn)));
                    if (d.y == 0) stage.Entry.Add((lane.m_EndNode, math.dot(curve.d.xz - axis.a.xz, rightIn)));
                    if (d.x == 1) stage.Exit.Add((lane.m_StartNode, math.dot(curve.a.xz - axis.d.xz, rightOut)));
                    if (d.y == 1) stage.Exit.Add((lane.m_EndNode, math.dot(curve.d.xz - axis.d.xz, rightOut)));
                }
                else if (!em.HasComponent<NodeLane>(e) || (em.GetComponentData<NodeLane>(e).m_Flags
                         & (NodeLaneFlags.StartBicycleOnly | NodeLaneFlags.EndBicycleOnly)) != 0) continue;

                if ((car.m_Flags & (CarLaneFlags.Forbidden | CarLaneFlags.PublicOnly | CarLaneFlags.Runway)) != 0
                    || car.m_AccessRestriction != Entity.Null
                    || (data.m_RestrictedCarTypes & Game.Vehicles.CarTypes.PersonalCar) != 0) continue;
                if ((car.m_Flags & CarLaneFlags.Unsafe) != 0)
                {
                    ++stage.Unsafe;
                    stage.Caution.Add(lane);
                }
                stage.Lanes.Add(lane);
            }
            if (!junction && stage.Lanes.Count == 0)
                throw new InvalidOperationException($"No unrestricted car lanes on edge {owner.Index}.");
            return stage;
        }
    }
}
