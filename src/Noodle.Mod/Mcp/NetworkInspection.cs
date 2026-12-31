using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using SubLane = Game.Net.SubLane;
using CarLane = Game.Net.CarLane;
using TrackLane = Game.Net.TrackLane;
using Newtonsoft.Json.Linq;
using Noodle.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private void CheckBuildings(JObject result)
        {
            var samples = new List<(float3 position, float radius)>();
            var min = new float2(float.PositiveInfinity);
            var max = new float2(float.NegativeInfinity);
            for (int i = 0; i < geometry.Count; ++i)
            {
                var id = geometry.Roads[i];
                var curve = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                var type = Highways.Find(EntityManager.GetComponentData<PrefabRef>(id).m_Prefab);
                float radius = (type?.Width ?? 8) * .5f;
                float length = math.distance(curve.a, curve.b) + math.distance(curve.b, curve.c) + math.distance(curve.c, curve.d);
                int intervals = math.max(1, (int)math.ceil(length / 4));
                for (int j = 0; j <= intervals; ++j)
                {
                    var p = MathUtils.Position(curve, (float)j / intervals);
                    samples.Add((p, radius));
                    min = math.min(min, p.xz - radius);
                    max = math.max(max, p.xz + radius);
                }
            }
            NearbyBuildings(result, min, max, (t, size) =>
            {
                var inverse = math.inverse(t.m_Rotation);
                foreach (var sample in samples)
                {
                    var p = math.mul(inverse, sample.position - t.m_Position);
                    if (p.y > -6 && p.y < size.y + 5 && InFootprint(p, size, sample.radius)) return true;
                }
                return false;
            });
        }

        private void InspectErrors(JObject result)
        {
            var problems = new JArray();
            using var icons = toolErrors.ToEntityArray(Allocator.Temp);
            foreach (var id in icons)
            {
                if (!PreviewError(id, out var owner, out var reason)) continue;
                var problem = new JObject { ["reason"] = reason.ToString() };
                if (EntityManager.HasComponent<Game.Objects.Transform>(owner))
                    problem["at"] = Position(EntityManager.GetComponentData<Game.Objects.Transform>(owner).m_Position);
                else if (EntityManager.HasComponent<Curve>(owner))
                    problem["at"] = Position(MathUtils.Position(EntityManager.GetComponentData<Curve>(owner).m_Bezier, .5f));
                else if (EntityManager.HasComponent<Node>(owner))
                    problem["at"] = Position(EntityManager.GetComponentData<Node>(owner).m_Position);
                if (EntityManager.HasComponent<Game.Objects.Pillar>(owner)) problem["support"] = true;
                problems.Add(problem);
            }
            if (problems.Count > 0) result["problems"] = problems;
        }

        private void InspectSite(JObject request, JObject result)
        {
            RefreshCatalog();
            var selected = new List<Entity>();
            if (request["edges"] is JArray list)
            {
                var seen = new HashSet<Entity>();
                foreach (var item in list)
                {
                    var id = Resolve((string)item);
                    if (!networks.MatchesIgnoreFilter(id) || HighwaySection.Read(EntityManager, id, true) == null)
                        throw new InvalidOperationException("Choose roads, tracks or paths from the current survey.");
                    if (seen.Add(id)) selected.Add(id);
                }
            }
            else
            {
                float3 center = request["center"] == null ? (float3)cameras.gamePlayController.pivot : XZ(request["center"]);
                using var edges = networks.ToEntityArray(Allocator.Temp);
                foreach (var id in edges)
                    if (InSquare(id, center, (float)request["radius"], out _) && HighwaySection.Read(EntityManager, id, true) != null)
                        selected.Add(id);
            }
            InspectNetwork(result, selected, selected.Count, true, true);
            if ((bool?)request["geometry"] == true)
            {
                result["edges"] = new JArray(selected.ConvertAll(EntityKey));
                result["laneGeometry"] = LaneGeometry(selected, selected.Count);
            }
        }

        private static double PeakGrade(Bezier4x3 curve)
        {
            NativePoint WorldPoint(float3 p) => new NativePoint(p.x, -p.z, p.y);
            return GradeExtrema.Measure(WorldPoint(curve.a), WorldPoint(curve.b),
                WorldPoint(curve.c), WorldPoint(curve.d)).Magnitude;
        }

        // Read the native preview or live graph after Cities has inserted
        // portals and supports. Movements stay advisory, just as in Draw.
        private void InspectNetwork(JObject result, IReadOnlyList<Entity> roads, int count, bool trace, bool applied = false)
        {
            int bridges = 0, tunnels = 0;
            double maxGrade = 0;
            for (int i = 0; i < count; ++i)
            {
                var road = roads[i];
                if (PreviewGeometry.OpenBridge(EntityManager, road)) bridges++;
                if (PreviewGeometry.Tunnel(EntityManager, road)) tunnels++;
                var c = EntityManager.GetComponentData<Curve>(road).m_Bezier;
                maxGrade = Math.Max(maxGrade, PeakGrade(c));
            }
            result["maxGrade"] = Math.Round(maxGrade, 2);
            result["sections"] = count;
            result["bridgeSections"] = bridges;
            result["tunnelSections"] = tunnels;
            if (trace) TraceRoutes(result, roads, count, applied);
        }

        // A node position has only one y value. Inspect the game's actual
        // car/track lane curves across the junction for a level patch.
        private JObject JunctionHeights(Entity node, List<Entity> approaches)
        {
            var position = EntityManager.GetComponentData<Node>(node).m_Position;
            float offset = 0, low = float.MaxValue, high = float.MinValue;
            foreach (var id in approaches)
            {
                var c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                var mouth = EntityManager.GetComponentData<Edge>(id).m_Start == node ? c.a : c.d;
                offset = math.max(offset, math.distance(mouth.xz,position.xz));
                low = math.min(low,mouth.y);
                high = math.max(high,mouth.y);
            }
            if (offset < .75f) return null;
            float longest = 0, change = 0;
            double steepest = 0;
            int count = 0;
            if (EntityManager.HasBuffer<SubLane>(node))
            foreach (var sub in EntityManager.GetBuffer<SubLane>(node,true))
            {
                var id = sub.m_SubLane;
                if (!EntityManager.HasComponent<Curve>(id) ||
                    !(EntityManager.HasComponent<CarLane>(id) || EntityManager.HasComponent<TrackLane>(id))) continue;
                var c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                float span = math.distance(c.a.xz,c.d.xz);
                if (span > longest) { longest = span; change = c.d.y-c.a.y; }
                double peak = PeakGrade(c);
                if (!double.IsInfinity(peak)) steepest = Math.Max(steepest, peak);
                ++count;
            }
            return new JObject { ["at"] = Position(position), ["mouthOffset"] = offset, ["mouthHeightRange"] = high-low,
                ["lanes"] = count, ["longestLaneSpan"] = longest, ["laneRise"] = change,
                ["peakLaneGrade"] = steepest, ["level"] = count > 0 && steepest < .05f };
        }

        // Check each ordered pair once. A route must also make it across all
        // two-arm joins, including the portal cuts the game made on our behalf.
        private void TraceRoutes(JObject result, IReadOnlyList<Entity> roads, int count, bool applied = false)
        {
            var joins = new Dictionary<Entity, List<Entity>>();
            var types = new Dictionary<Entity, HighwayCatalog.Entry>();
            var indices = new Dictionary<Entity, int>();
            void Arm(Entity node, Entity road)
            {
                if (!joins.TryGetValue(node, out var arms)) joins[node] = arms = new List<Entity>();
                arms.Add(road);
            }
            for (int i = 0; i < count; ++i)
            {
                var road = roads[i];
                indices[road] = i;
                var edge = EntityManager.GetComponentData<Edge>(road);
                types[road] = Highways.Find(EntityManager.GetComponentData<PrefabRef>(road).m_Prefab);
                Arm(edge.m_Start, road);
                Arm(edge.m_End, road);
            }
            var turnCheck = new PreviewLinks();
            var issues = new JArray();
            var heights = new JArray();
            var ends = new List<Entity>();
            var turns = new Dictionary<(Entity road, Entity at), List<Entity>>();
            int junctions = 0, carTurns = 0;
            Entity Other(Entity road, Entity node)
            {
                var e = EntityManager.GetComponentData<Edge>(road);
                return e.m_Start == node ? e.m_End : e.m_Start;
            }
            bool CanEnter(Entity road, Entity node)
            {
                var type = types[road];
                return type != null && (type.Back > 0 || type.Reverse !=
                    (EntityManager.GetComponentData<Edge>(road).m_Start == node));
            }
            foreach (var pair in joins)
            {
                var arms = pair.Value;
                var node = pair.Key;
                if (arms.Count == 1) { ends.Add(node); continue; }
                var profile = JunctionHeights(node, arms);
                if (profile != null)
                {
                    profile["sections"] = new JArray(arms.ConvertAll(road => indices[road]));
                    heights.Add(profile);
                }
                if (arms.Count >= 3) ++junctions;
                var outgoing = new HashSet<Entity>();
                foreach (var a in arms)
                {
                    var type = types[a];
                    if (type == null) continue;
                    foreach (var b in arms)
                    {
                        var target = types[b];
                        if (a == b || target == null || type.Track != target.Track || type.Path != target.Path) continue;
                        bool through = type.Path ? Pathway.Through(EntityManager, a, node, b, true) :
                            type.Rail ? TrackGeometry.Routes(EntityManager, a, node, b) > 0 :
                            turnCheck.CanDrive(EntityManager, a, node, b);
                        if (!through) continue;
                        if (!turns.TryGetValue((a, node), out var links)) turns[(a, node)] = links = new List<Entity>();
                        links.Add(b);
                        outgoing.Add(b);
                        if (type.Road && arms.Count >= 3) ++carTurns;
                    }
                }
                if (arms.Exists(a => types[a]?.Road == true &&
                    (CanEnter(a, Other(a, node)) && !turns.ContainsKey((a, node)) || CanEnter(a, node) && !outgoing.Contains(a))))
                    issues.Add(Position(EntityManager.GetComponentData<Node>(node).m_Position));
            }
            int cars = 0, rail = 0, paths = 0;
            if (heights.Count != 0) result["junctionProfiles"] = heights;
            var ports = new JArray();
            foreach (var start in ends)
            {
                var first = joins[start][0];
                var destinations = new JArray();
                var port = Position(EntityManager.GetComponentData<Node>(start).m_Position);
                port["to"] = destinations;
                port["network"] = types[first]?.PrefabName;
                port["entry"] = CanEnter(first, start);
                if (applied)
                    port["anchor"] = new JObject { ["edge"] = EntityKey(first),
                        ["t"] = EntityManager.GetComponentData<Edge>(first).m_Start == start ? 0 : 1 };
                ports.Add(port);
                if (!CanEnter(first, start)) continue;
                var queue = new Queue<(Entity road, Entity at)>();
                var visited = new HashSet<(Entity, Entity)>();
                queue.Enqueue((first, Other(first, start)));
                while (queue.Count != 0)
                {
                    var next = queue.Dequeue();
                    if (!visited.Add(next)) continue;
                    if (joins[next.at].Count == 1 && next.at != start)
                    {
                        destinations.Add(ends.IndexOf(next.at));
                        if (types[first].Path) ++paths;
                        else if (types[first].Rail) ++rail;
                        else ++cars;
                    }
                    if (turns.TryGetValue(next, out var links))
                        foreach (var link in links) queue.Enqueue((link, Other(link, next.at)));
                }
            }
            result["junctions"] = junctions;
            result["openEnds"] = ends.Count;
            result["carTurns"] = carTurns;
            result["carRoutes"] = cars;
            result["railRoutes"] = rail;
            result["pathRoutes"] = paths;
            result["ports"] = ports;
            if (issues.Count > 0) result["checkTrafficAt"] = issues;
        }
    }
}
