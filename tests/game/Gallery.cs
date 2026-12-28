// Smoke only. Build the nine studies on isolated sites in a paused new game.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private readonly float3[] sites = new float3[10];
        private readonly List<float3[]>[] alignments = new List<float3[]>[10];
        private readonly List<NetCourse> courses = new List<NetCourse>();
        private readonly List<Entity> types = new List<Entity>();
        private static readonly float[] MetresPerPixel = { 0, 1.66f, .45f, .45f, .44f, .55f, .65f, .50f, .46f, .52f };
        private bool galleryFailed;
        private int galleryBaseCount;

        private float3 GalleryPoint(int shot, float x, float y, float height = 0) =>
            sites[shot] + new float3(x - 480, 0, 270 - y) * MetresPerPixel[shot] + new float3(0, height, 0);
        private float3[] GalleryPath(int shot, int alignment) => alignments[shot][alignment];

        private void ReadGallery()
        {
            string dir = PictureFolder();
            pictures = Directory.CreateDirectory(Path.Combine(dir, "Gallery")).FullName;
            foreach (var line in File.ReadLines(Path.Combine(dir, "centrelines.csv")))
            {
                var values = line.Split(',');
                int shot = int.Parse(values[0], CultureInfo.InvariantCulture);
                var points = new float3[values.Length / 2];
                float Read(int i) => float.Parse(values[i], CultureInfo.InvariantCulture);
                for (int i = 0; i < points.Length; i++)
                    points[i] = GalleryPoint(shot, Read(2*i + 1), Read(2*i + 2) + (shot == 9 ? 133 : 0));
                (alignments[shot] ??= new List<float3[]>()).Add(points);
            }
        }

        private void GalleryAdd(int lanes, Bezier4x3 curve) => GalleryAdd(tool.Highways.Stock(lanes).Prefab, curve);

        private void GalleryAdd(Entity prefab, Bezier4x3 curve)
        {
            var course = RoadPlan.Course(curve, Entity.Null, Entity.Null, 0, 1);
            var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
            ElevationProfile.SetOffsets(ref terrain, ref course, EntityManager.GetComponentData<NetGeometryData>(prefab).m_ElevationLimit);
            types.Add(prefab);
            courses.Add(course);
        }

        // Capture a plan for checking the tapers and several lower views of
        // the same built interchange. All offsets are in metres from the crossing.
        private static readonly (string tag, float yaw, float pitch, float width, float x, float z)[] TurbineViews =
        {
            ("-plan", 90, 88, 1594, 0, 0),
            ("-wide", 89, 23, 628, -18, -15),
            ("-south", 12, 13, 325, -62, -38),
            ("", 3, 11, 277, -45, -72),
            ("-bridge", -12, 10, 235, 131, -52),
            ("-low", -1, 8, 176, 98, -78),
            ("-west", -94, 16, 385, 70, 35),
            ("-sweep", -98, 12, 313, 57, 49),
            ("-north", -178, 14, 318, 45, 56),
            ("-deck", 23, 17, 235, -105, -63)
        };

        private void FrameGallery(int shot, bool initial, int view = 0)
        {
            float width = 960 * MetresPerPixel[shot];
            var centre = sites[shot];
            var angles = new float2(0, 88);
            if (shot == 1)
            {
                var pose = TurbineViews[view];
                angles = new float2(pose.yaw, pose.pitch);
                width = pose.width;
                centre += new float3(pose.x, 0, pose.z);
            }
            bool panel = shot == 2 || shot == 3 || shot == 4 || shot == 7 || shot == 8;
            if (panel) centre.x -= width * (shot == 7 ? .092f : .058f);
            if (shot == 4) width *= 1.07f;
            if (shot == 2) width *= 1.08f;
            FramePicture(centre, angles, width, initial);
        }

        private void FramePicture(float3 centre, float2 angles, float width, bool initial)
        {
            var cameras = World.GetExistingSystemManaged<CameraUpdateSystem>();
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
            if (math.length(shift) > width || span < 1) return;
            rig.pivot += (Vector3)shift;
            rig.zoom *= math.clamp(width / span, .70f, 1.30f);
        }

        private void CaptureGallery(int shot, string suffix = "")
        {
            var camera = World.GetExistingSystemManaged<CameraUpdateSystem>().activeCamera;
            Mod.Log.Info($"Capture {shot}{suffix} centre {camera.WorldToViewportPoint(sites[shot])} left {camera.WorldToViewportPoint(GalleryPoint(shot, 0, 270))}. {tool.BuildStatus} {tool.Session.Error}");
            ScreenCapture.CaptureScreenshot(Path.Combine(pictures, shot.ToString("00") + suffix + ".png"));
        }

        private void RunGallery()
        {
            if (frame < 1000) frame = 1000;
            int tick = frame++ - 1000;
            if (tick < 80)
            {
                switch (tick)
                {
                    case 4:
                        // Keep auto-generated highway names off the asphalt.
                        World.GetExistingSystemManaged<AggregateMeshSystem>().Enabled = false;
                        World.GetExistingSystemManaged<NotificationIconRenderSystem>().Enabled = false;
                        sites[1] = PracticeGround.Level(World, roads);
                        break;
                    case 12: sites[2] = PracticeGround.Level(World, roads, sites[1]); break;
                    case 20: sites[6] = PracticeGround.Level(World, roads, sites[1], sites[2]); break;
                    case 55:
                        for (int i = 9; i >= 2; --i)
                            sites[i] = sites[i < 6 ? 2 : 6] + new float3(0, 0, 465 - (i - 2) % 4 * 310);
                        sites[2].z -= 30;
                        sites[6].z += 65;
                        var data = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
                        for (int i = 1; i <= 9; i++) sites[i].y = TerrainUtils.SampleHeight(ref data, sites[i]);
                        ReadGallery();
                        ClearComparisonSites();
                        if (Has("Anarchy")) globalAnarchy = new TestAnarchy(World);
                        tool.Command("open");
                        break;
                    case 59: tool.Command("connect"); break;
                }
                return;
            }
            const int duration = 92;
            // Keep the game paused with the same lighting and staged cars.
            // Let the camera and level of detail settle between viewpoints.
            const int viewFrames = 52, firstView = 80 + 86;
            if (tick >= firstView)
            {
                int extra = (TurbineViews.Length - 1) * viewFrames;
                if (tick < firstView + extra)
                {
                    int view = 1 + (tick - firstView) / viewFrames;
                    int phase = (tick - firstView) % viewFrames;
                    if (phase == 0) FrameGallery(1, true, view);
                    if (phase == 22 || phase == 32 || phase == 40) FrameGallery(1, false, view);
                    if (phase == 49) CaptureGallery(1, TurbineViews[view].tag);
                    return;
                }
                tick -= extra;
            }
            int shot = (tick - 80) / duration + 1, step = (tick - 80) % duration;
            if (shot > 9)
            {
                if (step == 22)
                {
                    for (int i = 1; i <= 9; ++i)
                        if (!File.Exists(Path.Combine(pictures, i.ToString("00") + ".png"))) galleryFailed = true;
                    Mod.Log.Info(galleryFailed ? "Gallery incomplete" : "PASS gallery");
                    frame = 500;
                    quitAt = UnityEngine.Time.realtimeSinceStartup + 2;
                }
                return;
            }
            try
            {
                switch (step)
                {
                    case 0:
                        quitAt = UnityEngine.Time.realtimeSinceStartup + 90;
                        FrameGallery(shot, true);
                        galleryBaseCount = roads.CalculateEntityCount();
                        tool.ShowTestPreview = false;
                        break;
                    case 3:
                        tool.Command("open");
                        break;
                    case 5:
                        tool.Command("connect");
                        break;
                    case 8:
                        if (!tool.Active) throw new Exception("Could not open Connect");
                        tool.Command("reset");
                        SetTestAnarchy(shot == 1 || shot == 6);
                        courses.Clear();
                        parallelRuns.Clear();
                        types.Clear();
                        LayoutGallery(shot);
                        tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
                        break;
                    case 19:
                        Mod.Log.Info($"Site {shot}, {courses.Count} courses. {tool.BuildStatus}");
                        if (!tool.CanBuild) CaptureGallery(shot, "-rejected");
                        Apply("Gallery " + shot);
                        break;
                    case 30:
                        if (tool.TestPlan != null || roads.CalculateEntityCount() <= galleryBaseCount)
                            throw new Exception("No roads placed.");
                        GalleryTrees(shot);
                        if (shot == 1 || shot == 5 || shot == 6)
                        {
                            tool.Command("cancel");
                            GalleryCheckForks(shot);
                            if (shot != 5) GalleryCheckGaps(shot);
                        }
                        if (shot == 7) CheckGalleryHighway();
                        break;
                    case 31: GalleryCars(shot); break;
                    case 32:
                        // Avoid the default tool highlighting a tree under the
                        // pointer while the camera frames a finished junction.
                        if (shot == 1 || shot == 5 || shot == 6)
                            World.GetExistingSystemManaged<DefaultToolSystem>().Enabled = false;
                        break;
                    case 39:
                        FrameGallery(shot, false);
                        break;
                    case 49:
                        tool.ShowTestPreview = true;
                        PreviewGallery(shot);
                        break;
                    case 53: case 66: FrameGallery(shot, false); break;
                    case 71:
                        if (shot == 7)
                        {
                            CaptureGallery(shot);
                            var contact = tool.Pending?.End?.Contact;
                            if (tool.CanBuild && (!contact.HasValue ||
                                math.distance(contact.Value, GalleryB + new float3(0,0,4)) > .025f))
                                throw new Exception("Curve missed lane 3.");
                            Apply("Curve to the new westbound lane");
                        }
                        if (shot == 9)
                        {
                            CaptureGallery(shot, "-preview");
                            Apply("Smooth lower copy");
                        }
                        break;
                    case 77:
                        if (shot == 7 || shot == 9) tool.Command("cancel");
                        break;
                    case 85:
                        CaptureGallery(shot, shot == 1 ? TurbineViews[0].tag : shot == 7 ? "-built" : "");
                        if (shot == 7)
                        {
                            CheckGalleryHighway();
                            if (!RouteProbe.Check(EntityManager, AtEnd(GalleryA, false), AtEnd(GalleryB, true),
                                out var report, "A1->B3"))
                                throw new Exception("Curve lane graph: " + report);
                            Mod.Log.Info("PASS Curve " + report);
                        }
                        if (tool.Active && (!tool.CanBuild || tool.Pending == null))
                            throw new Exception("No valid preview. " + tool.BuildStatus + " " + tool.Session.Error);
                        break;
                    case 90:
                        if (shot == 1 || shot == 5 || shot == 6)
                            World.GetExistingSystemManaged<DefaultToolSystem>().Enabled = true;
                        tool.Command("cancel");
                        break;
                }
            }
            catch (Exception error)
            {
                Mod.Log.Warn($"Gallery {shot} step {step} failed: {error}");
                galleryFailed = true;
                tool.TestPlan = null;
                tool.Command("cancel");
                frame += duration - step - 1;
            }
        }
    }
}
