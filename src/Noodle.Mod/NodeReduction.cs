using System;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class NetworkDesign
    {
        // Joining two sections means the first section supplies the type,
        // direction, upgrades and elevation offsets for the combined span.
        private bool CanCombine(EntityManager em, int i)
        {
            if (Chain.Degrees[i] != 2 || Chain.Reverse[i - 1] != Chain.Reverse[i]) return false;
            var a = Chain.Sections[i - 1];
            var b = Chain.Sections[i];
            var node = Chain.NodeAt(i);
            bool Custom(Entity id) => em.HasBuffer<SubReplacement>(id) && em.GetBuffer<SubReplacement>(id, true).Length > 0;
            bool Links(Entity id) => em.HasBuffer<ConnectedNode>(id) && em.GetBuffer<ConnectedNode>(id, true).Length > 0;
            if (a.Type != b.Type || !ElevationProfile.SameStructure(em, a.Id, b.Id) ||
                !ElevationProfile.Stored(em, a.Id).Equals(ElevationProfile.Stored(em, b.Id)) ||
                RoadAttachments.Flags(em, a.Id) != RoadAttachments.Flags(em, b.Id) ||
                RoadAttachments.Flags(em, node) != default || Custom(node) || Custom(a.Id) || Custom(b.Id) ||
                Links(a.Id) || Links(b.Id) || RoadAttachments.HasAccess(em, a.Id) || RoadAttachments.HasAccess(em, b.Id))
                return false;

            var incoming = Chain.Axis(i - 1);
            var outgoing = Chain.Axis(i);
            // A short level landing is part of the junction. It keeps the
            // road paint level even when the rest of the branch climbs.
            bool Level(Bezier4x3 c) => math.abs(c.a.y - c.d.y) < .001f &&
                math.abs(c.a.y - c.b.y) < .001f && math.abs(c.a.y - c.c.y) < .001f;
            if (Chain.Degrees[i - 1] > 2 && Level(incoming) || Chain.Degrees[i + 1] > 2 && Level(outgoing)) return false;
            return math.distance(incoming.d.xz, outgoing.a.xz) < .01f;
        }

        // Keep inserted profile stops. Only pre-existing, interchangeable
        // nodes can disappear. Map survivors back to their original entities.
        private Bezier4x3[] ReduceRun(EntityManager em, Bezier4x3[] fitted, ref int[] indices,
            Func<int, bool> retain, double[] stations = null)
        {
            int count = Chain.Count;
            if (!ChangeNodes || count < 2) return fitted;
            var fixedNodes = new bool[fitted.Length + 1];
            for (int j = 1; j < fitted.Length; ++j) fixedNodes[j] = true;
            double width = 0;
            for (int i = 0; i < count; ++i)
            {
                width = Math.Max(width, Chain.Sections[i].Width);
                if (i > 0 && !retain(i) && CanCombine(em, i)) fixedNodes[indices?[i] ?? i] = false;
            }

            var curves = Array.ConvertAll(fitted, Points);
            var reduced = SpanReduction.Reduce(curves, j => fixedNodes[j], out var map, width / 2);
            if (reduced.Length == fitted.Length) return fitted;
            float3 World(LanePose p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
            var result = Array.ConvertAll(reduced, c => new Bezier4x3(World(c[0]), World(c[1]), World(c[2]), World(c[3])));
            // A fitted section may already use part of the height budget.
            // Check joined sections against the requested grade itself.
            if (stations != null)
            {
                int from = 0;
                for (int to = 1; to < map.Length; ++to)
                {
                    if (map[to] < 0) continue;
                    if (to > from + 1 && MissesProfile(result[map[from]], stations[from], stations[to])) return fitted;
                    from = to;
                }
            }
            if (indices == null) indices = map;
            else
                for (int i = 0; i <= count; ++i) indices[i] = map[indices[i]];
            return result;
        }
    }
}
