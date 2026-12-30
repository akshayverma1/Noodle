using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private static float3 XYZ(JToken p)
        {
            var point = new float3((float)p["x"], (float)p["y"], (float)p["z"]);
            if (!math.all(math.isfinite(point))) throw new InvalidOperationException("Check the coordinates in the draft.");
            return point;
        }

        private RoadPlan PrepareRemoval(JObject op, JObject result)
        {
            var removed = new List<TopologyRecord.Section>();
            var ids = new HashSet<Entity>();
            var ends = new HashSet<Entity>();
            foreach (string key in op["edges"])
            {
                var id = Resolve(key);
                if (!ids.Add(id)) continue;
                if (!HighwaySection.HeightEdge(EntityManager, id))
                    throw new InvalidOperationException($"Section {key} is no longer an editable road, track or path.");
                var part = new TopologyRecord.Section(EntityManager, id);
                removed.Add(part);
                ends.Add(part.Start);
                ends.Add(part.End);
            }
            var boundary = new JArray();
            foreach (var end in ends)
            {
                foreach (var neighbor in EntityManager.GetBuffer<ConnectedEdge>(end, true))
                    if (!ids.Contains(neighbor.m_Edge))
                    {
                        boundary.Add(new JObject { ["node"] = EntityKey(end), ["edge"] = EntityKey(neighbor.m_Edge),
                            ["at"] = Position(EntityManager.GetComponentData<Node>(end).m_Position) });
                    }
            }
            result["boundary"] = boundary;
            result["removing"] = removed.Count;
            return new RoadPlan(removed[0].Type, Array.Empty<NetCourse>(), originals: Array.Empty<Entity>())
                { Remove = removed, Restore = new List<TopologyRecord.Section>() };
        }

        // The offline worker and the live tools both emit Noodle native
        // cubics. Submit those exact curves with shared logical CoursePoses.
        // Split an existing host once, even when several exits reference it.
        private RoadPlan PrepareModel(JObject op, JObject result)
        {
            var nodes = new List<(Entity id, float3 position)>();
            var cuts = new Dictionary<Entity, SortedDictionary<float, float3>>();
            foreach (JObject node in op["nodes"])
            {
                var point = XYZ(node["at"]);
                var live = Entity.Null;
                if (node["anchor"] is JObject anchor)
                {
                    var (road, t, hit) = LocateAnchor(anchor);
                    if (!(t >= 0 && t <= 1) || math.distance(hit, XYZ(anchor["point"])) > .05f)
                        throw new InvalidOperationException("An approach has moved. Refresh the survey and draft.");
                    if (t == 0 || t == 1)
                    {
                        live = t == 0 ? road.Ends.m_Start : road.Ends.m_End;
                        point = EntityManager.GetComponentData<Node>(live).m_Position;
                    }
                    else
                    {
                        point = hit;
                        if (!cuts.TryGetValue(road.Id, out var parts))
                            cuts[road.Id] = parts = new SortedDictionary<float, float3>();
                        parts[t] = point;
                    }
                }
                nodes.Add((live, point));
            }
            var data = terrain.GetHeightData(true);
            var courses = new List<NetCourse>();
            var types = new List<Entity>();
            var removed = new List<TopologyRecord.Section>();
            var restore = new List<TopologyRecord.Section>();
            foreach (JObject span in op["sections"])
            {
                var type = Network((string)span["network"]);
                var start = nodes[(int)span["start"]];
                var end = nodes[(int)span["end"]];
                var c = span["curve"];
                var curve = new Bezier4x3(XYZ(c[0]), XYZ(c[1]), XYZ(c[2]), XYZ(c[3]));
                if (type.Reverse)
                {
                    (start, end) = (end, start);
                    curve = MathUtils.Invert(curve);
                }
                var course = RoadPlan.Course(curve, start.id, end.id, 0, 1);
                RoadPlan.SetJunctions(ref course, start.position, end.position);
                ElevationProfile.SetOffsets(ref data, ref course,
                    EntityManager.GetComponentData<NetGeometryData>(type.Prefab).m_ElevationLimit);
                if (span["quay"] != null)
                    ElevationProfile.SetQuay(ref course, ((string)span["quay"] == "left") != type.Reverse);
                types.Add(type.Prefab);
                courses.Add(course);
                restore.Add(null);
            }
            result["plannedSections"] = courses.Count;
            result["splitHosts"] = cuts.Count;
            foreach (var pair in cuts)
            {
                var host = new TopologyRecord.Section(EntityManager, pair.Key);
                removed.Add(host);
                var source = host.Course;
                var origin = source.m_StartPosition;
                float previous = 0;
                pair.Value[1] = source.m_EndPosition.m_Position;
                foreach (var cut in pair.Value)
                {
                    var curve = MathUtils.Cut(source.m_Curve, new float2(previous, cut.Key));
                    var part = RoadPlan.Course(curve, origin.m_Entity, cut.Key == 1 ? host.End : Entity.Null, 0, 1);
                    RoadPlan.SetJunctions(ref part, origin.m_Position, cut.Value);
                    ElevationProfile.KeepOffsets(EntityManager, ref part, host.Id);
                    types.Add(host.Type);
                    courses.Add(part);
                    restore.Add(host);
                    origin = part.m_EndPosition;
                    previous = cut.Key;
                }
            }
            var model = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray()) { Layout = true };
            if (removed.Count > 0)
            {
                model.Remove = removed;
                model.Restore = restore;
            }
            return model;
        }

        private JObject ModelDelta(JObject op)
        {
            JObject Describe(int id, float3 p)
            {
                var info = new JObject { ["section"] = id, ["at"] = Position(p) };
                if (op["sections"] is JArray parts && id < parts.Count) info["route"] = parts[id]["route"];
                return info;
            }
            var delta = new JObject();
            int missing = geometry.IncompletePart;
            if (missing >= 0 && missing < plan.Courses.Length)
                delta["incomplete"] = Describe(missing, MathUtils.Position(plan.Courses[missing].m_Curve,.5f));
            float horizontal = 0, vertical = 0;
            int changed = 0;
            for (int i = 0; i < geometry.Count; ++i)
            {
                int part = geometry.PartIndex(i);
                var expected = plan.Courses[part].m_Curve;
                var actual = EntityManager.GetComponentData<Curve>(geometry.Roads[i]).m_Bezier;
                if (!CourseSlice.Match(expected, actual, out _, out var slice)) { ++changed; continue; }
                for (int j = 0; j <= 8; j++)
                {
                    float t = j / 8f;
                    var p = MathUtils.Position(slice, t);
                    var d = p - MathUtils.Position(actual, t);
                    if (math.abs(d.y) > vertical)
                    {
                        vertical = math.abs(d.y);
                        if (vertical > .01f) delta["heightAt"] = Describe(part, p);
                    }
                    if (math.length(d.xz) > horizontal)
                    {
                        horizontal = math.length(d.xz);
                        if (horizontal > .01f) delta["planAt"] = Describe(part, p);
                    }
                }
            }
            delta["maxPlanShift"] = horizontal;
            delta["maxHeightShift"] = vertical;
            delta["unmatched"] = changed;
            delta["previewSections"] = geometry.Count;
            return delta;
        }
    }
}
