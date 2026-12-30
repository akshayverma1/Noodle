using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using Attached = Game.Objects.Attached;
using SubObject = Game.Objects.SubObject;

namespace Noodle.Mod
{
    // UIUpdate runs after PreRender. At that point adding Updated can
    // change the saved transform while leaving the old mesh on screen.
    // Run once after native alignment, before spatial indexing and rendering.
    public sealed partial class SupportPlacementSystem : GameSystemBase
    {
        internal Action Place;

        protected override void OnUpdate()
        {
            var work = Place;
            Place = null;
            work?.Invoke();
        }
    }

    public sealed partial class ConnectTool
    {
        // Native tools decide where to split a bridge and can even change the
        // column count between preview and Apply. Allow a single follow-up for
        // this build's new supports. There is no general move-owned-object API.
        private sealed class SupportBatch
        {
            internal readonly string Id = Guid.NewGuid().ToString("N");
            internal readonly Dictionary<string, (Entity part, Entity owner, Transform initial)> Parts =
                new Dictionary<string, (Entity, Entity, Transform)>();
            internal List<Entity> Roads;
            internal HashSet<Entity> NewOwners;
            internal int Application;
        }

        private SupportBatch pendingSupports;

        private bool NewInPreview(Entity entity) =>
            EntityManager.HasComponent<Temp>(entity) &&
            EntityManager.GetComponentData<Temp>(entity).m_Original == Entity.Null;

        private List<(bool start, bool end)> NewEnds()
        {
            var result = new List<(bool, bool)>();
            for (int i = 0; i < geometry.Count; i++)
            {
                var edge = EntityManager.GetComponentData<Edge>(geometry.Roads[i]);
                result.Add((NewInPreview(edge.m_Start), NewInPreview(edge.m_End)));
            }
            return result;
        }

        private void RecordSupports(JObject built, List<Entity> roads, List<(bool start, bool end)> ends, bool adjust)
        {
            var owners = new HashSet<Entity>();
            for (int i = 0; i < roads.Count; ++i)
            {
                var edge = EntityManager.GetComponentData<Edge>(roads[i]);
                if (ends[i].start) owners.Add(edge.m_Start);
                if (ends[i].end) owners.Add(edge.m_End);
            }
            var batch = adjust && Anarchy.Enabled ? new SupportBatch
                { Roads = roads, NewOwners = owners, Application = applicationNumber } : null;
            built["supports"] = LayoutSupports(roads, roads.Count, false, owners, batch);
            if (batch != null && batch.Parts.Count > 0)
            {
                pendingSupports = batch;
                built["supportBatch"] = batch.Id;
            }
        }

        private void FreeSupport(Entity id, Entity deck)
        {
            // The game may attach a leg to a median on a road below. Once
            // clear, release that secondary snap while keeping its real owner.
            if (!EntityManager.HasComponent<Attached>(id)) return;
            var parent = EntityManager.GetComponentData<Attached>(id).m_Parent;
            if (parent == Entity.Null || parent == deck) return;
            if (EntityManager.HasBuffer<SubObject>(parent))
            {
                var parts = EntityManager.GetBuffer<SubObject>(parent);
                for (int i = parts.Length - 1; i >= 0; --i)
                    if (parts[i].m_SubObject == id) parts.RemoveAt(i);
            }
            EntityManager.SetComponentData(id, default(Attached));
        }

        private SupportBatch MoveSupports(JObject request)
        {
            Anarchy.Refresh();
            var batch = pendingSupports;
            if (batch == null || batch.Id != (string)request["batch"] || batch.Application != applicationNumber ||
                m_ToolSystem.activeTool != m_DefaultToolSystem || !Anarchy.Enabled)
                throw new InvalidOperationException("The bridge or active tool changed. Check the latest supports.");
            pendingSupports = null;
            var moves = new Dictionary<Entity, (Entity owner, Transform at)>();
            foreach (JObject target in request["moves"])
            {
                if (!batch.Parts.TryGetValue((string)target["object"], out var part) ||
                    !supports.MatchesIgnoreFilter(part.part) || !EntityManager.HasComponent<Owner>(part.part) ||
                    EntityManager.GetComponentData<Owner>(part.part).m_Owner != part.owner ||
                    !EntityManager.GetComponentData<Transform>(part.part).Equals(part.initial))
                    throw new InvalidOperationException("A bridge support has changed. Survey the site again.");
                float yaw = (float)target["yaw"];
                var position = XYZ(target["at"]);
                if (!math.isfinite(yaw) || math.distance(position,part.initial.m_Position) > 90)
                    throw new InvalidOperationException("Keep each support under its bridge.");
                var delta = math.radians(yaw) - math.atan2(math.forward(part.initial.m_Rotation).x,math.forward(part.initial.m_Rotation).z);
                var moved = new Transform(position, math.mul(quaternion.RotateY(delta),part.initial.m_Rotation));
                moves.Add(part.part,(part.owner,moved));
            }
            foreach (var pair in moves)
            {
                FreeSupport(pair.Key,pair.Value.owner);
                EntityManager.SetComponentData(pair.Key,pair.Value.at);
                EntityManager.AddComponent<Updated>(pair.Key);
                EntityManager.AddComponent<BatchesUpdated>(pair.Key);
            }
            return batch;
        }
    }
}
