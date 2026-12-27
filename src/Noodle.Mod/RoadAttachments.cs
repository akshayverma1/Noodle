using Game.Common;
using ConnectedBuilding = Game.Buildings.ConnectedBuilding;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;

namespace Noodle.Mod
{
    // Relocate preserves the original components. For a cut that deletes
    // the source, give the native tool the same upgrade data on both new
    // through sections. A ramp branching off them gets its own defaults.
    internal static class RoadAttachments
    {
        private static bool Live(EntityManager em, Entity id) =>
            id != Entity.Null && em.Exists(id) && !em.HasComponent<Deleted>(id);

        internal static bool HasAccess(EntityManager em, Entity edge)
        {
            if (em.HasBuffer<ConnectedBuilding>(edge))
                foreach (var link in em.GetBuffer<ConnectedBuilding>(edge, true))
                    if (Live(em, link.m_Building)) return true;
            return false;
        }

        private static CompositionFlags Flags(EntityManager em, Entity edge) =>
            em.HasComponent<Upgraded>(edge) ? em.GetComponentData<Upgraded>(edge).m_Flags : default;

        private static CompositionFlags Orient(CompositionFlags flags, bool reverse) =>
            reverse ? NetCompositionHelpers.InvertCompositionFlags(flags) : flags;

        private static SubReplacement Orient(SubReplacement item, bool reverse)
        {
            if (reverse)
                item.m_Side = item.m_Side == SubReplacementSide.Left ? SubReplacementSide.Right :
                    item.m_Side == SubReplacementSide.Right ? SubReplacementSide.Left : item.m_Side;
            return item;
        }

        internal static bool Reversed(EntityManager em, Entity source, NetCourse course)
        {
            var old = em.GetComponentData<Edge>(source);
            return course.m_StartPosition.m_Entity == old.m_End || course.m_EndPosition.m_Entity == old.m_Start;
        }

        internal static void Copy(EntityManager em, EntityCommandBuffer output, Entity definition,
            Entity source, Entity type, NetCourse course, bool? flipped = null)
        {
            bool reverse = flipped ?? Reversed(em, source, course);
            var flags = Orient(Flags(em, source), reverse);
            if (flags != default && em.GetComponentData<PrefabRef>(source).m_Prefab != type && em.HasComponent<NetData>(type))
            {
                var net = em.GetComponentData<NetData>(type);
                flags &= new CompositionFlags(net.m_GeneralFlagMask, net.m_SideFlagMask, net.m_SideFlagMask);
            }
            if (flags != default) output.AddComponent(definition, new Upgraded { m_Flags = flags });
            if (!em.HasBuffer<SubReplacement>(source)) return;
            var items = em.GetBuffer<SubReplacement>(source, true);
            if (items.Length == 0) return;
            var target = output.AddBuffer<SubReplacement>(definition);
            foreach (var item in items)
                if (Live(em, item.m_Prefab)) target.Add(Orient(item, reverse));
        }

        // CourseSplit converts a forced elevated upgrade to terrain offsets
        // and omits replacement buffers on secondary definitions. Restore
        // them only on exact, same-prefab copies of an existing section.
        internal static void Restore(EntityManager em, Entity definition, Entity source, bool reverse)
        {
            var wanted = Orient(Flags(em, source), reverse);
            if (wanted != default && Flags(em, definition) != wanted)
            {
                var upgrade = new Upgraded { m_Flags = wanted };
                if (em.HasComponent<Upgraded>(definition)) em.SetComponentData(definition, upgrade);
                else em.AddComponentData(definition, upgrade);
            }
            if (em.HasBuffer<SubReplacement>(definition) || !em.HasBuffer<SubReplacement>(source) ||
                em.GetBuffer<SubReplacement>(source, true).Length == 0) return;
            var target = em.AddBuffer<SubReplacement>(definition);
            foreach (var item in em.GetBuffer<SubReplacement>(source, true))
                if (Live(em, item.m_Prefab)) target.Add(Orient(item, reverse));
        }

