// Temporary new map only. Check each built section with both the
// network's physical lane links and the game's own track-only pathfinder.
using System;
using System.Collections.Generic;
using Game.Net;
using Game.Pathfind;
using Game.Tools;
using Game.Simulation;
using NetGeometryData = Game.Prefabs.NetGeometryData;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using PrefabRef = Game.Prefabs.PrefabRef;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private int trackStep, trackPaths;
        private float3 copyStart, copyEnd;
        private readonly List<HighwayCatalog.Entry> trackTypes = new List<HighwayCatalog.Entry>();

        private void RunTracks()
        {
            int step = trackStep++;
            var em = EntityManager;
            float Depth(int row) => trackTypes[row].Track == TrackTypes.Subway ? -20 : 0;
            float3 P(int row, float x, float z = 0) => origin + new float3(x, Depth(row), -360 + 94 * row + z);
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 240;
                var terrain = World.GetExistingSystemManaged<TerrainSystem>().GetHeightData(true);
                var courses = new List<NetCourse>();
                var types = new List<Entity>();
                foreach (var track in tool.Highways.Entries)
                    if (track.Rail && !track.Custom) trackTypes.Add(track);
                if (trackTypes.Count != 8) throw new Exception("Expected eight track prefabs, got " + trackTypes.Count);
                for (int row = 0; row < trackTypes.Count; ++row)
                {
                    var track = trackTypes[row];
                    void Add(float3 start, float3 end, HighwayCatalog.Entry kind)
                    {
                        types.Add(kind.Prefab);
                        var course = RoadPlan.Course(NetUtils.StraightCurve(start, end), Entity.Null, Entity.Null, 0, 1);
                        ElevationProfile.SetOffsets(ref terrain, ref course, em.GetComponentData<NetGeometryData>(kind.Prefab).m_ElevationLimit);
                        courses.Add(course);
                    }
                    Add(P(row, -500), P(row, -400), track);
                    Add(P(row, -160, 14), P(row, -60, 14), track);
                    var other = OtherTwoWay(track);
                    if (other == null) continue;
                    Add(P(row, 380), P(row, 435), track);
                    Add(P(row, 555), P(row, 610), other);
                }
                tool.TestPlan = new RoadPlan(types[0], courses.ToArray(), types: types.ToArray());
            }
            if (step == 12) Apply("Seed open track ends");
            if (step < 24) return;
            int n = (step - 24) / 36, phase = (step - 24) % 36;
            int i = n / 7, action = n % 7;
            if (i == trackTypes.Count)
            {
                tool.Command("cancel");
                Mod.Log.Info($"PASS track suite, {i} track types, {trackPaths} paths, LHT {left}, Anarchy {Has("Anarchy")}");
                frame = 500;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 3;
                return;
            }
            if (phase != 0 && phase != 14 && phase != 32 && !(action == 5 && (phase == 4 || phase == 9))) return;
            var type = trackTypes[i];
            if (action == 6)
            {
                CheckTrackChoice(phase, type, P(i, 380), P(i, 610), -Depth(i));
                return;
            }
            string title = new[] { "Connect", "Draw", "Move", "Smooth", "Parallel", "Slope" }[action] + " " + type.Name;
            var surface = new float3(0, -Depth(i), 0);
            var start = P(i, -500);
            var a = P(i, -400);
            var b = P(i, -160, 14);
            var c = P(i, -60, 14);
            var d = P(i, 330);
            void Pick(float3 at, bool first)
            {
                if (!HighwayPick.TryPick(em, GradeEdge(at, first), at, tool.Design.Mode, left,
                    out var picked, out string why) || picked.First.Track != type.Track)
                    throw new Exception(title + " " + why);
                tool.PickNetwork(picked);
            }
            if (phase == 0)
            {
                if (action == 0)
                {
                    tool.Command("connect");
                    tool.Command("reset");
                    if (tool.Underground != (Depth(i) < 0)) tool.Command("underground");
                    var edge = GradeEdge(a, false);
                    if (!HighwayLanes.TryPick(em, edge, a, out var from, out var why, true, left) ||
                        !HighwayLanes.TryPick(em, GradeEdge(b, true), b, out var to, out why, false, left))
                        throw new Exception(title + " pick " + why);
                    if (type.Back == 0 && HighwayLanes.TryPick(em, edge, a, out _, out _, false, left))
                        throw new Exception(title + " accepted the wrong end");
                    if (!HighwayLanes.TryPick(em, edge, a - new float3(50, 0, 0), out var branch, out _, true, left) ||
                        !branch.Along || branch.Track != type.Track || branch.Opposite != type.Back)
                        throw new Exception(title + " missed a mid-track pick or changed its directions");
                    tool.Session.Pick(from);
                    int next = trackTypes.FindIndex(t => t.Track != type.Track);
                    var other = P(next, -500);
                    if (!HighwayLanes.TryPick(em, GradeEdge(other, true), other, out var wrong, out _, false, left))
                        throw new Exception("Missing mixed pair fixture");
                    tool.Session.Pick(wrong);
                    if (tool.Session.B != null) throw new Exception(title + " accepted a different track family");
                    int incompatible = trackTypes.FindIndex(t => t.Track == type.Track && t.Back != type.Back);
                    var badEnd = P(incompatible, -500);
                    if (!HighwayLanes.TryPick(em, GradeEdge(badEnd, true), badEnd, out var mismatch, out _, false, left))
                        throw new Exception("Missing one-way/two-way fixture");
                    if (tool.Session.Candidate(mismatch).B != null || tool.TryNearContact(badEnd, false, out _))
                        throw new Exception(title + " suggested a one-way/two-way mismatch");
                    tool.Session.Pick(mismatch);
                    if (tool.Session.B != null || tool.Session.A != from || !tool.Session.Error.Contains("way"))
                        throw new Exception(title + " failed to keep A after a mismatched pick");
                    tool.Session.Pick(to);
                    if (tool.Connector != type) throw new Exception(title + " wrong automatic match");
                    var arrows = new PreviewArrows(tool.Connector);
                    bool shared = type.Back > 0 && type.Offsets.Length == 1;
                    if (arrows.Both != (type.Back > 0) || arrows.Reverse ||
                        shared && (arrows.Stagger == 0 || arrows.Outward != arrows.Return) ||
                        type.Back > 0 && !shared && Math.Abs(arrows.Outward - arrows.Return) < 1)
                        throw new Exception(title + " incorrect track direction markers");
                    Mod.Log.Info($"PASS {title} arrows both {arrows.Both}, shared {shared}, stagger {arrows.Stagger:F1} m");
                }
                else if (action == 1)
                {
                    tool.Command("draw");
                    tool.Command("set-drawRoad:0");
                    var aim = c + surface + new float3(3, 0, 0);
                    if (Depth(i) < 0)
                    {
                        if (tool.TryDrawEnd(Entity.Null, aim, out _)) throw new Exception("Surface grabbed buried track");
                        tool.Command("set-drawRoad:" + type.Index);
                        tool.Command("set-height:-20");
                        if (!tool.Underground) throw new Exception("Subway depth did not enable tunnel view");
                    }
                    if (!tool.TryDrawEnd(Entity.Null, aim, out var snap) || !snap.Attached)
                        throw new Exception(title + " missed open end");
                    tool.PlaceDrawPoint(snap);
                    if (tool.DrawRoad != type) throw new Exception(title + " did not match the track");
                    tool.Command("set-drawRoad:" + type.Index);
                    tool.PlaceDrawPoint(new DrawPoint(P(i, 120, 10) + surface));
                    tool.PlaceDrawPoint(new DrawPoint(d + surface));
                    tool.Command("finish");
                }
                else
                {
                    tool.Command(action == 2 ? "move" : action == 3 ? "smooth" : action == 4 ? "parallel" : "slope");
                    if (tool.Underground != (Depth(i) < 0)) tool.Command("underground");
                    if (action == 2)
                    {
                        // Leave both terminal locations in place for the later tools.
                        tool.Command("set-reach:210");
                        Pick(c, false);
                        tool.PlaceNetwork(c + new float3(0, 0, 7));
                    }
                    else
                    {
                        Pick(start, true);
                        Pick(d, false);
                        if (action == 4)
                        {
                            tool.Command("copySame");
                            tool.Command("right");
                            tool.Command("set-gap:9");
                        }
                    }
                }
            }
            if (phase == 4)
            {
                tool.TestLimits = true;
                tool.Command("slope-crest");
                tool.Command("set-rise:9");
            }
            if (phase == 9)
            {
                if (!tool.ExceedsGrade || tool.CanBuild || !tool.BuildStatus.StartsWith("Rail reaches"))
                    throw new Exception(title + " missed the rail grade limit " + tool.BuildStatus);
                tool.Command("set-rise:1.5");
            }
            if (phase == 14)
            {
                if (!tool.CanBuild) Mod.Log.Warn(title + " " + tool.Session.Error + " " + tool.Draft.Message);
                if (tool.CanBuild && action < 2 && tool.Pending?.BuildType != type) throw new Exception(title + " preview changed track");
                if (action == 1 && tool.CanBuild)
                {
                    // Test the same fitted path with the wrong traffic pattern.
                    var mismatch = trackTypes.Find(t => t.Track == type.Track && t.Back != type.Back);
                    var tip = DrawPlan.Prepare(em, World.GetExistingSystemManaged<TerrainSystem>(), tool.Draft,
                        mismatch, out var invalid);
                    if (invalid != null || !tip.Contains(type.Back == 0 ? "one-way" : "two-way"))
                        throw new Exception(title + " missed a mismatched snapped track " + tip);
                }
                if (action == 4 && tool.CanBuild)
                {
                    var courses = tool.Pending.Courses;
                    copyStart = courses[0].m_Curve.a;
                    copyEnd = courses[courses.Length - 1].m_Curve.d;
                }
                Apply(title);
            }
            if (phase == 32)
            {
                tool.TestLimits = false;
                if (action == 2) GradeEdge(c + new float3(0, 0, 7), false);
                CheckTrackRun(title, type, GradeEdge(action == 4 ? copyStart : start, true),
                    GradeEdge(action == 0 ? c : action == 4 ? copyEnd : d, false));
            }
        }

        private HighwayCatalog.Entry OtherTwoWay(HighwayCatalog.Entry type) =>
            trackTypes.Find(t => type.Back == 1 && t.Track == type.Track && t.Back == 1 &&
                t.Offsets.Length != type.Offsets.Length);

        // There are two kinds of two-way train and subway track. They can
        // carry the same trips even though their physical lane counts differ.
        // On other rows, start a new track without an existing end to match.
        private void CheckTrackChoice(int phase, HighwayCatalog.Entry type, float3 start, float3 end, float depth)
        {
            var em = EntityManager;
            var other = OtherTwoWay(type);
            bool reverse = other == null && type.Back == 0;
            bool connect = other != null && type.Offsets.Length > 1;
            string title = (connect ? "Connect to shared " : other != null ? "Draw to double " :
                reverse ? "Draw reversed " : "Draw new ") + type.Name;
            if (phase == 0)
            {
                var a = start + new float3(55, 0, 0);
                var b = end - new float3(55, 0, 0);
                if (connect)
                {
                    tool.Command("connect");
                    if (tool.Underground != (depth > 0)) tool.Command("underground");
                    if (!HighwayLanes.TryPick(em, GradeEdge(a, false), a, out var from, out _, true, left) ||
                        !HighwayLanes.TryPick(em, GradeEdge(b, true), b, out var to, out _, false, left))
                        throw new Exception(title + " missed an end");
                    tool.Session.Pick(from);
                    tool.Session.Pick(to);
                    if (tool.Connector != type) throw new Exception(title + " failed to match A");
                    tool.Command("road-" + other.Index);
                    if (tool.Connector != other) throw new Exception(title + " rejected a manual override");
                    tool.Command("road-0");
                    if (tool.Connector != type) throw new Exception(title + " failed to restore Auto");
                }
                else
                {
                    tool.Command("draw");
                    tool.Command("set-drawRoad:" + type.Index);
                    if (depth > 0) tool.Command("set-height:-20");
                    var surface = new float3(0, depth, 0);
                    if (other != null)
                    {
                        if (!tool.TryDrawEnd(Entity.Null, a + surface, out var first) ||
                            !tool.TryDrawEnd(Entity.Null, b + surface, out var last))
                            throw new Exception(title + " missed a snap");
                        tool.PlaceDrawPoint(first);
                        tool.Command("set-drawRoad:0");
                        tool.PlaceDrawPoint(last);
                        if (!tool.Draft.Review || tool.DrawRoad != type) throw new Exception(title + " wrong automatic type");
                    }
                    else
                    {
                        tool.PlaceDrawPoint(new DrawPoint(start + surface));
                        tool.PlaceDrawPoint(new DrawPoint((start + end) * .5f + surface + new float3(0, 0, 10)));
                        tool.PlaceDrawPoint(new DrawPoint(end + surface));
                        if (reverse) tool.Command("reverse");
                        tool.Command("finish");
                    }
                }
            }
            if (phase == 14)
            {
                if (!tool.CanBuild || tool.Pending.BuildType.Prefab != type.Prefab)
                    throw new Exception(title + " " + tool.BuildStatus);
                Apply(title);
            }
            if (phase == 32)
                CheckTrackRun(title, type, GradeEdge(reverse ? end : start, true),
                    GradeEdge(reverse ? start : end, false), other);
        }

        private void CheckTrackRun(string title, HighwayCatalog.Entry type, Entity first, Entity last,
            HighwayCatalog.Entry lastType = null)
        {
            var em = EntityManager;
            var chain = RouteProbe.Chain(em, first, last, track: true);
            for (int j = 0; j < chain.Count; j += 2)
            {
                var expected = j == chain.Count - 1 && lastType != null ? lastType : type;
                if (em.GetComponentData<PrefabRef>(chain[j]).m_Prefab != expected.Prefab ||
                    type.Track == TrackTypes.Subway && !PreviewGeometry.Tunnel(em, chain[j]) ||
                    j > 0 && !TrackGeometry.Through(em, chain[j - 2], chain[j - 1], chain[j]))
                    throw new Exception(title + " broken track at " + j);
            }
            CheckTrackPaths(title, chain, type.Back != 0);
        }

        private void CheckTrackPaths(string title, List<Entity> chain, bool reverse)
        {
            var em = EntityManager;
            var graph = World.GetExistingSystemManaged<PathfindQueueSystem>().GetDataContainer(out var writer);
            writer.Complete();
            for (int k = 0; k < (reverse ? 2 : 1); ++k)
            {
                var start = chain[0];
                var end = chain[chain.Count - 1];
                bool enter = em.GetComponentData<Edge>(start).m_End == chain[1];
                bool leave = em.GetComponentData<Edge>(end).m_Start == chain[chain.Count - 2];
                string report = "missing terminal track lane";
                if (!graph.IsCreated || !PathProbe.TrackTarget(em, graph, start, enter, true, out var a) ||
                    !PathProbe.TrackTarget(em, graph, end, leave, false, out var b) ||
                    !PathProbe.Query(em, graph, a, b, chain, out report, request: PathProbe.TrackSearch()))
                    throw new Exception($"{title} direction {k} {report}");
                ++trackPaths;
                Mod.Log.Info($"PASS {title} direction {k}, {report}");
                chain.Reverse();
            }
        }
    }
}
