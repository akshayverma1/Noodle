// Shared by the two independent test builds. No reference to Noodle.Core.
// Record geometry, never runtime entity indices. The game assigns fresh IDs on load.
using System;
using System.Collections.Generic;
using System.IO;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed class RouteArchive
    {
        private sealed class Record
        {
            public string Pair, Scenario;
            public int TwoWay;
            public readonly List<Bezier4x3> Edges = new List<Bezier4x3>();
        }
        private readonly List<Record> records = new List<Record>();
        private static string Location(string copy) => Path.ChangeExtension(copy, ".routes");

        internal void RecordRoute(EntityManager em, Entity from, Entity to, string pair = null, Entity twoWay = default,
            bool both = false, string scenario = "", List<Entity> corridor = null)
        {
            var route = new Record { Pair = pair, Scenario = scenario, TwoWay = both ? 3 : twoWay == from ? 1 : twoWay == to ? 2 : 0 };
            var chain = corridor ?? RouteProbe.Chain(em, from, to);
            for (int i = 0; i < chain.Count; i += 2)
                route.Edges.Add(em.GetComponentData<Curve>(chain[i]).m_Bezier);
            records.Add(route);
        }

        internal void Write(string copy)
        {
            using (var w = new BinaryWriter(new FileStream(Location(copy), FileMode.CreateNew, FileAccess.Write)))
            {
                void Point(float3 p) { w.Write(p.x); w.Write(p.y); w.Write(p.z); }
                w.Write(2);
                w.Write(records.Count);
                foreach (var route in records)
                {
                    w.Write(route.Pair ?? "");
                    w.Write(route.Scenario);
                    w.Write(route.TwoWay);
                    w.Write(route.Edges.Count);
                    foreach (var c in route.Edges) { Point(c.a); Point(c.b); Point(c.c); Point(c.d); }
                }
            }
        }

        private static bool Same(Bezier4x3 a, Bezier4x3 b) => math.distance(a.a, b.a) < .025f &&
            math.distance(a.b, b.b) < .05f && math.distance(a.c, b.c) < .05f && math.distance(a.d, b.d) < .025f;

        internal static bool Verify(string copy, World world, Action<string> log,
            Action<Entity, Entity, string, int, string, List<Entity>> onVerified = null)
        {
            var file = new FileInfo(Location(copy));
            if (!file.Exists) return false;
            if (file.Length > 512000 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Invalid test route file");
            var em = world.EntityManager;
            using (var r = new BinaryReader(file.OpenRead()))
            using (var roads = em.CreateEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(),
                ComponentType.ReadOnly<Curve>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>()))
            using (var entities = roads.ToEntityArray(Allocator.Temp))
            {
                float3 Point() => new float3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                Entity Find(Bezier4x3 shape)
                {
                    foreach (var e in entities)
                        if (Same(shape, em.GetComponentData<Curve>(e).m_Bezier)) return e;
                    throw new InvalidOperationException("Missing saved road at " + shape.a);
                }
                int version = r.ReadInt32(), count = r.ReadInt32();
                if ((version != 1 && version != 2) || count < 1 || count > 192) throw new InvalidDataException("Invalid route count");
                for (int i = 0; i < count; ++i)
                {
                    string pair = r.ReadString();
                    string scenario = version > 1 ? r.ReadString() : "";
                    if (scenario.Length > 64) throw new InvalidDataException("Invalid test label");
                    int twoWay = r.ReadInt32(), n = r.ReadInt32();
                    if (n < 2 || n > 192 || twoWay < 0 || twoWay > 3) throw new InvalidDataException("Invalid edge count");
                    var curves = new Bezier4x3[n];
                    for (int j = 0; j < n; ++j) curves[j] = new Bezier4x3(Point(), Point(), Point(), Point());
                    var first = Find(curves[0]);
                    var last = Find(curves[n - 1]);
                    bool ring = scenario == "ring" || scenario == "ring-seam";
                    var chain = new List<Entity>();
                    if (ring)
                    {
                        chain.Add(first);
                        for (int j = 1; j < n; ++j)
                        {
                            var node = em.GetComponentData<Edge>(chain[chain.Count - 1]).m_End;
                            var next = Find(curves[j]);
                            if (em.GetComponentData<Edge>(next).m_Start != node || chain.Contains(next))
                                throw new InvalidOperationException("Broken ring");
                            chain.Add(node);
                            chain.Add(next);
                        }
                        if (scenario == "ring" && em.GetComponentData<Edge>(last).m_End != em.GetComponentData<Edge>(first).m_Start)
                            throw new InvalidOperationException("Draw ring is open");
                    }
                    else chain = RouteProbe.Chain(em, first, last);
                    if (chain.Count != 2 * n - 1) throw new InvalidOperationException("Saved edge count changed");
                    for (int j = 0; j < n; ++j)
                        if (!Same(curves[j], em.GetComponentData<Curve>(chain[j * 2]).m_Bezier))
                            throw new InvalidOperationException("Saved geometry changed");
                    if (!RouteProbe.Check(em, first, last, out string lanes, pair == "" ? null : pair,
                        twoWay == 1 ? first : twoWay == 2 ? last : Entity.Null, twoWay == 3, chain)) throw new InvalidOperationException(lanes);
                    if (!PathProbe.Check(world, first, last, out string path, both: twoWay == 3 || ring, corridor: chain))
                        throw new InvalidOperationException(path);
                    onVerified?.Invoke(first, last, pair, twoWay, scenario, chain);
                    log($"Route {i + 1}/{count} {lanes} {path}");
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Invalid trailing data");
                log($"PASS {count} route checks matched saved cubics, physical lanes and car routes");
                return true;
            }
        }
    }
}
