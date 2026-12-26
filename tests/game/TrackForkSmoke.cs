// Each row has a divide/merge pair and two switches. Verify the
// resulting routes with the independent, live track pathfinder.
using System;
using System.Collections.Generic;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using NetGeometryData = Game.Prefabs.NetGeometryData;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private int forkFailures;
        private bool skipFork, skipMerge, entryTowardStart;
        private float3 outbound, inbound, branchEnd, mainEnd;
        private void RunTrackForks()
        {
            int step = trackStep++;
            var em = EntityManager;
            bool Tunnel(int row) => trackTypes[row].Track == TrackTypes.Subway;
            float3 P(int row, float x, float z = 0) => origin + new float3(x, Tunnel(row) ? -20 : 0, -350 + row * 100 + z);
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 180;
                var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
                var courses = new List<NetCourse>();
                var types = new List<Entity>();
                foreach (var track in tool.Highways.Entries)
                {
                    if (!track.Rail || track.Custom) continue;
                    int row = trackTypes.Count;
                    trackTypes.Add(track);
                    void Add(float x, float y)
                    {
                        types.Add(track.Prefab);
                        var course = RoadPlan.Course(NetUtils.StraightCurve(P(row, x), P(row, y)), Entity.Null, Entity.Null, 0, 1);
                        ElevationProfile.SetOffsets(ref terrain, ref course, em.GetComponentData<NetGeometryData>(track.Prefab).m_ElevationLimit);
                        courses.Add(course);
                    }
                    if (track.Back > 0) Add(-584, -484);
                    Add(0, 100);
                    Add(382, 582);
                }
                if (trackTypes.Count != 8) throw new Exception("Expected eight track prefabs");
                tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
            }
            if (step == 12) Apply("Seed track junctions");
            if (step < 24) return;
            int n = (step - 24) / 36, phase = (step - 24) % 36;
            int i = n / 4, action = n % 4;
            if (i == trackTypes.Count)
            {
                tool.Command("cancel");
                if (forkFailures > 0) throw new Exception($"{forkFailures} track junction tests failed");
                Mod.Log.Info($"PASS track fork suite, {i} types, {trackPaths} routes, LHT {left}, Anarchy {Has("Anarchy")}");
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
                return;
            }
            if (phase != 0 && phase != 14 && phase != 32) return;
            var type = trackTypes[i];
            bool both = type.Back > 0;
            if (!both && action < 2 || action == 1 && skipMerge) return;
            var title = new[] { "Divide ", "Merge ", "Branch ", "Join " }[action] + type.Name;
            var d = tool.Design;
            bool entry = action == 3;
            void Pick(float3 at, bool first, float3? hit = null)
            {
                if (!HighwayPick.TryPick(em, GradeEdge(at, first), hit ?? at, d.Mode, left, out var picked,
                    out string why, entry) || picked.First.Track != type.Track)
                    throw new Exception("Pick failed " + why);
                tool.PickNetwork(picked);
            }
            try
            {
                if (phase == 0)
                {
                    skipFork = false;
                    skipMerge = false;
                    tool.Command(action == 0 ? "divide" : action == 1 ? "merge" : "split");
                    tool.Command("reset");
                    if (tool.Underground != Tunnel(i)) tool.Command("underground");
                    if (action == 0) Pick(P(i, -484), false);
                    else if (action == 1)
                    {
                        Pick(inbound, true);
                        Pick(outbound, false);
                        // Auto prefers double track. Also exercise an
                        // explicit return to a shared two-way track.
                        if (type.Offsets.Length == 1) tool.Command("set-firstRoad:" + type.Index);
                    }
                    else
                    {
                        tool.Command(entry ? "entry" : "exit");
                        if (entry)
                        {
                            Pick(P(i, 382), true, P(i, 482, left ? -1.5f : 1.5f));
                            tool.Command("exit");
                            if (d.Entry) throw new Exception("Could not switch to Branch off");
                            tool.Command("entry");
                            tool.Command("tangentRamp");
                            if (!d.Entry || d.TangentRamp) throw new Exception("Join and Tangent controls");
                        }
                        else Pick(P(i, 100), false);
                    }
                }
                if (skipFork) return;
                if (phase == 14)
                {
                    var plan = tool.Pending;
                    if (!tool.CanBuild || plan == null)
                    {
                        TracePreview();
                        throw new Exception("Rejected " + tool.BuildStatus + " " + d.Message);
                    }
                    if (plan.BuildType.Track != type.Track || action == 1 && plan.BuildType.Prefab != type.Prefab ||
                        action != 1 && plan.SecondType.Track != type.Track) throw new Exception("Wrong track family");
                    var path = plan.Courses;
                    if (action == 0)
                    {
                        outbound = path[d.SecondPart - 1].m_Curve.d;
                        inbound = path[d.SecondPart].m_Curve.a;
                    }
                    else if (action == 1) mainEnd = path[path.Length - 1].m_Curve.d;
                    else
                    {
                        if (d.LaneAction != 0 || d.Entry != entry || plan.BuildType.Prefab != type.Prefab ||
                            d.Pick.Interior != entry) throw new Exception("Changed the main track or branch direction");
                        branchEnd = entry ? path[d.SecondPart].m_Curve.a : path[path.Length - 1].m_Curve.d;
                        entryTowardStart = entry && d.Pick.FromEnd;
                        mainEnd = entry ? P(i, 582) : path[d.SecondPart - 1].m_Curve.d;
                    }
                    Apply(title);
                }
                if (phase == 32)
                {
                    void Verify(string part, Entity a, Entity b, bool returnTrip = false)
                    {
                        var chain = RouteProbe.Chain(em, a, b, track: true);
                        for (int k = 0; k < chain.Count; k += 2)
                        {
                            if (Tunnel(i) && !PreviewGeometry.Tunnel(em, chain[k]))
                                throw new Exception("Subway rose out of its tunnel at " + k);
                            if (TrackGeometry.Kind(em, em.GetComponentData<Game.Prefabs.PrefabRef>(chain[k]).m_Prefab) != type.Track)
                                throw new Exception("Unexpected track type in " + part);
                        }
                        CheckTrackPaths(title + " " + part, chain, returnTrip);
                    }
                    var first = GradeEdge(P(i, action < 2 ? -584 : entry ? 382 : 0), true);
                    if (action == 0)
                    {
                        Verify("out", first, GradeEdge(outbound, false));
                        Verify("back", GradeEdge(inbound, true), first);
                    }
                    else
                    {
                        var last = GradeEdge(mainEnd, false);
                        if (action == 1)
                        {
                            Verify("out", GradeEdge(outbound, false), last);
                            Verify("back", last, GradeEdge(inbound, true));
                        }
                        else
                        {
                            Verify("through", first, last, both);
                            var side = GradeEdge(branchEnd, entry);
                            Verify("branch", entry ? side : first, entry ? entryTowardStart ? first : last : side);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ++forkFailures;
                skipMerge = action == 0;
                skipFork = true;
                Mod.Log.Warn($"Failed {title} at {phase} " + ex);
                tool.Command("reset");
            }
        }
    }
}
