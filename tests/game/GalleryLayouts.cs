// Build the reference roads as native courses. For the tool shots only the
// existing roads are staged here. Noodle solves the rest in PreviewGallery.
using System;
using Colossal.Mathematics;
using Game.Net;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private void LayoutGallery(int shot)
        {
            float3 P(float x, float y, float h = 0) => GalleryPoint(shot, x, y, h);
            void Line(int lanes, float3 a, float3 b) => GalleryAdd(lanes, NetUtils.StraightCurve(a, b));
            void Follow(int path, int lanes, float height, params int[] samples)
            {
                var points = GalleryPath(shot, path);
                float3 At(int i) => points[i] + new float3(0, height, 0);
                float3 Direction(int i) => math.normalize(At(math.min(i+2, points.Length-1)) - At(math.max(i-2, 0)));
                for (int j = 1; j < samples.Length; j++)
                {
                    int first = samples[j-1], last = samples[j];
                    var a = At(first);
                    var d = At(last);
                    float handle = math.distance(a, d) / 3;
                    var tangent = shot == 4 && last == 313 ? new float3(1, 0, 0) : Direction(last);
                    GalleryAdd(lanes, new Bezier4x3(a, a + Direction(first)*handle, d - tangent*handle, d));
                }
            }
            switch (shot)
            {
                case 1:
                    Turbine.Fit(P(480, 270), tool.Highways, (lanes, curve, start, end) =>
                    {
                        GalleryAdd(lanes, curve);
                        var c = courses[courses.Count - 1];
                        RoadPlan.SetJunctions(ref c, start, end);
                        courses[courses.Count - 1] = c;
                    }, parallelRuns.Add);
                    break;
                case 2:
                    Line(2, P(-165,429), GalleryPath(2,0)[0]);
                    Follow(0, 2, 0, 0, 45, 80, 115, 152, 194);
                    break;
                case 3:
                    for (int i = 0; i < 2; i++)
                    {
                        var axis = GalleryPath(3, i);
                        float3 dir = math.normalize(axis[1] - axis[0]);
                        var at = GalleryPath(3,2)[i == 0 ? 0 : 246];
                        Line(2, at - dir * 78, at + dir * 78);
                        Line(2, at - dir * 260, at - dir * 78);
                        Line(2, at + dir * 78, at + dir * 260);
                        if (i == 0) Line(2, at + dir * 260, at + dir * 410);
                        else Line(2, at - dir * 410, at - dir * 260);
                    }
                    break;
                case 4:
                    var parent = GalleryPath(4,0);
                    Line(2, parent[0] - 94 * math.normalize(parent[1] - parent[0]), parent[0]);
                    Follow(0, 2, 0, 0, 51, 97, 146, 196, 245, 313);
                    Line(2, parent[313], parent[422]);
                    Line(2, parent[422], parent[527]);
                    break;
                case 5: GalleryDivide(); break;
                case 6: GalleryRamps(); break;
                case 7: GalleryLoop(); break;
                case 8:
                    Line(2, P(-175,342), GalleryPath(8,1)[0]);
                    Follow(1, 2, 0, 0, 40, 80, 120, 154, 185, 218, 260);
                    break;
                case 9:
                    // Two identical strings of sharp corners at the same
                    // scale. Only the lower one receives the Smooth edit.
                    var rough = GalleryPath(9,0);
                    foreach (int sign in new[] { -1, 1 })
                    {
                        var shift = new float3(0, 0, 133 * sign * MetresPerPixel[9]);
                        int[] knots = { 0, 32, 50, 60, 72, 83, 95, 120, 133, 147, 160, 173, 183, 197, 204, 213, 232, 258 };
                        for (int i = 1; i < knots.Length; i++)
                            Line(2, rough[knots[i-1]] + shift, rough[knots[i]] + shift);
                    }
                    break;
            }
        }

        private void PreviewGallery(int shot)
        {
            void Pick(float3 point, bool start)
            {
                if (!HighwayPick.TryPick(EntityManager, AtEnd(point, start), point, tool.Design.Mode, left,
                    out var picked, out var message)) throw new Exception(message);
                tool.PickNetwork(picked);
            }
            void Connect(float3 point, int lane)
            {
                Entity chosen = Entity.Null;
                float least = 8;
                using (var list = roads.ToEntityArray(Allocator.Temp))
                foreach (var id in list)
                {
                    var curve = EntityManager.GetComponentData<Curve>(id).m_Bezier;
                    float distance = MathUtils.Distance(curve.xz, point.xz, out _);
                    if (distance >= least) continue;
                    chosen = id;
                    least = distance;
                }
                if (!HighwayLanes.TryPick(EntityManager, chosen, point, out var road, out var message))
                    throw new Exception(message);
                bool first = tool.Session.A == null;
                tool.Session.Pick(road);
                tool.Command((first ? "set-a:" : "set-b:") + lane);
            }
            switch (shot)
            {
                case 2:
                    tool.Command("draw");
                    tool.Command("set-drawRoad:" + tool.Highways.Standard[1]);
                    var end = GalleryPath(2,0)[194];
                    if (!tool.TryDrawEnd(AtEnd(end, false), end, out var start)) throw new Exception("No Draw snap");
                    tool.PlaceDrawPoint(start);
                    foreach (int j in new[] { 51, 87, 125, 166, 202, 260 })
                        tool.PlaceDrawPoint(new DrawPoint(GalleryPath(2,1)[j]));
                    tool.Command("finish");
                    break;
                case 3:
                    tool.Command("road-" + tool.Highways.Standard[0]);
                    tool.Command("curve");
                    Connect(GalleryPath(3,2)[0], 1);
                    Connect(GalleryPath(3,2)[246], 2);
                    tool.Command("keep");
                    break;
                case 4:
                    tool.Command("parallel");
                    Pick(GalleryPath(4,0)[0], true);
                    Pick(GalleryPath(4,0)[527], false);
                    tool.Command("right");
                    tool.Command("set-gap:36");
                    break;
                case 7: DrawGalleryLoop(); break;
                case 8:
                    tool.Command("move");
                    Pick(GalleryPath(8,1)[120], false);
                    tool.Command("set-stiffness:60");
                    tool.Command("set-reach:145");
                    tool.PlaceNetwork(GalleryPath(8,0)[120]);
                    break;
                case 9:
                    tool.Command("smooth");
                    var shift = new float3(0, 0, -133 * MetresPerPixel[9]);
                    Pick(GalleryPath(9,0)[0] + shift, true);
                    Pick(GalleryPath(9,0)[258] + shift, false);
                    tool.Command("set-smoothing:115");
                    break;
            }
        }
    }
}
