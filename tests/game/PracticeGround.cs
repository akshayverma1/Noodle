// Compiled only for the disposable practice map.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Curve = Game.Net.Curve;

namespace Noodle.Mod
{
    internal static class PracticeGround
    {
        private const int Radius = 960;
        private const int Inner = 780;

        // Choose a dry patch without a road, close to the centre of Plains.
        // Level the interior with the game's terrain brush, feathering the rim.
        internal static float3 Level(World world, EntityQuery roads, float3? avoid = null, float3? alsoAvoid = null)
        {
            var terrain = world.GetExistingSystemManaged<TerrainSystem>();
            var heights = terrain.GetHeightData(true);
            var water = world.GetExistingSystemManaged<WaterSystem>().GetSurfaceData(out var pending);
            pending.Complete();
            float best = float.MaxValue;
            float3 centre = default;
            var rails = new List<Curve>();
            if (avoid.HasValue)
            {
                var em = world.EntityManager;
                using (var edges = em.CreateEntityQuery(ComponentType.ReadOnly<Edge>(),
                    ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Curve>()))
                using (var ids = edges.ToEntityArray(Allocator.Temp))
                foreach (var id in ids)
                    if (em.HasComponent<TrackData>(em.GetComponentData<PrefabRef>(id).m_Prefab))
                        rails.Add(em.GetComponentData<Curve>(id));
            }
            using (var curves = roads.ToComponentDataArray<Curve>(Allocator.Temp))
            for (int x = -3600; x <= 3600; x += 240)
            for (int z = -3600; z <= 3600; z += 240)
            {
                float3 p = new float3(x, 0, z);
                if (avoid.HasValue && math.distance(p.xz, avoid.Value.xz) < 2 * Radius + 100) continue;
                if (alsoAvoid.HasValue && math.distance(p.xz, alsoAvoid.Value.xz) < 2 * Radius + 100) continue;
                bool safe = true;
                foreach (var curve in curves)
                {
                    if (MathUtils.Distance(curve.m_Bezier.xz, p.xz, out _) > Radius + 90) continue;
                    safe = false;
                    break;
                }
                foreach (var rail in rails)
                    if (MathUtils.Distance(rail.m_Bezier.xz, p.xz, out _) < Inner)
                    { safe = false; break; }
                if (!safe) continue;
                float low = float.MaxValue, high = float.MinValue;
                for (int i = -Radius; i <= Radius && safe; i += 64)
                for (int j = -Radius; j <= Radius; j += 64)
                {
                    if (i * i + j * j > Radius * Radius) continue;
                    float3 sample = p + new float3(i, 0, j);
                    if (WaterUtils.SampleDepth(ref water, sample) > .05f) { safe = false; break; }
                    float h = TerrainUtils.SampleHeight(ref heights, sample);
                    low = math.min(h, low);
                    high = math.max(h, high);
                }
                float score = high - low + math.length(p.xz) * .001f;
                if (!safe || score >= best) continue;
                best = score;
                p.y = (low + high) * .5f;
                centre = p;
            }
            if (best == float.MaxValue) throw new InvalidOperationException("No open, dry site for practice roads.");
            const int size = 256;
            var map = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            try
            {
                var mask = new Color32[size * size];
                for (int i = 0; i < size; ++i)
                for (int j = 0; j < size; ++j)
                {
                    float distance = math.length((new float2(i, j) + .5f) / size * 2 - 1) * Radius;
                    byte value = (byte)math.round(255 * (1 - math.smoothstep(Inner, Radius - 8, distance)));
                    mask[j * size + i] = new Color32(value, value, value, value);
                }
                map.SetPixels32(mask);
                map.Apply();
                var brush = new Game.Tools.Brush
                {
                    m_Position = centre, m_Start = centre, m_Target = centre,
                    m_Size = Radius * 2, m_Strength = 1, m_Opacity = 1
                };
                terrain.ApplyBrush(TerraformingType.Level, new Bounds2(centre.xz - Radius, centre.xz + Radius), brush, map);
            }
            finally { UnityEngine.Object.Destroy(map); }
            Mod.Log.Info($"Practice terrain centred at {centre}, score {best:F1}");
            return centre;
        }

