using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using PathNode = Game.Pathfind.PathNode;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private static JArray Cubic(Bezier4x3 c) =>
            new JArray(Position(c.a), Position(c.b), Position(c.c), Position(c.d));

        // Each side of a road stops at the game's cut, often metres from
        // either the logical node or the design curve. Keep the triangular
        // patches at a split, even when one side collapses to a point.
        private static void Strip(JArray list, Segment shape)
        {
            var l = shape.m_Left;
            var r = shape.m_Right;
            if (math.all(l.a == 0) && math.all(l.d == 0) &&
                math.all(r.a == 0) && math.all(r.d == 0)) return;
            list.Add(new JObject { ["left"] = Cubic(l), ["right"] = Cubic(r) });
        }

        private static JArray Cap(EdgeNodeGeometry shape)
        {
            var list = new JArray();
            Strip(list, shape.m_Left);
            Strip(list, shape.m_Right);
            return list;
        }

        // Include the other side of a join onto an existing network. It
        // can be tens of metres from the new approaches at a Super Node.
        private JArray RetainedCaps(Entity node, HashSet<Entity> selected, System.Func<Entity, JArray> readLanes)
        {
            var caps = new JArray();
            var em = EntityManager;
            if (!em.HasBuffer<ConnectedEdge>(node)) return caps;
            foreach (var adjacent in em.GetBuffer<ConnectedEdge>(node, true))
            {
                var e = adjacent.m_Edge;
                if (selected.Contains(e) || em.HasComponent<Deleted>(e) ||
                    !em.HasComponent<Curve>(e) || !em.HasComponent<Edge>(e)) continue;
                var edge = em.GetComponentData<Edge>(e);
                var curve = em.GetComponentData<Curve>(e).m_Bezier;
                if (edge.m_Start == node && em.HasComponent<StartNodeGeometry>(e))
                    Add(e, curve.a, curve.b, em.GetComponentData<StartNodeGeometry>(e).m_Geometry);
                if (edge.m_End == node && em.HasComponent<EndNodeGeometry>(e))
                    Add(e, curve.d, curve.c, em.GetComponentData<EndNodeGeometry>(e).m_Geometry);
            }
            return caps;

            void Add(Entity owner, float3 point, float3 handle, EdgeNodeGeometry shape)
            {
                var strips = Cap(shape);
                if (strips.Count != 0)
                    caps.Add(new JObject { ["at"] = Position(point), ["handle"] = Position(handle),
                        ["strips"] = strips, ["lanes"] = readLanes(owner) });
            }
        }

        // PathNode indices are local to this snapshot. Matching endpoints
        // lets a client follow the actual lane across a fork, even when a
        // single movement consists of several cubics or crosses a median.
        private JObject LaneGeometry(IReadOnlyList<Entity> roads, int count)
        {
            var points = new Dictionary<PathNode, int>();
            var joins = new Dictionary<Entity, List<int>>();
            var lanes = new JArray();
            var nodes = new JArray();
            var surfaces = new JArray();
            var selected = new HashSet<Entity>();
            int Index(PathNode key)
            {
                if (!points.TryGetValue(key, out int i)) points.Add(key, i = points.Count);
                return i;
            }
            void Arm(Entity node, int section)
            {
                if (!joins.TryGetValue(node, out var arms)) joins.Add(node, arms = new List<int>());
                arms.Add(section);
            }
            JArray Boundary(Entity owner)
            {
                var result = new JArray();
                Read(owner, -1, false, result);
                return result;
            }
            void Read(Entity owner, int index, bool node, JArray target)
            {
                var em = EntityManager;
                if (!em.HasBuffer<SubLane>(owner)) return;
                foreach (var sub in em.GetBuffer<SubLane>(owner, true))
                {
                    var e = sub.m_SubLane;
                    if (!em.HasComponent<Curve>(e) || !em.HasComponent<Lane>(e) ||
                        em.HasComponent<Deleted>(e) || em.HasComponent<MasterLane>(e) ||
                        em.HasComponent<SecondaryLane>(e) || !node && !em.HasComponent<EdgeLane>(e)) continue;
                    bool track = em.HasComponent<TrackLane>(e);
                    if (!track && !PreviewLinks.Usable(em, e)) continue;
                    var path = em.GetComponentData<Lane>(e);
                    var item = new JObject
                    {
                        ["mode"] = track ? "rail" : "road",
                        ["from"] = Index(path.m_StartNode), ["to"] = Index(path.m_EndNode),
                        ["curve"] = Cubic(em.GetComponentData<Curve>(e).m_Bezier)
                    };
                    if (track && (em.GetComponentData<TrackLane>(e).m_Flags & TrackLaneFlags.Twoway) != 0)
                        item["twoWay"] = true;
                    if (!track && (em.GetComponentData<CarLane>(e).m_Flags & CarLaneFlags.Unsafe) != 0)
                        item["unsafe"] = true;
                    if (index >= 0) item[node ? "node" : "section"] = index;
                    target.Add(item);
                }
            }
            for (int i = 0; i < count; ++i)
            {
                var road = roads[i];
                selected.Add(road);
                var edge = EntityManager.GetComponentData<Edge>(road);
                Arm(edge.m_Start, i);
                Arm(edge.m_End, i);
                Read(road, i, false, lanes);
                if (!EntityManager.HasComponent<EdgeGeometry>(road)) continue;
                var shape = EntityManager.GetComponentData<EdgeGeometry>(road);
                var body = new JArray();
                Strip(body, shape.m_Start);
                Strip(body, shape.m_End);
                var surface = new JObject { ["section"] = i, ["body"] = body };
                if (EntityManager.HasComponent<StartNodeGeometry>(road))
                    surface["start"] = Cap(EntityManager.GetComponentData<StartNodeGeometry>(road).m_Geometry);
                if (EntityManager.HasComponent<EndNodeGeometry>(road))
                    surface["end"] = Cap(EntityManager.GetComponentData<EndNodeGeometry>(road).m_Geometry);
                surfaces.Add(surface);
            }
            foreach (var pair in joins)
            {
                if (!EntityManager.HasComponent<Node>(pair.Key)) continue;
                int index = nodes.Count;
                var retained = RetainedCaps(pair.Key, selected, Boundary);
                var node = new JObject
                {
                    ["at"] = Position(EntityManager.GetComponentData<Node>(pair.Key).m_Position),
                    ["sections"] = new JArray(pair.Value)
                };
                if (retained.Count != 0) node["retained"] = retained;
                nodes.Add(node);
                Read(pair.Key, index, true, lanes);
            }
            return new JObject { ["nodes"] = nodes, ["lanes"] = lanes, ["surfaces"] = surfaces };
        }
    }
}
