using System;
using Colossal.Mathematics;
using Game.Rendering;
using Game.Simulation;
using Newtonsoft.Json.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace Noodle.Mod
{
    // Keep the frustum at capture time. Panning or changing zoom between
    // looking at the image and marking a point must not move that point.
    internal sealed class CapturedView
    {
        internal readonly string Id = Guid.NewGuid().ToString("N");
        internal int Width, Height;
        private readonly Line3.Segment origin, right, down;

        internal static void Frame(CameraUpdateSystem cameras, float3 centre, float2 angles, float width, bool initial)
        {
            var rig = cameras.gamePlayController;
            if (initial)
            {
                rig.angle = angles;
                rig.zoom = width * .82f;
                rig.pivot = centre;
                return;
            }
            // Calibrate using the rendered view, including its off-axis pivot.
            if (!cameras.TryGetViewer(out var viewer)) return;
            float3 Ground(float u)
            {
                var ray = viewer.camera.ViewportPointToRay(new Vector3(u, .5f, 0));
                return (float3)ray.origin + (float3)ray.direction * ((centre.y - ray.origin.y) / ray.direction.y);
            }
            float span = math.distance(Ground(1), Ground(0));
            var shift = centre - Ground(.5f);
            if (!math.isfinite(span) || !math.all(math.isfinite(shift)) || math.length(shift) > width || span < 1) return;
            rig.pivot += (Vector3)shift;
            rig.zoom *= math.clamp(width / span, .70f, 1.30f);
        }

        internal CapturedView(Camera camera)
        {
            Line3.Segment Ray(float u, float v) => new Line3.Segment(
                camera.ViewportToWorldPoint(new Vector3(u, v, camera.nearClipPlane)),
                camera.ViewportToWorldPoint(new Vector3(u, v, camera.farClipPlane)));
            origin = Ray(0, 1);
            right = Ray(1, 1);
            down = Ray(0, 0);
        }

        internal JArray Project(TerrainSystem terrain, JArray pixels)
        {
            var data = terrain.GetHeightData(true);
            var points = new JArray();
            foreach (var pixel in pixels)
            {
                float u = (float)pixel["u"] / Width, v = (float)pixel["v"] / Height;
                float3 At(float3 a, float3 b, float3 c) => a + u * (b - a) + v * (c - a);
                var line = new Line3.Segment(At(origin.a, right.a, down.a), At(origin.b, right.b, down.b));
                if (!TerrainUtils.Raycast(ref data, line, false, out float t, out _, out _))
                    throw new InvalidOperationException($"Point {points.Count + 1} misses the terrain. Choose a point on the map.");
                var p = math.lerp(line.a, line.b, t);
                points.Add(new JObject { ["x"] = p.x, ["z"] = p.z });
            }
            return points;
        }
    }
}
