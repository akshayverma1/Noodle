// Shared by the two local test assemblies. No camera controls ship with the mod.
using System;
using Game.Rendering;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed class RoadReview
    {
        // These three landmarks identify the independent areas of flat
        // land. The game can place them in different locations on each run.
        internal float3? Drop, Exit, Bridge;
        private float until;
        private int bookmark;

        internal bool Complete(World world, Action<string> log)
        {
            if (UnityEngine.Time.realtimeSinceStartup < until) return false;
            if (!(Drop is float3 drop && Exit is float3 exit && Bridge is float3 bridge))
                throw new InvalidOperationException("This visual review needs the combined 0.7 test map.");
            var camera = world.GetExistingSystemManaged<CameraUpdateSystem>().gamePlayController;
            void View(string caption, float3 p, float zoom, float angle = 87, float bearing = 0)
            {
                camera.angle = new float2(bearing, angle);
                float yaw = math.radians(bearing);
                camera.pivot = p - new float3(math.sin(yaw), 0, math.cos(yaw)) * (.12f * zoom);
                camera.zoom = zoom;
                log($"Review {bookmark} {caption} at {p}");
                until = UnityEngine.Time.realtimeSinceStartup + 14;
            }
            switch (++bookmark)
            {
                case 1: View("lane drop", drop + new float3(12, 0, -6), 148); break;
                case 2: View("lane gain", drop + new float3(-12, 0, -196), 148); break;
                case 3: View("widened entry", drop + new float3(-43, 0, -568), 163); break;
                case 4: View("graded exit", drop + new float3(58, 0, -656), 183); break;
                case 5: View("five lanes", exit + new float3(22, 0, -7), 167); break;
                case 6: View("bridge", bridge, 176, 27, -27); break;
                case 7: View("ring", drop + new float3(28, 0, 354), 292); break;
                default: return true;
            }
            return false;
        }
    }
}
