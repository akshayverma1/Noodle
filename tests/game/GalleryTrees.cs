// Only compiled into Smoke for screenshots on a disposable Plains map.
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        // Leave both Move alignments clear and give Smooth two matching
        // backgrounds. The sites are on the disposable, unsaved Plains map.
        private void ClearComparisonSites()
        {
            var commands = World.GetExistingSystemManaged<Game.EndFrameBarrier>().CreateCommandBuffer();
            using var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Objects.Tree>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.Exclude<Owner>(),
                ComponentType.Exclude<Deleted>());
            using var ids = query.ToEntityArray(Allocator.TempJob);
            using var transforms = query.ToComponentDataArray<Game.Objects.Transform>(Allocator.TempJob);
            for (int i = 0; i < transforms.Length; i++)
            {
                var p = transforms[i].m_Position.xz;
                if (math.all(math.abs(p - sites[1].xz) < new float2(365, 410)) ||
                    math.all(math.abs(p - sites[6].xz) < new float2(330, 187)) ||
                    math.all(math.abs(p - sites[7].xz) < new float2(310, 150)) ||
                    math.all(math.abs(p - sites[8].xz) < new float2(265, 135)) ||
                    math.all(math.abs(p - sites[9].xz) < new float2(265, 150)))
                    commands.AddComponent<Deleted>(ids[i]);
            }
        }

        private void GalleryTrees(int shot)
        {
            var em = EntityManager;
            var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
            var trees = new List<Entity>();
            var broadleaf = new List<Entity>();
            using (var query = em.CreateEntityQuery(ComponentType.ReadOnly<TreeData>(),
                ComponentType.ReadOnly<ObjectData>(), ComponentType.ReadOnly<ObjectGeometryData>(),
                ComponentType.ReadOnly<PrefabData>(), ComponentType.Exclude<PlaceholderObjectElement>()))
            using (var ids = query.ToEntityArray(Allocator.Temp))
            foreach (var id in ids)
            {
                trees.Add(id);
                var name = prefabs.GetPrefabName(id).ToLowerInvariant();
                if (name.Contains("oak") || name.Contains("maple") || name.Contains("linden") ||
                    name.Contains("beech") || name.Contains("chestnut") || name.Contains("elm"))
                    broadleaf.Add(id);
            }
            if (broadleaf.Count != 0) trees = broadleaf;
            if (trees.Count == 0) { Mod.Log.Info("No tree prefabs for the gallery"); return; }
            trees.Sort((x, y) => string.CompareOrdinal(prefabs.GetPrefabName(x), prefabs.GetPrefabName(y)));

            // Reserve both the game's final road widths and the unbuilt previews,
            // including both versions of the road in the locked-camera comparisons.
            var centre = GalleryPoint(shot, 480, 270);
            float reach = math.distance(centre.xz, GalleryPoint(shot, -60, -60).xz) + 20;
            var built = new List<(Bezier4x2 curve, float margin)>();
            using (var ids = roads.ToEntityArray(Allocator.Temp))
            foreach (var id in ids)
            {
                var curve = em.GetComponentData<Game.Net.Curve>(id).m_Bezier.xz;
                if (MathUtils.Distance(curve, centre.xz, out _) > reach) continue;
                var type = em.GetComponentData<PrefabRef>(id).m_Prefab;
                float halfWidth = em.GetComponentData<NetGeometryData>(type).m_DefaultWidth * .5f;
                float treeMargin = shot == 1 ? 15 : shot == 5 || shot == 7 ? 11 : 8;
                built.Add((curve, halfWidth + treeMargin));
            }
            float half = 133 * MetresPerPixel[shot];
            var planted = new List<float3>();
            bool Clear(float2 p)
            {
                if (shot != 1)
                foreach (var path in alignments[shot])
                    foreach (var q in path)
                    {
                        var delta = math.abs(p - q.xz);
                        if (shot == 9) delta.y -= half;
                        if (math.lengthsq(delta) < 18 * 18) return false;
                    }
                foreach (var road in built)
                    if (MathUtils.Distance(road.curve, p, out _) < road.margin) return false;
                foreach (var tree in planted)
                    if (math.distancesq(p, tree.xz) < 5 * 5) return false;
                return true;
            }

            // Ellipse centres, radii and number of attempts from render.cjs.
            var random = new Unity.Mathematics.Random((uint)(shot == 9 ? 562 : 5003 + shot * 678));
            void Grove(int x, int y, int rx, int ry, int attempts)
            {
                for (int i = 0; i < attempts; i++)
                {
                    float angle = random.NextFloat(2 * math.PI), r = math.sqrt(random.NextFloat());
                    float u = x + rx * math.cos(angle) * r, v = y + ry * math.sin(angle) * r;
                    if (shot != 1 && (u < -35 || u > 995 || v < -35 || v > 575)) continue;
                    var p = GalleryPoint(shot, u, v);
                    if (!Clear(p.xz)) continue;
                    if (shot == 9)
                    {
                        // Duplicate the same grove in both halves, keeping the
                        // fold free of trunks even if a crown extends over it.
                        if (v < 6 || v > 260) continue;
                        var twin = GalleryPoint(shot, u, v + 266);
                        if (!Clear(twin.xz)) continue;
                        planted.Add(twin);
                    }
                    planted.Add(p);
                }
            }
            switch (shot)
            {
                case 1:
                    Grove(79, 190, 180, 240, 330); Grove(847, 338, 188, 290, 393);
                    Grove(517, 8, 456, 89, 173); Grove(451, 521, 428, 85, 201);
                    Grove(404, 234, 266, 219, 133); Grove(570, 240, 250, 169, 109);
                    // The lower camera sees beyond the overhead frame. Carry
                    // the woodland out along the distant highway approaches.
                    Grove(165, -130, 115, 105, 495); Grove(789, -129, 103, 118, 430);
                    Grove(178, 664, 94, 91, 348); Grove(784, 676, 88, 103, 380);
                    Grove(433, -34, 166, 87, 366); Grove(495, 585, 168, 66, 291);
                    Grove(300, 225, 70, 104, 188); Grove(657, 325, 66, 121, 220);
                    break;
                case 2:
                    Grove(167, 6, 195, 111, 48); Grove(499, 524, 220, 123, 55);
                    Grove(957, 433, 110, 173, 50); Grove(836, 72, 80, 63, 9); Grove(89, 204, 60, 54, 8);
                    break;
                case 3:
                    Grove(74, 230, 109, 88, 39); Grove(835, 477, 156, 89, 34);
                    Grove(513, 533, 104, 58, 17); Grove(920, 181, 104, 65, 25);
                    break;
                case 4:
                    Grove(350, 78, 156, 84, 46); Grove(959, 416, 140, 186, 71);
                    Grove(249, 541, 208, 82, 52); Grove(67, 164, 63, 53, 11);
                    break;
                case 5:
                    Grove(480, 270, 208, 73, 190); Grove(491, 273, 155, 62, 22);
                    Grove(346, 305, 100, 34, 25); Grove(618, 233, 105, 42, 25);
                    Grove(-5, 28, 290, 137, 87); Grove(881, 548, 234, 126, 81);
                    Grove(618, 1, 94, 43, 15); Grove(199, 506, 60, 55, 9);
                    break;
                case 6:
                    Grove(60, 45, 243, 123, 64); Grove(315, 191, 90, 48, 11);
                    Grove(852, 535, 249, 152, 63); Grove(613, 464, 80, 61, 12);
                    break;
                case 7:
                    Grove(915, 54, 185, 143, 71); Grove(428, 530, 122, 64, 28);
                    Grove(37, 289, 143, 58, 30); Grove(696, 120, 86, 62, 12); Grove(75, 490, 117, 62, 20);
                    break;
                case 8:
                    Grove(23, 19, 160, 144, 39); Grove(524, 523, 237, 98, 42);
                    Grove(912, 314, 111, 106, 31); Grove(826, -9, 112, 63, 24); Grove(152, 456, 40, 44, 6);
                    break;
                case 9:
                    Grove(56, -10, 182, 92, 51); Grove(263, 248, 145, 40, 19);
                    Grove(536, 22, 98, 39, 14); Grove(743, 231, 85, 44, 14); Grove(979, 3, 100, 79, 28);
                    break;
            }

            var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            // UIUpdate runs after this frame's modification pass. Submit native
            // object definitions at the start of the next frame so the game
            // creates the objects and adds them to its spatial and render data.
            var commands = World.GetExistingSystemManaged<Game.EndFrameBarrier>().CreateCommandBuffer();
            for (int i = 0; i < planted.Count; i++)
            {
                var p = planted[i];
                p.y = TerrainUtils.SampleHeight(ref terrain, p);
                // Match species, rotation and age in the Smooth comparison.
                var variant = Unity.Mathematics.Random.CreateFromIndex((uint)((shot == 9 ? i / 2 : i) + shot * 5003));
                var type = trees[variant.NextInt(trees.Count)];
                var id = commands.CreateEntity();
                commands.AddComponent(id, new CreationDefinition
                {
                    m_Prefab = type, m_RandomSeed = variant.NextInt(), m_Flags = CreationFlags.Permanent
                });
                commands.AddComponent(id, new ObjectDefinition
                {
                    m_Position = p, m_Rotation = quaternion.RotateY(variant.NextFloat(2 * math.PI)),
                    m_Age = variant.NextFloat(.17f, .59f), m_Scale = 1f, m_Intensity = 1f,
                    m_Probability = 100, m_ParentMesh = -1, m_PrefabSubIndex = -1
                });
                commands.AddComponent(id, new Updated());
            }
            Mod.Log.Info($"Gallery {shot} requested {planted.Count} trees from {trees.Count} prefabs");
        }
    }
}
