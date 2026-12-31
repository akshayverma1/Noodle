using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private EntityQuery networks, structures, buildings, assets;

        private void CreateSurvey()
        {
            CreatePlaces();
            networks = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Owner>());
            structures = GetEntityQuery(ComponentType.ReadOnly<Game.Objects.Static>(), ComponentType.ReadOnly<Transform>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Owner>());
            buildings = GetEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Transform>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Owner>());
            assets = GetEntityQuery(ComponentType.ReadOnly<StaticObjectData>(), ComponentType.ReadOnly<ObjectData>(),
                ComponentType.Exclude<Deleted>());
        }

        private static string EntityKey(Entity e) => e.Index + "." + e.Version;

        private bool TryResolveSection(string key)
        {
            try { return EntityManager.HasComponent<Edge>(Resolve(key)); }
            catch (InvalidOperationException) { return false; }
        }

        private Entity Resolve(string id)
        {
            var fields = (id ?? "").Split('.');
            if (fields.Length == 2 && int.TryParse(fields[0], out var index) && index > 0 &&
                int.TryParse(fields[1], out var version))
            {
                var e = new Entity { Index = index, Version = version };
                if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e) &&
                    !EntityManager.HasComponent<Temp>(e) && !EntityManager.HasComponent<Owner>(e)) return e;
            }
            throw new InvalidOperationException($"Selection {id} is no longer available. Survey the site again.");
        }

        private string AssetName(Entity type) => prefabs.TryGetPrefab<PrefabBase>(type, out var prefab)
            ? prefab.name : EntityKey(type);

        private static JObject Position(float3 p) => new JObject { ["x"] = p.x, ["z"] = p.z, ["y"] = p.y };
        private static float3 XZ(JToken p) => new float3((float)p["x"], 0, (float)p["z"]);
        private float3 Ground(JToken p)
        {
            var data = terrain.GetHeightData(true);
            var at = XZ(p);
            at.y = TerrainUtils.SampleHeight(ref data, at);
            return at;
        }

        private float3 ObjectSize(Entity prefab)
        {
            float3 size = EntityManager.HasComponent<ObjectGeometryData>(prefab)
                ? EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Size : default;
            if (EntityManager.HasComponent<BuildingData>(prefab))
                size.xz = math.max(size.xz, (float2)EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize * 8f);
            return size;
        }

        // Anarchy can keep both a building and the road passing through it.
        // Report these separately from actual demolitions requiring review.
        private void NearbyBuildings(JObject result, float2 min, float2 max, Func<Transform, float3, bool> touches)
        {
            var found = new JArray();
            using var ids = buildings.ToEntityArray(Allocator.Temp);
            foreach (var id in ids)
            {
                var t = EntityManager.GetComponentData<Transform>(id);
                var prefab = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                var size = ObjectSize(prefab);
                float radius = math.length(size.xz) * .5f;
                if (math.any(t.m_Position.xz < min - radius) || math.any(t.m_Position.xz > max + radius) ||
                    !touches(t, size)) continue;
                found.Add(new JObject { ["object"] = EntityKey(id), ["name"] = AssetName(prefab),
                    ["at"] = Position(t.m_Position) });
            }
            if (found.Count == 0) return;
            result["nearBuildings"] = found;
            result["warning"] = ((string)result["warning"] + " Check nearby buildings for overlap.").TrimStart();
        }

        private static bool InFootprint(float3 local, float3 size, float radius) =>
            math.lengthsq(math.max(0, math.abs(local.xz) - size.xz * .5f)) <= radius * radius;

        private bool InSquare(Entity id, float3 center, float radius, out Bezier4x3 c)
        {
            c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
            var min = math.min(math.min(c.a.xz, c.b.xz), math.min(c.c.xz, c.d.xz));
            var max = math.max(math.max(c.a.xz, c.b.xz), math.max(c.c.xz, c.d.xz));
            return math.all(min <= center.xz + radius) && math.all(max >= center.xz - radius);
        }

        // The site plan and native preview use the same cubic and height
        // conventions. Only live sections get selectable entity handles.
        private JObject SurveyCurve(Entity id, Bezier4x3 c, float width, bool rail, bool path, int forward, int back)
        {
            var wall = PreviewGeometry.QuayLeft(PreviewGeometry.EdgeFlags(EntityManager, id));
            return new JObject
            {
                ["forward"] = forward, ["back"] = back, ["width"] = width,
                ["mode"] = path ? "path" : rail ? "rail" : "road",
                ["structure"] = wall.HasValue ? (wall.Value ? "quay-left" : "quay-right") :
                    PreviewGeometry.Tunnel(EntityManager, id) ? "tunnel" :
                    PreviewGeometry.OpenBridge(EntityManager, id) ? "elevated" : "surface",
                ["curve"] = new JArray(Position(c.a), Position(c.b), Position(c.c), Position(c.d))
            };
        }

        private JArray PreviewCurves()
        {
            var result = new JArray();
            for (int i = 0; i < geometry.Count; ++i)
            {
                var id = geometry.Roads[i];
                var r = Highways.Find(EntityManager.GetComponentData<PrefabRef>(id).m_Prefab);
                if (r == null) continue;
                var item = SurveyCurve(id, EntityManager.GetComponentData<Curve>(id).m_Bezier,
                    r.Width, r.Rail, r.Path, r.Reverse ? r.Back : r.Lanes, r.Reverse ? r.Lanes : r.Back);
                item["part"] = geometry.PartIndex(i);
                item["reversed"] = r.Reverse;
                result.Add(item);
            }
            return result;
        }

        private void Survey(JObject request, JObject result)
        {
            Anarchy.Enter(World, toolID);
            var centre = request["center"] == null ? (float3)cameras.gamePlayController.pivot : XZ(request["center"]);
            float radius = (float?)request["radius"] ?? 250;
            if ((bool?)request["selection"] == true || request["selection"] == null && request["center"] == null && !Design.Site.Empty)
            {
                var area = Design.Site.Bounds();
                centre = area.center;
                radius = (float?)request["radius"] ?? area.radius + 30;
            }
            if (!Design.Site.Empty) result["selection"] = SiteSelection();
            var data = terrain.GetHeightData(true);
            centre.y = TerrainUtils.SampleHeight(ref data, centre);
            var water = World.GetExistingSystemManaged<WaterSystem>().GetSurfaceData(out var ready);
            ready.Complete();
            int n = math.clamp((int)request["samples"], 2, 129);
            var grid = new JArray();
            var depths = new JArray();
            bool wet = false;
            for (int j = 0; j < n; ++j)
            {
                var row = new JArray();
                var depthRow = new JArray();
                for (int i = 0; i < n; ++i)
                {
                    var p = centre;
                    p.xz += (new float2(i, j) * (2f / (n - 1)) - 1) * radius;
                    row.Add(math.round(TerrainUtils.SampleHeight(ref data, p) * 100) / 100);
                    float depth = math.max(0, WaterUtils.SampleDepth(ref water, p));
                    depthRow.Add(math.round(depth * 100) / 100);
                    wet |= depth > .01f;
                }
                grid.Add(row);
                depths.Add(depthRow);
            }
            result["center"] = Position(centre);
            result["radius"] = radius;
            result["leftHandTraffic"] = config.leftHandTraffic;
            result["defaults"] = new JObject { ["roadGrade"] = Mod.Settings?.RoadGrade ?? NoodleSettings.RoadDefault,
                ["railGrade"] = Mod.Settings?.RailGrade ?? NoodleSettings.RailDefault,
                ["eased"] = Mod.Settings?.Bloss == true };
            result["anarchy"] = Anarchy.Enabled;
            result["heights"] = grid;
            if (wet) result["waterDepths"] = depths;
            bool overview = (bool?)request["overview"] == true;
            if (!overview) result["catalog"] = Catalog(new JObject { ["kind"] = "networks" });
            var ends = new List<(float distance, JObject port)>();
            int sections = 0;
            var roads = new JArray();
            using (var edges = networks.ToEntityArray(Allocator.Temp))
            foreach (var id in edges)
            {
                if (!InSquare(id, centre, radius, out var c)) continue;
                var road = HighwaySection.Read(EntityManager, id, true);
                if (road == null) continue;
                if (overview)
                {
                    ++sections;
                    void Endpoint(Entity node, bool end)
                    {
                        if (HighwaySection.Degree(EntityManager, node) != 1) return;
                        var p = EntityManager.GetComponentData<Node>(node).m_Position;
                        if (math.any(math.abs(p.xz - centre.xz) > radius)) return;
                        ends.Add((math.distancesq(p.xz, centre.xz), new JObject {
                            ["at"] = Position(p), ["network"] = AssetName(road.Type),
                            ["anchor"] = new JObject { ["edge"] = EntityKey(id), ["t"] = end ? 1 : 0 },
                            ["out"] = end ? road.Forward : road.Backward, ["in"] = end ? road.Backward : road.Forward
                        }));
                    }
                    Endpoint(road.Ends.m_Start, false);
                    Endpoint(road.Ends.m_End, true);
                    continue;
                }
                var item = SurveyCurve(id, c, road.Width, road.Rail, road.Path, road.Forward, road.Backward);
                item["edge"] = EntityKey(id);
                item["network"] = AssetName(road.Type);
                var street = Label(Street(id));
                if (street != null) item["name"] = street;
                if (!Design.Site.Empty) item["selected"] = Design.Site.Touches(c, road.Width);
                item["start"] = EntityKey(road.Ends.m_Start);
                item["end"] = EntityKey(road.Ends.m_End);
                // Offset mouths can be metres away from the shared logical
                // node. Keep both locations for drafting a new branch.
                var start = EntityManager.GetComponentData<Node>(road.Ends.m_Start).m_Position;
                var end = EntityManager.GetComponentData<Node>(road.Ends.m_End).m_Position;
                if (math.distance(start, c.a) > .01f) item["startNode"] = Position(start);
                if (math.distance(end, c.d) > .01f) item["endNode"] = Position(end);
                item["startDegree"] = HighwaySection.Degree(EntityManager, road.Ends.m_Start);
                item["endDegree"] = HighwaySection.Degree(EntityManager, road.Ends.m_End);
                roads.Add(item);
            }
            if (overview)
            {
                ends.Sort((a,b) => a.distance.CompareTo(b.distance));
                result["sections"] = sections;
                result["openEnds"] = ends.Count;
                result["nearestEnds"] = new JArray(ends.GetRange(0, Math.Min(32, ends.Count)).ConvertAll(item => item.port));
            }
            else result["roads"] = roads;
            var objects = new JArray();
            int trees = 0, lots = 0, props = 0;
            using (var ids = structures.ToEntityArray(Allocator.Temp))
            foreach (var id in ids)
            {
                var t = EntityManager.GetComponentData<Transform>(id);
                if (math.any(math.abs(t.m_Position.xz - centre.xz) > radius + 256) ||
                    EntityManager.HasComponent<Game.Objects.Pillar>(id)) continue;
                var prefab = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                var size = ObjectSize(prefab);
                if (math.any(math.abs(t.m_Position.xz - centre.xz) > radius + math.length(size.xz) * .5f)) continue;
                bool tree = EntityManager.HasComponent<Game.Objects.Tree>(id);
                if (tree && ++trees > ((bool?)request["trees"] == true ? 5000 : 0)) continue;
                bool building = EntityManager.HasComponent<Game.Buildings.Building>(id);
                if (overview)
                {
                    if (building) ++lots;
                    else if (!tree) ++props;
                    continue;
                }
                objects.Add(new JObject { ["object"] = EntityKey(id), ["name"] = AssetName(prefab),
                    ["at"] = Position(t.m_Position), ["size"] = Position(size),
                    ["selected"] = !Design.Site.Empty && Design.Site.Contains(t.m_Position.xz),
                    ["yaw"] = math.degrees(math.atan2(math.forward(t.m_Rotation).x, math.forward(t.m_Rotation).z)),
                    ["kind"] = tree ? "tree" : building ? "building" : "prop" });
            }
            if (overview)
            {
                result["buildingCount"] = lots;
                result["propCount"] = props;
            }
            else
            {
                SurveySupports(centre, radius, objects);
                result["objects"] = objects;
            }
            result["treeCount"] = trees;
        }

        private JArray Catalog(JObject request)
        {
            var list = new JArray();
            string query = (string)request["query"] ?? "";
            bool Match(string name) => name?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            string category = (string)request["kind"];
            if (category != "networks")
            {
                using var ids = assets.ToEntityArray(Allocator.Temp);
                foreach (var id in ids)
                {
                    if (!Placeable(id)) continue;
                    string kind = EntityManager.HasComponent<TreeData>(id) ? "tree" :
                        EntityManager.HasComponent<BuildingData>(id) ? "building" : "prop";
                    if (category != "objects" && category != kind) continue;
                    string name = AssetName(id);
                    if (!Match(name)) continue;
                    list.Add(new JObject { ["asset"] = EntityKey(id), ["name"] = name, ["size"] = Position(ObjectSize(id)),
                        ["kind"] = kind });
                }
            }
            else
            {
                RefreshCatalog();
                // When several prefabs have the same lane counts, send the
                // planner Noodle's choice. A stock street shouldn't widen
                // into a gravel alley or a gate just because it sorted first.
                var layouts = new HashSet<(bool highway, int lanes, int back)>();
                var ambiguous = new HashSet<(bool highway, int lanes, int back)>();
                foreach (var option in Highways.Entries)
                    if (option.AutomaticRoad && !layouts.Add((option.Highway, option.Lanes, option.Back)))
                        ambiguous.Add((option.Highway, option.Lanes, option.Back));
                JArray Variants(HighwayCatalog.Entry road)
                {
                    if (!road.Road) return null;
                    var names = new JArray();
                    foreach (var (highway, lanes, back) in ambiguous)
                        if (highway == road.Highway)
                        {
                            var variant = Highways.Variant(road.Prefab, lanes, back);
                            if (variant != null) names.Add(variant.PrefabName);
                        }
                    return names;
                }
                foreach (var r in Highways.Entries)
                    if (Match(r.Name) || Match(r.PrefabName))
                    {
                        var geometry = EntityManager.GetComponentData<NetGeometryData>(r.Prefab);
                        list.Add(new JObject { ["network"] = r.PrefabName, ["label"] = r.Name,
                            ["alias"] = r == Highways.PavementPath ? "path" :
                                r.Lanes > 0 && r.Lanes <= 5 && Highways.Stock(r.Lanes) == r ? "highway-" + r.Lanes : null,
                            ["lanes"] = r.Lanes, ["back"] = r.Back, ["width"] = r.Width,
                            ["automatic"] = r.AutomaticRoad, ["custom"] = r.Custom, ["variants"] = Variants(r),
                            // In driver order on each carriageway. Retain
                            // custom lane spacing and asymmetric shoulders.
                            ["laneOffsets"] = r.Road && r.DrivingOffsets != null ? new JArray(r.DrivingOffsets) : null,
                            ["backOffsets"] = r.Road && r.Back > 0 && (r.Reverse ? r.ForwardOffsets : r.BackwardOffsets) != null ?
                                new JArray(r.Reverse ? r.ForwardOffsets : r.BackwardOffsets) : null,
                            ["median"] = r.Road && r.Lanes > 0 && r.Back > 0 &&
                                r.ForwardOffsets?.Length > 0 && r.BackwardOffsets?.Length > 0 ? r.Median(r.Reverse) : 0,
                            ["bridgeSpan"] = geometry.m_ElevatedLength, ["elevationLimit"] = geometry.m_ElevationLimit,
                            ["bridgeOnly"] = (geometry.m_Flags & Game.Net.GeometryFlags.RequireElevated) != 0,
                            ["kind"] = r.Rail ? r.Track.ToString() : r.Path ? "path" : r.Highway ? "highway" : "street" });
                    }
            }
            return list;
        }

        private bool Placeable(Entity id) => EntityManager.HasComponent<StaticObjectData>(id) &&
            EntityManager.HasComponent<ObjectData>(id) && (EntityManager.HasComponent<PlaceableObjectData>(id) ||
                EntityManager.HasComponent<TreeData>(id) || EntityManager.HasComponent<BuildingData>(id));
    }
}
