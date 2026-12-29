using System;
using System.Collections;
using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private sealed class SiteEdit
        {
            internal readonly List<(CreationDefinition creation, ObjectDefinition placement)> Items =
                new List<(CreationDefinition, ObjectDefinition)>();
            internal readonly HashSet<Entity> Affected = new HashSet<Entity>();
            internal int Frame, Cost;
            internal bool Commit, Ready, Applied;
            internal string Error;
        }
        private SiteEdit siteEdit;

        private IEnumerable EditObjects(JObject op, JObject step, bool apply)
        {
            var edit = new SiteEdit();
            var selected = new HashSet<Entity>();
            foreach (var item in op["items"])
            {
                string action = (string)item["action"];
                bool add = action == "add", remove = action == "delete";
                var original = add ? Entity.Null : Resolve((string)item["object"]);
                if (!add && (!structures.MatchesIgnoreFilter(original) || !selected.Add(original)))
                    throw new InvalidOperationException("Select a separate, existing structure for each edit.");
                var prefab = add ? Resolve((string)item["asset"]) :
                    EntityManager.GetComponentData<PrefabRef>(original).m_Prefab;
                if (add && !Placeable(prefab)) throw new InvalidOperationException("Choose a placeable asset.");
                if ((bool?)op["planting"] == true && !EntityManager.HasComponent<TreeData>(prefab))
                    throw new InvalidOperationException("Choose trees from the object catalog for planting.");
                var current = add ? new Transform { m_Rotation = quaternion.identity } :
                    EntityManager.GetComponentData<Transform>(original);
                var p = remove ? current.m_Position : Ground(item["at"]);
                float offset = (float?)item["at"]?["offset"] ?? 0;
                p.y += offset;
                var q = item["yaw"] == null ? current.m_Rotation : quaternion.RotateY(math.radians((float)item["yaw"]));
                edit.Items.Add((new CreationDefinition
                {
                    m_Prefab = add ? prefab : Entity.Null, m_Original = original,
                    m_Flags = add ? 0 : remove ? CreationFlags.Delete : CreationFlags.Relocate,
                    m_RandomSeed = (int)math.hash(p)
                }, new ObjectDefinition
                {
                    m_Position = p, m_LocalPosition = p, m_Rotation = q, m_LocalRotation = q,
                    m_Elevation = offset, m_ParentMesh = -1, m_PrefabSubIndex = -1,
                    m_Intensity = 1, m_Scale = new float3(1), m_Age = .6f, m_Probability = 100
                }));
            }
            step["count"] = edit.Items.Count;
            siteEdit = edit;
            while (!edit.Ready && edit.Error == null) yield return null;
            step["cost"] = edit.Cost;
            if (edit.Error != null)
            {
                InspectErrors(step);
                throw new InvalidOperationException(edit.Error);
            }
            if (edit.Affected.Count > 0)
            {
                step["review"] = true;
                var affected = new JArray();
                foreach (var e in edit.Affected) affected.Add(EntityKey(e));
                step["removed"] = affected;
                step["warning"] = "Also removes nearby assets. Check the selection first.";
                if (apply && (bool?)op["allowSideEffects"] != true)
                    throw new InvalidOperationException((string)step["warning"]);
            }
            if (apply)
            {
                edit.Commit = true;
                while (!edit.Applied && edit.Error == null) yield return null;
                if (edit.Error != null) throw new InvalidOperationException(edit.Error);
                step["applied"] = true;
                for (int i = 0; i < 5; ++i) yield return null;
                var handles = new JArray();
                using var ids = structures.ToEntityArray(Allocator.Temp);
                var additions = new HashSet<Entity>();
                foreach (var item in edit.Items)
                    if (item.creation.m_Original == Entity.Null) additions.Add(item.creation.m_Prefab);
                var candidates = new PlacementIndex();
                if (additions.Count > 0)
                foreach (var id in ids)
                {
                    if (!additions.Contains(EntityManager.GetComponentData<PrefabRef>(id).m_Prefab)) continue;
                    candidates.Add(EntityManager.GetComponentData<Transform>(id).m_Position.xz, id);
                }
                foreach (var (creation, placement) in edit.Items)
                {
                    var original = creation.m_Original;
                    if (creation.m_Flags == CreationFlags.Delete)
                    {
                        if (EntityManager.Exists(original) && !EntityManager.HasComponent<Deleted>(original))
                            throw new InvalidOperationException("The object is still present. Survey again.");
                        continue;
                    }
                    Entity match = original;
                    if (original == Entity.Null)
                        match = candidates.Take(placement.m_Position.xz, id =>
                            EntityManager.GetComponentData<PrefabRef>(id).m_Prefab == creation.m_Prefab &&
                            math.distance(EntityManager.GetComponentData<Transform>(id).m_Position.xz, placement.m_Position.xz) <= .25f);
                    if (!EntityManager.HasComponent<Transform>(match) || EntityManager.HasComponent<Deleted>(match) ||
                        math.distance(EntityManager.GetComponentData<Transform>(match).m_Position.xz, placement.m_Position.xz) > .25f)
                        throw new InvalidOperationException("Object placement could not be verified. Survey again.");
                    handles.Add(EntityKey(match));
                }
                step["objects"] = handles;
            }
            siteEdit = null;
            RefreshDesign();
        }

        private JobHandle UpdateSiteEdit(JobHandle deps)
        {
            var edit = siteEdit;
            if (edit.Applied || edit.Error != null) return deps;
            if (++edit.Frame == 1)
            {
                applyMode = ApplyMode.Clear;
                deps = DestroyDefinitions(definitions, output, deps);
                var buffer = output.CreateCommandBuffer();
                foreach (var (creation, placement) in edit.Items)
                {
                    var id = buffer.CreateEntity();
                    buffer.AddComponent(id, creation);
                    buffer.AddComponent(id, placement);
                    buffer.AddComponent(id, new Updated());
                }
                return deps;
            }
            if (edit.Frame < 4) return deps;
            if (!GetAllowApply()) { edit.Error = "The game rejected this placement or removal."; return deps; }
            int count = 0, cost = 0;
            using (var ids = temporary.ToEntityArray(Allocator.Temp))
            foreach (var id in ids)
            {
                var temp = EntityManager.GetComponentData<Temp>(id);
                if ((temp.m_Flags & TempFlags.Cancel) != 0) continue;
                cost += temp.m_Cost;
                if (EntityManager.HasComponent<Owner>(id)) continue;
                bool deleted = (temp.m_Flags & TempFlags.Delete) != 0;
                if (deleted && temp.m_Original != Entity.Null && (EntityManager.HasComponent<Transform>(id) ||
                    EntityManager.HasComponent<Game.Net.Edge>(id)) && !edit.Items.Exists(x => x.creation.m_Original == temp.m_Original &&
                    x.creation.m_Flags == CreationFlags.Delete))
                {
                    if (edit.Commit && !edit.Affected.Contains(temp.m_Original))
                    {
                        edit.Error = "Nearby assets changed. Preview the placement again.";
                        return deps;
                    }
                    edit.Affected.Add(temp.m_Original);
                }
                if (!EntityManager.HasComponent<Transform>(id)) continue;
                if (temp.m_Original == Entity.Null || edit.Items.Exists(x => x.creation.m_Original == temp.m_Original)) ++count;
            }
            if (count < edit.Items.Count) edit.Error = "Some objects are missing from the preview.";
            if (EntityManager.GetComponentData<Game.City.PlayerMoney>(city.City).money < cost) edit.Error = "Insufficient funds.";
            edit.Cost = cost;
            edit.Ready = edit.Error == null;
            if (!edit.Ready || !edit.Commit || !mailbox.Current) return deps;
            applyMode = ApplyMode.Apply;
            edit.Applied = true;
            return DestroyDefinitions(definitions, output, deps);
        }
    }
}
