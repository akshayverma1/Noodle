using System;
using System.Collections;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        // TerrainSystem owns the rendered heightmap. The CPU height array is
        // readback only. Use a soft native brush and measure the result later.
        private IEnumerable Sculpt(JObject op, JObject step, bool apply)
        {
            var center = Ground(op["center"]);
            float radius = (float)op["radius"];
            float target = (float?)op["level"] ?? center.y + (float)op["delta"];
            bool level = op["level"] != null;
            step["before"] = center.y;
            step["target"] = target;
            NearbyBuildings(step, center.xz - radius, center.xz + radius, (t, size) =>
                InFootprint(math.mul(math.inverse(t.m_Rotation), center - t.m_Position), size, radius));
            if (!apply) yield break;
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            try
            {
                var mask = new Color[size * size];
                float strength = level ? 1 : (target - center.y) / (2000 * math.clamp(UnityEngine.Time.unscaledDeltaTime, .05f, 1));
                // The native tool remaps tiny strengths. Encode their magnitude
                // in the mask instead so small grading operations stay small.
                float gain = math.min(1, math.abs(strength) / .002f);
                if (gain > 0) strength /= gain;
                for (int i = 0; i < mask.Length; ++i)
                {
                    var uv = (new float2(i % size, i / size) + .5f) * (2f / size) - 1;
                    float weight = gain * (1 - math.smoothstep((float)op["core"], 1, math.length(uv)));
                    mask[i] = new Color(weight, weight, weight, weight);
                }
                texture.SetPixels(mask);
                texture.Apply(false, false);
                var brush = new Brush
                {
                    m_Position = center, m_Start = center, m_Target = new float3(center.x, target, center.z),
                    m_Size = radius * 2, m_Strength = strength, m_Opacity = 1
                };
                terrain.ApplyBrush(level ? TerraformingType.Level : TerraformingType.Shift,
                    new Bounds2(center.xz - radius, center.xz + radius), brush, texture);
                step["applied"] = true;
                for (int i = 0; i < 30; ++i)
                {
                    yield return null;
                    if (i >= 5 && math.abs(Ground(op["center"]).y - center.y) > .015f) break;
                }
                float after = Ground(op["center"]).y;
                step["after"] = after;
                if (math.abs(after - target) > .2f)
                    throw new InvalidOperationException($"Ground at the centre reached {after:F2} m. Check the slope before continuing.");
            }
            finally { UnityEngine.Object.Destroy(texture); }
        }
    }
}