        // A side link may represent an actual road or a building's driveway.
        // Leave stale buffers to the simulation and check only live public
        // branches when the supporting edge moves or is replaced.
        internal static bool KeepsBranches(EntityManager em, Entity source, Entity a, Entity b)
        {
            if (!em.HasBuffer<ConnectedNode>(source)) return true;
            bool Carries(Entity node)
            {
                if (!Live(em, node) || em.HasComponent<Owner>(node) || !em.HasBuffer<ConnectedEdge>(node)) return false;
                foreach (var link in em.GetBuffer<ConnectedEdge>(node, true))
                {
                    var edge = link.m_Edge;
                    if (edge == source || !Live(em, edge) || em.HasComponent<Owner>(edge)) continue;
                    if (em.HasComponent<Road>(edge)) return true;
                    if (!em.HasComponent<PrefabRef>(edge)) continue;
                    var type = em.GetComponentData<PrefabRef>(edge).m_Prefab;
                    if (em.HasComponent<TrackData>(type) || em.HasComponent<PathwayData>(type)) return true;
                }
                return false;
            }
            bool Attached(Entity part, Entity node)
            {
                if (!em.HasComponent<Edge>(part)) return false;
                var ends = em.GetComponentData<Edge>(part);
                if (JoinPoint.EndsAt(em, ends.m_Start, node) || JoinPoint.EndsAt(em, ends.m_End, node)) return true;
                if (em.HasBuffer<ConnectedNode>(part))
                    foreach (var link in em.GetBuffer<ConnectedNode>(part, true))
                        if (JoinPoint.EndsAt(em, link.m_Node, node)) return true;
                return false;
            }
            foreach (var link in em.GetBuffer<ConnectedNode>(source, true))
                if (Carries(link.m_Node) && !Attached(a, link.m_Node) && !Attached(b, link.m_Node)) return false;
            return true;
        }

        private const CompositionFlags.General Decoration = CompositionFlags.General.Lighting |
            CompositionFlags.General.PrimaryMiddleBeautification | CompositionFlags.General.SecondaryMiddleBeautification;
        private const CompositionFlags.Side Planting = CompositionFlags.Side.PrimaryBeautification |
            CompositionFlags.Side.SecondaryBeautification;

        // Only known decorative flags and custom tree replacements may
        // fall back to a warning. A missing stop, track, barrier or lane
        // restriction must still prevent the edit.
        internal static bool KeepsFunctionalUpgrades(EntityManager em, Entity source, Entity preview, bool reverse)
        {
            var wanted = Orient(Flags(em, source), reverse);
            var actual = Flags(em, preview);
            return (wanted.m_General & ~actual.m_General & ~Decoration) == 0 &&
                (wanted.m_Left & ~actual.m_Left & ~Planting) == 0 &&
                (wanted.m_Right & ~actual.m_Right & ~Planting) == 0;
        }

        // Compare the native result, including upgrades made after the first
        // preview. Do not ask players to strip the road before editing.
        internal static string UpgradeWarning(EntityManager em, Entity source, Entity preview, bool reverse, bool copyOnly = false)
        {
            string ObjectWarning() => copyOnly ? "The copy is missing custom roadside objects." : "Custom roadside objects may be removed.";
            var wanted = Orient(Flags(em, source), reverse);
            var keptFlags = wanted & Flags(em, preview);
            if (keptFlags != wanted)
            {
                var sides = (wanted.m_Left & ~keptFlags.m_Left) | (wanted.m_Right & ~keptFlags.m_Right);
                if ((sides & Planting) != 0 ||
                    (wanted.m_General & ~keptFlags.m_General & Decoration & ~CompositionFlags.General.Lighting) != 0)
                    return copyOnly ? "The copy is missing tree or grass upgrades." : "Tree or grass upgrades may be removed.";
                if ((sides & CompositionFlags.Side.SoundBarrier) != 0) return "Noise barriers may be removed.";
                if ((wanted.m_General & ~keptFlags.m_General & CompositionFlags.General.Lighting) != 0)
                    return copyOnly ? "The copy is missing street lighting." : "Street lighting may be removed.";
                return "Some road or track upgrades may be removed.";
            }
            if (!em.HasBuffer<SubReplacement>(source)) return null;
            foreach (var item in em.GetBuffer<SubReplacement>(source, true))
            {
                if (!Live(em, item.m_Prefab)) continue;
                if (!em.HasBuffer<SubReplacement>(preview)) return ObjectWarning();
                var expected = Orient(item, reverse);
                bool kept = false;
                foreach (var copy in em.GetBuffer<SubReplacement>(preview, true))
                    if (copy.Equals(expected)) { kept = true; break; }
                if (!kept) return ObjectWarning();
            }
            return null;
        }
    }
}
