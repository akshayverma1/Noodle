using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        // Move only an exposed endpoint. The shared junctions remain fixed
        // and Draw handles the new approach's tangent, grade and native snap.
        private JArray JoinApproaches(List<(DrawSession draft, HighwayCatalog.Entry type)> routes, float radius)
        {
            var degree = new Dictionary<float3, int>();
            float3 Key(DrawPoint p) => new float3(p.At.x, (float)p.Elevation, p.At.z);
            foreach (var (draft, _) in routes)
                for (int i = 0; i < draft.Count; i++)
                {
                    var key = Key(draft[i]);
                    degree.TryGetValue(key, out int count);
                    degree[key] = count + (i == 0 || i == draft.Count - 1 ? 1 : 2);
                }
            var ends = new Dictionary<Entity, List<(DrawSession draft, int index)>>();
            foreach (var (draft, type) in routes)
            {
                if (!ends.TryGetValue(type.Prefab, out var list))
                    ends[type.Prefab] = list = new List<(DrawSession, int)>();
                if (degree[Key(draft.First)] == 1) list.Add((draft, 0));
                if (degree[Key(draft.Last)] == 1) list.Add((draft, draft.Count - 1));
            }

            var matches = new List<(float score, DrawSession draft, int index, DrawPoint target)>();
            using var ids = networks.ToEntityArray(Allocator.Temp);
            foreach (var id in ids)
            {
                var prefab = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                if (!ends.TryGetValue(prefab, out var ports) || ports.Count == 0) continue;
                var road = EntityManager.GetComponentData<Edge>(id);
                void Check(Entity node, bool atEnd)
                {
                    if (HighwaySection.Degree(EntityManager, node) != 1) return;
                    var position = EntityManager.GetComponentData<Node>(node).m_Position;
                    HighwaySection section = null;
                    foreach (var (draft, index) in ports)
                    {
                        bool first = index == 0;
                        var p = Key(draft[index]);
                        float gap = math.distance(p, position);
                        if (gap > radius) continue;
                        section ??= HighwaySection.Read(EntityManager, id, true);
                        if (section == null) return;
                        var target = new DrawPoint(position, section, atEnd);
                        if (!target.Allows(first, false)) continue;
                        var neighbour = draft[first ? 1 : index - 1].At.xz;
                        float sign = first ? -1 : 1;
                        var axis = math.normalizesafe(p.xz - neighbour) * sign;
                        var aim = math.normalizesafe(position.xz - neighbour) * sign;
                        float align = math.min(math.dot(axis, aim), math.dot(target.Heading(first), aim));
                        // Do not mistake an end pointing away, or on another
                        // level of the same motorway, for an approaching road.
                        if (align < .7f || math.abs(position.y - p.y) > 4 + gap * .12f) continue;
                        matches.Add((gap + 80 * (1 - align), draft, index, target));
                    }
                }
                Check(road.m_Start, false);
                Check(road.m_End, true);
            }
            matches.Sort((a, b) => a.score.CompareTo(b.score));
            var used = new HashSet<Entity>();
            var joined = new JArray();
            foreach (var (_, draft, index, target) in matches)
            {
                if (draft[index].Attached || used.Contains(target.Node) || !draft.Move(index, target)) continue;
                used.Add(target.Node);
                joined.Add(new JObject { ["edge"] = EntityKey(target.Road.Id), ["t"] = target.AtEnd ? 1 : 0,
                    ["at"] = Position(target.At) });
            }
            return joined;
        }
    }
}