        internal static float3 Check(World world, float3 centre, bool editor = false)
        {
            var heights = world.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            centre.y = TerrainUtils.SampleHeight(ref heights, centre);
            if (editor)
            {
                // Existing map objects can pin isolated spots to the original
                // terrain. Find a flat footprint for the extra examples within
                // the area we levelled. The outermost road is 541 m away.
                float3 best = centre;
                float least = float.MaxValue;
                for (int i = -210; i <= 210; i += 30)
                for (int j = -210; j <= 210; j += 30)
                {
                    int shift = i * i + j * j;
                    if (shift > 210 * 210 || shift >= least) continue;
                    var p = centre + new float3(i, 0, j);
                    bool clear = true;
                    for (int x = -440; x <= 440 && clear; x += 8)
                    for (int z = -544; z <= 440; z += 8)
                    {
                        if (x * x + z * z > 440 * 440 && (z >= -478 || x < -213 || x > 126)) continue;
                        if (math.abs(TerrainUtils.SampleHeight(ref heights, p + new float3(x, 0, z)) - p.y) <= .1f)
                            continue;
                        clear = false;
                        break;
                    }
                    if (!clear) continue;
                    least = shift;
                    best = p;
                }
                if (least < float.MaxValue)
                {
                    Mod.Log.Info($"Editor examples centred at {best} on verified flat terrain");
                    return best;
                }
            }
            float worst = 0;
            for (int x = -540; x <= 540; x += 10)
            for (int z = -540; z <= 540; z += 10)
            {
                float h = TerrainUtils.SampleHeight(ref heights, centre + new float3(x, 0, z));
                worst = math.max(worst, math.abs(h - centre.y));
            }
            Mod.Log.Info($"Practice pad height {centre.y:F3}, maximum deviation {worst:F3} m");
            if (worst > .1f) throw new InvalidOperationException("The practice terrain has not settled.");
            return centre;
        }

