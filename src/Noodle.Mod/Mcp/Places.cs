using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private EntityQuery districts, supports, previewSupports;
        private NameSystem placeNames;
        private static readonly string[] Compass = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };

        private void CreatePlaces()
        {
            placeNames = World.GetOrCreateSystemManaged<NameSystem>();
            districts = GetEntityQuery(ComponentType.ReadOnly<Game.Areas.District>(), ComponentType.ReadOnly<Game.Areas.Geometry>(),
                ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            EntityQuery Pillars(ComponentType filter) => GetEntityQuery(ComponentType.ReadOnly<Game.Objects.Pillar>(),
                ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>(), filter, ComponentType.Exclude<Deleted>());
            supports = Pillars(ComponentType.Exclude<Temp>());
            previewSupports = Pillars(ComponentType.ReadOnly<Temp>());
        }

        private static string SearchKey(string name)
        {
            var key = new StringBuilder();
            foreach (char c in (name ?? "").Normalize(NormalizationForm.FormD))
                if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
            return key.ToString();
        }

        private string Label(Entity entity)
        {
            if (entity == Entity.Null) return null;
            if (placeNames.TryGetCustomName(entity, out var name)) return name;
            if (!EntityManager.HasComponent<PrefabRef>(entity)) return null;
            var rendered = placeNames.GetRenderedLabelName(entity);
            return string.IsNullOrEmpty(rendered) || rendered.IndexOf('[') >= 0 ? null : rendered;
        }

        private Entity Street(Entity edge) => EntityManager.HasComponent<Aggregated>(edge)
            ? EntityManager.GetComponentData<Aggregated>(edge).m_Aggregate : Entity.Null;

        private sealed class PlaceRun
        {
            internal readonly List<Entity> Links = new List<Entity>();
            internal float2 Min = new float2(float.PositiveInfinity), Max = new float2(float.NegativeInfinity);
            internal float Closest = float.PositiveInfinity;
            internal float3 At;
            internal bool Water, Rail;
            internal void Add(Entity edge, Bezier4x3 c, float2 near)
            {
                Links.Add(edge);
                Min = math.min(Min, math.min(c.a.xz, c.d.xz));
                Max = math.max(Max, math.max(c.a.xz, c.d.xz));
                float d = MathUtils.Distance(c.xz, near, out float t);
                if (d < Closest) { Closest = d; At = MathUtils.Position(c,t); }
            }
        }

        private void LocatePlace(JObject request, JObject result)
        {
            string query = SearchKey((string)request["query"]);
            string filter = (string)request["kind"] ?? "all";
            var origin = request["near"] == null ? ((float3)cameras.gamePlayController.pivot).xz : XZ(request["near"]).xz;
            int direction = Array.IndexOf(Compass,(string)request["direction"]);
            float within = (float?)request["radius"] ?? float.PositiveInfinity;
            int limit = (int?)request["limit"] ?? 12;
            var found = new List<(int rank, float distance, JObject info)>();
            bool Wants(string category) => filter == "all" || filter == category;
            void Add(string kind, string name, Entity id, float3 center, float radius, PlaceRun run = null)
            {
                string key = SearchKey(name);
                int rank = key == query ? 0 : key.StartsWith(query,StringComparison.Ordinal) ? 1 :
                    key.Contains(query) ? 2 : query.Contains(key) && key.Length > 3 ? 3 : -1;
                if (rank < 0 || name == null) return;
                var delta = (run?.At ?? center).xz - origin;
                float d = math.length(delta);
                if (d > within) return;
                float heading = math.degrees(math.atan2(delta.x, delta.y));
                int sector = ((int)math.round(heading/45) + 8) % 8;
                if (direction >= 0 && sector != direction) return;
                var info = new JObject { ["kind"] = kind, ["name"] = name,
                    ["center"] = Position(center), ["radius"] = math.max(radius, 50),
                    ["distance"] = math.round(d), ["direction"] = Compass[sector] };
                if (id != Entity.Null) info["id"] = EntityKey(id);
                if (run != null)
                {
                    info["nearest"] = Position(run.At);
                    info["edges"] = new JArray(run.Links.ConvertAll(EntityKey));
                    info["overWater"] = run.Water;
                    info["mode"] = run.Rail ? "rail" : "road";
                }
                found.Add((rank,d,info));
            }
            if (Wants("selection") && !Design.Site.Empty)
            {
                var site = Design.Site.Bounds();
                Add("selection","Selected site",Entity.Null,site.center,site.radius+30);
                result["selection"] = SiteSelection();
            }
            if (Wants("district"))
            {
                using var areas = districts.ToEntityArray(Allocator.Temp);
                foreach (var id in areas)
                {
                    var shape = EntityManager.GetComponentData<Game.Areas.Geometry>(id);
                    var center = shape.m_CenterPosition;
                    var bounds = shape.m_Bounds;
                    Add("district", Label(id), id, center, math.cmax(math.max(center.xz - bounds.min.xz, bounds.max.xz - center.xz))+40);
                }
            }
            if (Wants("street") || Wants("bridge"))
            {
                var water = World.GetExistingSystemManaged<WaterSystem>().GetSurfaceData(out var ready);
                ready.Complete();
                var roads = new Dictionary<Entity,PlaceRun>();
                var bridges = new Dictionary<Entity,PlaceRun>();
                using var ids = networks.ToEntityArray(Allocator.Temp);
                foreach (var id in ids)
                {
                    var aggregate = Street(id);
                    var type = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                    bool rail = EntityManager.HasComponent<TrackData>(type) && !EntityManager.HasComponent<RoadData>(type);
                    bool bridge = Wants("bridge") && PreviewGeometry.OpenBridge(EntityManager,id) && (rail || EntityManager.HasComponent<Road>(id));
                    if (!bridge && (aggregate == Entity.Null || !Wants("street"))) continue;
                    var c = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                    if (Wants("street") && aggregate != Entity.Null)
                    {
                        if (!roads.TryGetValue(aggregate,out var run)) roads.Add(aggregate,run = new PlaceRun());
                        run.Add(id,c,origin);
                    }
                    if (!bridge) continue;
                    var group = aggregate == Entity.Null ? id : aggregate;
                    if (!bridges.TryGetValue(group,out var span)) bridges.Add(group,span = new PlaceRun());
                    span.Add(id,c,origin);
                    span.Rail = rail;
                    span.Water |= WaterUtils.SampleDepth(ref water, MathUtils.Position(c,.5f)) > .5f;
                }
                void Runs(Dictionary<Entity,PlaceRun> list, string kind)
                {
                    foreach (var pair in list)
                    {
                        var run = pair.Value;
                        float2 mid = (run.Min+run.Max)*.5f;
                        var center = new float3(mid.x,run.At.y,mid.y);
                        var label = Label(pair.Key) ?? (kind=="bridge" ? run.Rail ? "Rail bridge" : "Road bridge" : null);
                        Add(kind,label,pair.Key,center,math.cmax(run.Max-run.Min)*.5f+75,run);
                    }
                }
                Runs(roads,"street");
                Runs(bridges,"bridge");
            }
            if (Wants("building"))
            {
                using var lots = buildings.ToEntityArray(Allocator.Temp);
                foreach (var id in lots)
                {
                    var pos = EntityManager.GetComponentData<Transform>(id).m_Position;
                    if (math.distance(pos.xz,origin)>within) continue;
                    var type = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                    Add("building",Label(id) ?? AssetName(type),id,pos,math.cmax(ObjectSize(type).xz)*.5f+45);
                }
            }
            found.Sort((a,b) => a.rank==b.rank ? a.distance.CompareTo(b.distance) : a.rank.CompareTo(b.rank));
            var list = new JArray();
            for (int i = 0; i < math.min(limit,found.Count); ++i) list.Add(found[i].info);
            result["matches"] = list;
            result["total"] = found.Count;
            result["compass"] = "North +Z, east +X. Directions measured from your reference or the camera.";
        }

        private JObject ReadSupport(Entity id, Transform t, ref TerrainHeightData ground)
        {
            var type = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
            var size = ObjectSize(type);
            var role = EntityManager.HasComponent<PillarData>(type)
                ? EntityManager.GetComponentData<PillarData>(type).m_Type : PillarType.None;
            // The vertical mesh stretches down from its pivot. The cap
            // stays just below the deck, leaving space for traffic below.
            var foot = t.m_Position;
            if (role == PillarType.Vertical || role == PillarType.Standalone)
            {
                foot.y = math.min(foot.y, TerrainUtils.SampleHeight(ref ground, foot));
                size.y = t.m_Position.y - foot.y;
            }
            var item = new JObject { ["object"] = EntityKey(id), ["name"] = AssetName(type),
                ["support"] = true, ["role"] = role.ToString().ToLowerInvariant(), ["kind"] = "prop", ["at"] = Position(foot),
                ["selected"] = !Design.Site.Empty && Design.Site.Contains(foot.xz),
                ["size"] = Position(size), ["yaw"] = math.degrees(math.atan2(math.forward(t.m_Rotation).x, math.forward(t.m_Rotation).z)) };
            if (EntityManager.HasComponent<Owner>(id))
                item["owner"] = EntityKey(EntityManager.GetComponentData<Owner>(id).m_Owner);
            if (EntityManager.HasComponent<Game.Objects.Aligned>(id))
                item["group"] = EntityManager.GetComponentData<Game.Objects.Aligned>(id).m_SubObjectIndex;
            if (EntityManager.HasComponent<Game.Objects.Attached>(id))
            {
                var parent = EntityManager.GetComponentData<Game.Objects.Attached>(id).m_Parent;
                if (parent != Entity.Null) item["attached"] = EntityKey(parent);
            }
            return item;
        }

        private void SurveySupports(float3 center, float radius, JArray objects)
        {
            var ground = terrain.GetHeightData(true);
            using var ids = supports.ToEntityArray(Allocator.Temp);
            foreach (var id in ids)
            {
                var t = EntityManager.GetComponentData<Transform>(id);
                if (math.any(math.abs(t.m_Position.xz-center.xz) > radius+40)) continue;
                objects.Add(ReadSupport(id,t,ref ground));
            }
        }

        private JArray LayoutSupports(IList<Entity> roads, int count, bool preview,
            HashSet<Entity> created = null, SupportBatch batch = null)
        {
            var owners = new Dictionary<Entity, List<int>>();
            void Add(Entity node, int index)
            {
                if (!owners.TryGetValue(node, out var entries)) owners[node] = entries = new List<int>();
                entries.Add(index);
            }
            for (int i = 0; i < count; ++i)
            {
                var ends = EntityManager.GetComponentData<Edge>(roads[i]);
                Add(ends.m_Start,i);
                Add(ends.m_End,i);
                Add(roads[i],i);
            }
            var ground = terrain.GetHeightData(true);
            var result = new JArray();
            using var ids = (preview ? previewSupports : supports).ToEntityArray(Allocator.Temp);
            foreach (var id in ids)
            {
                if (!EntityManager.HasComponent<Owner>(id)) continue;
                if (preview && (EntityManager.GetComponentData<Temp>(id).m_Flags & TempFlags.Delete) != 0) continue;
                var owner = EntityManager.GetComponentData<Owner>(id).m_Owner;
                if (!owners.TryGetValue(owner, out var entries)) continue;
                var t = EntityManager.GetComponentData<Transform>(id);
                var item = ReadSupport(id, t, ref ground);
                item["sections"] = new JArray(entries);
                if (preview ? !NewInPreview(owner) : !created.Contains(owner)) item["retained"] = true;
                else if (batch != null) batch.Parts[EntityKey(id)] = (id, owner, t);
                result.Add(item);
            }
            return result;
        }
    }
}
