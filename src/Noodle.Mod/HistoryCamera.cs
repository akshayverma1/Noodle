using Unity.Mathematics;
using UnityEngine;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private void HighlightHistory()
        {
            var buffer = overlay.GetBuffer(out var writers);
            writers.Complete();
            impact.Highlight(EntityManager, buffer);
        }

        // Frame the handles the player moved, not the full elastic falloff
        // or every side road attached to the ends of a slope.
        private void FrameHistoryEdit(RoadPlan edit)
        {
            var rig = cameras.gamePlayController;
            if (rig == null || !cameras.TryGetViewer(out var viewer) || viewer.camera == null) return;
            var camera = viewer.camera;
            var min = new float3(float.PositiveInfinity);
            var max = new float3(float.NegativeInfinity);
            bool visible = true;
            void Include(float3 point)
            {
                var screen = camera.WorldToViewportPoint(point);
                visible &= screen.z > 0 && screen.x > .04f && screen.x < .96f && screen.y > .06f && screen.y < .94f;
                min = math.min(min, point);
                max = math.max(max, point);
            }

            if (edit.Moves != null)
            {
                foreach (var move in edit.Moves)
                {
                    var grips = move.Seed.Grips;
                    var target = move.Target.Positions;
                    if (move.Removed == 2) Include(move.Seed.Origin);
                    else if (move.Seed.Whole && move.Seed.Interior)
                        Include(move.Seed.Origin + target[0] - move.Seed.Before.Positions[0]);
                    else
                        for (int i = 0; i < target.Length && i < grips.Length; ++i)
                            if (grips[i]) Include(target[i]);
                }
            }
            else
            {
                if (edit.Remove != null)
                    foreach (var road in edit.Remove)
                    {
                        Include(road.Course.m_Curve.a);
                        Include(road.Course.m_Curve.d);
                    }
                int count = edit.RunCuts?.Count ?? edit.Design?.Chain?.Count ?? edit.Courses.Length;
                for (int i = 0; i < count; ++i)
                {
                    var c = edit.Courses[i].m_Curve;
                    Include(c.a);
                    Include(Colossal.Mathematics.MathUtils.Position(c, .5f));
                    Include(c.d);
                }
            }
            if (visible) return;
            rig.pivot = (Vector3)((min + max) * .5f);
            // Keep the viewing direction and current zoom for a single point.
            // Only pull back when the selected area would not fit.
            float span = math.length(max - min);
            float halfFov = math.radians(camera.fieldOfView * .5f);
            float fit = span * .65f / math.max(.05f, math.sin(halfFov) * math.min(1f, camera.aspect));
            if (fit > rig.zoom) rig.zoom = fit;
        }
    }
}