        internal static RoadPlan Examples(World world, HighwayCatalog catalog, RoadPlan basePad, float3 centre, bool left)
        {
            var courses = new List<Game.Tools.NetCourse>(basePad.Courses);
            var types = new List<Entity>();
            for (int i = 0; i < courses.Count; ++i) types.Add(basePad.TypeAt(i));
            var heights = world.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            var em = world.EntityManager;
            float3 P(float x, float z, float y = 0) => centre + new float3(x, y, z);
            void Add(Entity type, Bezier4x3 curve)
            {
                var course = RoadPlan.Course(curve, Entity.Null, Entity.Null, 0, 1);
                ElevationProfile.SetOffsets(ref heights, ref course, em.GetComponentData<NetGeometryData>(type).m_ElevationLimit);
                types.Add(type);
                courses.Add(course);
            }
            void Line(int lanes, float3 a, float3 b) => Add(catalog.Stock(lanes).Prefab, NetUtils.StraightCurve(a, b));
            // West bank, one of each stock one-way, in order.
            for (int i = 1; i <= 5; ++i)
                Line(i, P(-525, 180 - 60 * i), P(-345, 180 - 60 * i));
            // Two uninterrupted mainlines for a one-lane slip road.
            Line(4, P(-195, 220), P(-5, 220));
            Line(3, P(5, 290), P(195, 290));
            // Leave the outside of both crossings open. The first has
            // opposing ends, the second has two eastbound straights.
            Line(1, P(262, 245), P(355, 245));
            Line(1, P(355, 91), P(262, 91));
            // Keep the complete underpass clear of the separate straight-
            // entry loop even after both examples have been built.
            Line(1, P(213, 304), P(260, 304));
            Line(1, P(624, 304), P(702, 304));
            // The gap is short along both eastbound approaches. This gives
            // Allow slide space to pull a loop away from both selected ends.
            Line(1, P(-375, 350), P(-325, 350));
            Line(1, P(-255, 390), P(-68, 390));
            // Each of these ramps continues an existing lane drop and
            // arrives at an existing gain. Neither parent needs a new cut.
            void Change(float a, float b)
            {
                Line(3, P(-199, a), P(-100, a));
                Line(2, P(-100, a), P(-10, a));
                Line(2, P(10, b), P(100, b));
                Line(3, P(100, b), P(199, b));
            }
            Change(-168, -104);
            Change(-348, -413);
            // Reverse the layout for left-hand traffic.
            float hand = left ? -1 : 1;
            Line(2, P(-670, 220 - 22 * hand), P(-600, 220 - 22 * hand));
            Line(2, P(-600, 220 + 22 * hand), P(-670, 220 + 22 * hand));
            Line(2, P(168, -570 - 52 * hand), P(282, -570 - 26 * hand));
            Line(2, P(298, -570 + 26 * hand), P(184, -570 + 48 * hand));
            // Closely spaced nodes for Move and Smooth.
            var offsets = new float[] { 0, 0, 6, 25, 16, 36, 29, 40, 40 };
            for (int i = 0; i < 8; ++i)
            {
                float x = -192 + 40 * i;
                Line(2, P(x, 561), P(x + 40, 561));
                Line(2, P(x, 634 + offsets[i]), P(x + 40, 634 + offsets[i + 1]));
            }
            // Keep the full bends inside the level disc. The feathered rim
            // can introduce an extra section at a change of elevation.
            var bend = new Bezier4x3(P(-504, 568), P(-472, 520), P(-408, 520), P(-376, 568));
            Add(catalog.Stock(3).Prefab, MathUtils.Cut(bend, new float2(0, .5f)));
            Add(catalog.Stock(3).Prefab, MathUtils.Cut(bend, new float2(.5f, 1)));
            Add(catalog.Stock(2).Prefab, new Bezier4x3(P(-650, -341), P(-623, -341), P(-595, -327), P(-565, -327)));
            Add(catalog.Stock(2).Prefab, new Bezier4x3(P(-565, -327), P(-535, -327), P(-502, -370), P(-475, -370)));
            Add(catalog.Stock(2).Prefab, new Bezier4x3(P(-475, -370), P(-448, -370), P(-415, -344), P(-385, -344)));
            // The short, nearly perpendicular approach in the reported loop.
            Line(1, P(406, 60), P(406, 6));
            // Room to descend from the 8.75 m deck at the default 6%.
            Line(1, P(626, -90), P(712, -90));
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--noodleAnarchy") >= 0)
                Line(1, P(361, -42, .5f), P(451, -42, .5f));
            // Curves and an elevated pair spanning an intact lower road.
            Add(catalog.Stock(2).Prefab, new Bezier4x3(P(-218, -270), P(-178, -270), P(-145, -228), P(-95, -228)));
            Add(catalog.Stock(2).Prefab, new Bezier4x3(P(95, -288), P(145, -288), P(178, -246), P(218, -246)));
            Line(2, P(-235, 442, 14), P(-100, 442, 14));
            Line(2, P(100, 442, 14), P(235, 442, 14));
            Line(3, P(0, 365), P(0, 515));
            // Free highway ends for the other tools.
            Line(3, P(-512, -427), P(-355, -427));
            Line(4, P(-310, -575), P(-120, -575));
            // An isolated four-section run for the elastic Move gesture.
            Line(3, P(171.5f, -455), P(235, -440));
            Line(3, P(235, -440), P(362, -410));
            Line(3, P(362, -410), P(493, -435));
            Line(3, P(493, -435), P(558.5f, -447.5f));
            var prefabs = world.GetExistingSystemManaged<PrefabSystem>();
            using (var query = em.CreateEntityQuery(ComponentType.ReadOnly<RoadData>(), ComponentType.ReadOnly<NetGeometryData>()))
            using (var entities = query.ToEntityArray(Allocator.Temp))
            foreach (var entity in entities)
                if (prefabs.GetPrefabName(entity) == "Highway Twoway - 4 lanes" && HighwayCatalog.Available(em, entity))
                    Add(entity, NetUtils.StraightCurve(P(-400, 485), P(-400, 345)));
            Mod.Log.Info($"Practice examples {courses.Count} sections including one- through five-lane highways");
            return new RoadPlan(basePad.Prefab, courses.ToArray(), types: types.ToArray());
        }
    }
}
