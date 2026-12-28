// Smoke only. Start-Smoke.ps1 -Development -Junctions Spacing compares
// intermediate node distances. Boundary checks the individual degrees
// around each transition for both directions of the grade mismatch.
using System;
using System.Collections.Generic;
using System.IO;
using Colossal.Mathematics;
using Game.Net;
using Game.Rendering;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Curve = Game.Net.Curve;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private readonly List<(string name, float3 centre, float span, int first)> junctionShots =
            new List<(string, float3, float, int)>();

        private void AddJunctionArm(Entity prefab, Bezier4x3 curve, float3? logical = null)
        {
            if (Has("Deck")) GalleryAdd(prefab, curve);
            else
            {
                types.Add(prefab);
                courses.Add(RoadPlan.Course(curve, Entity.Null, Entity.Null, 0, 1));
            }
            var course = courses[courses.Count - 1];
            if (logical.HasValue) course.m_StartPosition.m_Position = logical.Value;
            RoadPlan.PreserveJunctions(ref course);
            courses[courses.Count - 1] = course;
        }

        // Bracket the transitions from the broad sweep at one-degree intervals.
        // Repeat those cases while grading the through road instead of the ramp.
        private static IEnumerable<(int angle, int length, string grade)> SpacingCases(bool narrow)
        {
            if (!Has("Boundary"))
            {
                foreach (int angle in new[] { 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 25, 30, 35, 45, 60, 90 })
                foreach (int length in new[] { 40, 60, 80 })
                    yield return (angle, length, "ramp");
                yield break;
            }
            var ranges = narrow ? new[] { (40, 16, 18), (60, 11, 12), (80, 8, 9) }
                                : new[] { (40, 25, 30), (60, 16, 21), (80, 12, 16) };
            foreach (var (length, first, last) in ranges)
            for (int angle = first; angle <= last; ++angle)
            foreach (var grade in new[] { "ramp", "road", "both" })
                yield return (angle, length, grade);
        }

        // Keep both endpoints fixed in plan. Measure the first node distance
        // horizontally so a change of grade cannot move the split laterally.
        private void LayoutSpacing(HighwayCatalog.Entry main, HighwayCatalog.Entry branch, float3 centre)
        {
            int slot = 0;
            centre.y += 24;
            foreach (var (angle, length, grade) in SpacingCases(main.Width == 12))
            {
                var j = centre + new float3(-480 + 220 * (slot / 12), 0,
                    500 - slot % 12 * (angle >= 60 ? 145 : 90));
                slot++;
                math.sincos(math.radians((float)angle), out float sin, out float cos);
                float through = grade == "ramp" ? 0 : .25f;
                float ramp = grade == "road" ? 0 : grade == "both" ? through * cos : .25f;
                float3 Main(float x) => j + new float3(x, through * x, 0);
                float3 Side(float d) => j + d * new float3(cos, ramp, -sin);
                float xCentre = math.min(31, (main.Width * .5f * cos + branch.Width * .5f) / sin * .5f);
                var focus = j + new float3(xCentre, xCentre * (through + ramp) * .5f, -main.Width * .5f);
                string suffix = Has("Boundary") ? "-" + grade : "";
                junctionShots.Add(($"{main.Width:00}-{angle:00}-{length}{suffix}", focus, 80, courses.Count));
                AddJunctionArm(main.Prefab, NetUtils.StraightCurve(Main(-64), j));
                AddJunctionArm(main.Prefab, NetUtils.StraightCurve(j, Main(80)));
                AddJunctionArm(branch.Prefab, NetUtils.StraightCurve(j, Side(length)));
                AddJunctionArm(branch.Prefab, NetUtils.StraightCurve(Side(length), Side(100)));
                AddJunctionArm(main.Prefab, NetUtils.StraightCurve(Main(80), Main(100)));
            }
        }

        private void LayoutJunctions()
        {
            bool steep = Has("Steep");
            bool deck = Has("Deck");
            var degrees = steep ? new[] { 0, 5, 6, 8, 10, 12, 15, 20, 25, 30, 45, 60, 90 }
                                : new[] { 5, 10, 15, 20, 25, 30, 35, 40, 45, 60, 90 };
            var variants = steep ? new[] { "up", "down", "main" } : new[] { "flat", "grade", "match" };
            var branch = tool.Highways.Stock(1);

            for (int site = 1; site <= 2; ++site)
            {
                var main = tool.Highways.Stock(site == 1 ? 2 : 5);
                float lane = (float)ParallelFork.ConnectorOffset(ParallelFork.OutsideLane(main.DrivingOffsets, true),
                    branch.DrivingOffsets, true);
                var padCentre = PracticeGround.Check(World, sites[site]);
                if (Has("Spacing"))
                {
                    LayoutSpacing(main, branch, padCentre);
                    continue;
                }
                // A 25% descent on the longest arm still finishes above ground.
                if (deck) padCentre.y += 56;
                for (int row = 0; row < degrees.Length; ++row)
                {
                    int angle = degrees[row];
                    math.sincos(math.radians((float)angle), out float sin, out float cos);
                    // Leave enough road past the end of the shared pavement.
                    bool taper = steep && angle <= 5;
                    float offset = steep && angle <= 6 ? lane : 0;
                    float run = taper ? 96 : math.max(steep ? 54 : 64, (20 - offset) / sin);
                    float overlap = taper ? 40 : ((main.Width * .5f - offset) * cos + branch.Width * .5f) / sin;
                    for (int variant = 0; variant < variants.Length; ++variant)
                    {
                        var j = padCentre + new float3(-424 + variant * 330, 0, steep ? 500 - row * 80 : 465 - row * 88);
                        float grade = steep ? (variant == 2 ? .25f : 0) : (variant == 0 ? 0 : .06f);
                        float slope = steep ? (variant == 0 ? .25f : variant == 1 ? -.25f : 0)
                                            : (variant == 2 ? grade * cos : 0);
                        float3 Axis(float x) => j + new float3(x, grade * x, 0);
                        string name = $"{main.Width:00}-{angle:00}-{variants[variant]}";
                        var centre = steep ? j + new float3(overlap * .48f, (grade + slope) * overlap * .23f,
                            -main.Width * .5f) : Axis(overlap * .5f) + new float3(0, 0, -4);
                        junctionShots.Add((name, centre, steep ? math.max(deck ? 86 : 50, overlap + 32) :
                            math.max(main.Width * 2 + 34, overlap + 55), courses.Count));
                        AddJunctionArm(main.Prefab, NetUtils.StraightCurve(Axis(-64), j));
                        AddJunctionArm(main.Prefab, NetUtils.StraightCurve(j, Axis(run)));
                        if (!taper)
                        {
                            var start = j - new float3(0, 0, offset);
                            AddJunctionArm(branch.Prefab, NetUtils.StraightCurve(start, start + run * new float3(cos, slope, -sin)), j);
                            continue;
                        }
                        // Keep Ramp's horizontal shape, deliberately remove the level
                        // landing, and stress the full taper from the first handle.
                        var origin = ForkSolver.Offset(new LanePose(j.x, -j.z, j.y, 1, 0), offset);
                        double far = ParallelFork.BranchOffset(main.Width, main.Width, branch.Width, 9, true);
                        if (!ParallelFork.TryCreate(origin, far - offset, 72, 24, 0, null, out var fork, angle, angle != 0))
                            throw new Exception("Could not fit test ramp");
                        for (int i = 0; i < fork.Segments.Count; ++i)
                        {
                            var c = RoadPlan.Cubic(fork.Segments[i], false);
                            float3 Height(float3 p) => new float3(p.x, j.y + slope * (p.x - j.x), p.z);
                            AddJunctionArm(branch.Prefab, new Bezier4x3(Height(c.a), Height(c.b), Height(c.c), Height(c.d)),
                                i == 0 ? j : (float3?)null);
                        }
                    }
                }
            }
            tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
        }

        // Cities can subdivide even a short arm at the transition to a
        // bridge or tunnel. Check positions on the original alignment,
        // including the curved taper, from one end to the other.
        private Entity CheckArm(int index, Entity junction = default)
        {
            var em = EntityManager;
            var line = courses[index].m_Curve;
            var id = GradeEdge(line.d, false);
            var last = id;
            var end = line.d;
            for (int piece = 0; piece < 32; ++piece)
            {
                var curve = em.GetComponentData<Curve>(id).m_Bezier;
                if (math.distance(end, curve.d) > .05f || math.dot(line.d - line.a, curve.d - curve.a) <= 0)
                    throw new Exception($"Course {index} broken at {end}");
                for (int i = 0; i <= 8; ++i)
                {
                    var p = MathUtils.Position(curve, i / 8f);
                    MathUtils.Distance(line.xz, p.xz, out float t);
                    if (math.distance(p, MathUtils.Position(line, t)) > .05f)
                        throw new Exception($"Course {index} moved off grade at {p}");
                }
                var start = em.GetComponentData<Edge>(id).m_Start;
                if (math.distance(curve.a, line.a) < .05f)
                {
                    if (junction == Entity.Null) return last;
                    if (start == junction) return id;
                    break;
                }
                if (HighwaySection.Degree(em, start) != 2) break;
                end = curve.a;
                foreach (var link in em.GetBuffer<ConnectedEdge>(start, true))
                    if (link.m_Edge != id) { id = link.m_Edge; break; }
            }
            throw new Exception($"Course {index} did not reach junction {junction}");
        }

        private void CheckJunctions()
        {
            var em = EntityManager;
            foreach (var shot in junctionShots)
            try
            {
                var node = em.GetComponentData<Edge>(CheckArm(shot.first)).m_End;
                if (HighwaySection.Degree(em, node) != 3) throw new Exception("Missing three-way junction");
                var main = CheckArm(shot.first + 1, node);
                var branch = CheckArm(shot.first + 2, node);
                var mainCut = em.GetComponentData<EdgeGeometry>(main).m_Start.m_Right.a;
                var sideCut = em.GetComponentData<EdgeGeometry>(branch).m_Start.m_Left.a;
                float len = em.GetComponentData<Curve>(branch).m_Length;
                if (Has("Spacing") && (math.abs(len - courses[shot.first + 2].m_Length) > .05f ||
                    math.abs(em.GetComponentData<Curve>(main).m_Length - courses[shot.first + 1].m_Length) > .05f))
                    throw new Exception("Unexpected intermediate node");
                Mod.Log.Info($"Fork {shot.name} main cut {mainCut} branch cut {sideCut} first section {len:F2} m");
            }
            catch (Exception error)
            {
                galleryFailed = true;
                Mod.Log.Warn($"Excluded fork {shot.name}: {error.Message}");
            }
        }

        private void RunJunctions()
        {
            if (frame < 1000) frame = 1000;
            int tick = frame++ - 1000;
            switch (tick)
            {
                case 4:
                    World.GetExistingSystemManaged<AggregateMeshSystem>().Enabled = false;
                    World.GetExistingSystemManaged<NotificationIconRenderSystem>().Enabled = false;
                    sites[1] = PracticeGround.Level(World, roads);
                    break;
                case 12: sites[2] = PracticeGround.Level(World, roads, sites[1]); break;
                case 55:
                    pictures = Directory.CreateDirectory(Path.Combine(PictureFolder(), "Junctions")).FullName;
                    if (Has("Anarchy")) globalAnarchy = new TestAnarchy(World);
                    tool.ShowTestPreview = false;
                    tool.Command("open");
                    break;
                case 59: tool.Command("connect"); break;
                case 70:
                    SetTestAnarchy(true);
                    LayoutJunctions();
                    break;
                case 90: Apply("Stock grade comparisons"); break;
                case 116:
                    tool.Command("cancel");
                    CheckJunctions();
                    break;
                case 120: World.GetExistingSystemManaged<DefaultToolSystem>().Enabled = false; break;
            }
            if (tick < 125) return;
            const int duration = 38;
            int index = (tick - 125) / duration, step = (tick - 125) % duration;
            if (index >= junctionShots.Count)
            {
                if (step != 22) return;
                foreach (var item in junctionShots)
                    if (!File.Exists(Path.Combine(pictures, item.name + ".png")))
                        throw new Exception("Missing capture " + item.name);
                if (galleryFailed) throw new Exception("Junction geometry changed. Check excluded forks.");
                Mod.Log.Info("PASS junction captures");
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 2;
                return;
            }
            var shot = junctionShots[index];
            if (step == 0) quitAt = UnityEngine.Time.realtimeSinceStartup + 90;
            if (step == 0 || step == 15 || step == 23 || step == 30)
                FramePicture(shot.centre, Has("Deck") ? new float2(-28, 43) :
                    Has("Steep") ? new float2(-48, 28) : new float2(0, 88), shot.span, step == 0);
            if (step != 36) return;
            var camera = World.GetExistingSystemManaged<CameraUpdateSystem>().activeCamera;
            var centre = camera.WorldToViewportPoint(shot.centre);
            if (math.abs(centre.x - .5f) > .12f || math.abs(centre.y - .5f) > .12f || centre.z <= 0)
                throw new Exception($"Missed framing for {shot.name} at {centre}");
            var pixel = camera.WorldToScreenPoint(shot.centre + new float3(1, 0, 0)).x -
                        camera.WorldToScreenPoint(shot.centre).x;
            Mod.Log.Info($"Capture {shot.name} at {centre}, {pixel:F1} pixels/m.");
            ScreenCapture.CaptureScreenshot(Path.Combine(pictures, shot.name + ".png"));
        }
    }
}
