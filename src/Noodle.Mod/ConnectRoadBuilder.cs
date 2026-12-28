using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        internal readonly RoadBuilderBridge Builder = new RoadBuilderBridge();
        internal string RoadBuilderNote { get; private set; }
        private RoadPrefab pendingRoad;
        private Entity firstRegistration;
        private (Entity source, int target, int back) pendingLayout;
        private bool checkAfterDrag;
        private float requestedAt, nextRoadCheck;
        private readonly Dictionary<(Entity, int, int), RoadPrefab> lateRoads =
            new Dictionary<(Entity, int, int), RoadPrefab>();

        // Only the committed pair of picks reaches this path. A hover,
        // undo or redo must never create a Road Builder asset.
        private bool RequestMissingRoad()
        {
            if (Design.Mode == WorkMode.Merge)
            {
                if (Design.EndPick == null || Design.FirstChoice != 0 || Design.Pick.First.Rail ||
                    Design.Pick.First.Path) return false;
                var inlet = Design.Inlet.First;
                var source = Highways.Find(inlet.Type);
                if (source?.Road != true || source.Back != 0) return false;
                return RequestLayout(source, inlet.Id, source.Lanes, Design.MergeForward, Design.MergeBack,
                    "for Merge", addReturn: Design.MergeBack > 0);
            }
            if (Design.Active || !Session.CanAlign) return false;
            var build = Connector;
            if (build?.Road != true || Session.A.Rail || Session.A.Path || Session.B.Rail || Session.B.Path) return false;
            bool balance = Session.AutomaticBalance || Session.BalanceCount > 0;
            int lanes = build.Back == 0 || !Session.AutomaticBalance ? build.Lanes : 0;
            return Request(Session.A, balance ? -lanes : Session.ChangeA, Session.ChangeA, Session.AfterA, true) ||
                   Request(Session.B, balance ? lanes : Session.ChangeB, Session.ChangeB, Session.AfterB, false);
        }

        private bool Request(HighwayLanes point, int delta, int previous, int choice, bool atA)
        {
            if (delta == 0 || !point.CanChangeLanes || previous == delta && choice != 0) return false;
            var arm = point.RoadArm(HighwayLanes.ChangeApproach(atA, delta));
            var source = arm == null ? SourceType(point) : Highways.Find(arm.Type);
            return source?.Road == true && RequestLayout(source, arm?.Id ?? point.Edge, point.Count,
                point.Count + delta, point.Opposite, atA ? "at A" : "at B");
        }

        private bool RequestLayout(HighwayCatalog.Entry source, Entity edge, int current, int target, int back,
            string location, bool addReturn = false)
        {
            if (target < 1 || target > DesignValue.MaxLanes || back > DesignValue.MaxLanes) return false;
            var match = Highways.Variant(source.Prefab, target, back);
            if (match != null)
            {
                if (HighwayCatalog.Available(EntityManager, match.Prefab) &&
                    (!match.RoadBuilder || prefabs.TryGetPrefab<RoadPrefab>(match.Prefab, out var asset) &&
                        !RoadBuilderLayout.Discarded(asset))) return false;
                RefreshCatalog();
                if (Highways.Variant(source.Prefab, target, back) != null) return false;
            }
            if (Dragging)
            {
                checkAfterDrag = true;
                return false;
            }

            // Register one at a time. When both ends want the same layout,
            // the second lookup can then reuse the first road.
            var key = (source.Prefab, target, back);
            if (pendingRoad == null)
            {
                if (lateRoads.TryGetValue(key, out var existing) && existing != null &&
                    !RoadBuilderLayout.Discarded(existing))
                {
                    // A late registration can still be used on the next edit.
                    if (prefabs.TryGetEntity(existing, out var id) && ReadLayout(id, target, back))
                    {
                        lateRoads.Remove(key);
                        return false;
                    }
                }
                else
                {
                    lateRoads.Remove(key);
                    pendingRoad = Builder.Create(edge, current, back, target, source.Highway, addReturn);
                    if (pendingRoad != null)
                    {
                        pendingLayout = key;
                        prefabs.TryGetEntity(pendingRoad, out firstRegistration);
                        requestedAt = nextRoadCheck = UnityEngine.Time.realtimeSinceStartup;
                    }
                }
            }
            if (pendingRoad == null)
            {
                RoadBuilderNote = "Road Builder couldn’t supply the layout " + location + ".";
                return false;
            }
            RoadBuilderNote = "Creating the road " + location + " with Road Builder…";
            return true;
        }

        private bool ReadLayout(Entity id, int target, int back)
        {
            if (!HighwayCatalog.Available(EntityManager, id) || !EntityManager.HasBuffer<NetGeometrySection>(id) ||
                EntityManager.GetComponentData<NetGeometryData>(id).m_DefaultWidth <= 0) return false;
            RefreshCatalog();
            return Highways.Find(id)?.Fits(target, back) == true;
        }

        private void CheckNewRoad()
        {
            if (checkAfterDrag && !Dragging)
            {
                checkAfterDrag = false;
                roadChanged = true;
            }
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (pendingRoad == null || now < nextRoadCheck) return;
            nextRoadCheck = now + .1f;
            // Road Builder queues an update after AddPrefab. The game
            // replaces the first entity, even if it already has a width.
            bool timeout = now - requestedAt >= 5;
            if (prefabs.TryGetEntity(pendingRoad, out var id) && (id != firstRegistration || timeout) &&
                ReadLayout(id, pendingLayout.target, pendingLayout.back))
                Mod.Log.Info($"Road Builder registered {pendingLayout.target}+{pendingLayout.back} lanes.");
            else if (!timeout) return;
            else
            {
                lateRoads[pendingLayout] = pendingRoad;
                Mod.Log.Warn($"Road Builder layout {pendingLayout.target}+{pendingLayout.back} is not available in the catalog.");
            }
            pendingRoad = null;
            roadChanged = true;
        }
    }
}
