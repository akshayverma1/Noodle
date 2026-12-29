// Exercises use the same command, placement, drag and snap paths as the UI.
using System;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        // Leave room for the large auto-sized loop built earlier. Its deck used to
        // intersect the snapped and two-way drawings when Anarchy was unavailable.
        private float3 DrawSite(float x, float z) => Site(x - 180, z);

        private void DrawExample(int index)
        {
            tool.Command("draw");
            void Set(HighwayCatalog.Entry road)
            {
                if (road == null) throw new Exception("Missing road type for Draw");
                tool.Command("set-drawRoad:" + road.Index);
            }
            void P(float x, float z) => tool.PlaceDrawPoint(new DrawPoint(DrawSite(x, z)));
            void Snap(float x, float z, int side)
            {
                var at = DrawSite(x, z);
                if (!tool.TryDrawEnd(Entity.Null, at + new float3(side * 6, 0, 2), out var p) ||
                    math.distance(p.At, at) > .01f || !p.Attached) throw new Exception("Missed open end from grass");
                tool.PlaceDrawPoint(p);
            }
            switch (index)
            {
                case 14:
                    Set(tool.Highways.Stock(2));
                    P(-215, 310); P(-100, 353); P(15, 338); P(130, 295);
                    tool.Command("back");
                    if (!tool.Draft.Review || tool.Draft.Count != 4) throw new Exception("First Back should pause Draw");
                    tool.Command("back");
                    if (tool.Draft.Review || tool.Draft.Count != 3) throw new Exception("Second Back should remove one point");
                    P(130, 295);
                    tool.Command("set-grade:2.13");
                    tool.Command("grade+");
                    if (tool.Draft.Grade != 2.5) throw new Exception("Draw grade step");
                    tool.Command("set-rise:1.2");
                    break;
                case 15:
                    tool.Command("set-drawRoad:0");
                    Snap(-195, 416, 1); P(-95, 426); P(0, 460); Snap(100, 470, -1);
                    if (!tool.Draft.Review || tool.DrawRoad != tool.Highways.Stock(2))
                        throw new Exception("The second snapped end did not finish the draft or match the road");
                    return;
                case 16:
                    Set(tool.Highways.Stock(1));
                    P(-360, 532); P(-106, 532);
                    tool.Command("reverse");
                    break;
                case 17:
                    HighwayCatalog.Entry symmetric = null;
                    foreach (var entry in tool.Highways.Entries)
                        if (entry.Lanes == entry.Back && !entry.Custom)
                        {
                            symmetric = entry;
                            if (entry.Highway && entry.Lanes == 2) break;
                        }
                    Set(symmetric);
                    P(-53, 550); P(65, 524); P(190, 522);
                    break;
                case 18:
                    Set(CustomRoad() ?? CityRoad(1));
                    Mod.Log.Info($"Draw road {tool.DrawRoad.Name}, custom {tool.DrawRoad.Custom}");
                    P(-235, 615); P(-98, 640); P(50, 623);
                    break;
            }
            tool.Command("finish");
        }

        private void CheckDraft(int index, int step)
        {
            if (index == 14)
            {
                if (step == 16)
                {
                    if (!tool.CanBuild || !tool.Draft.Review) { TracePreview(); throw new Exception("Initial Draw fit"); }
                    tool.Command("extend");
                }
                if (step == 24)
                {
                    if (!tool.CanBuild || tool.Pending?.Drawing == null || tool.Draft.Count != 4 || tool.Draft.Review)
                        throw new Exception("Extend lost the validated draft");
                    tool.MoveDrawPoint(1, new DrawPoint(DrawSite(-105, 345)));
                    tool.Command("g3");
                    tool.Command("finish");
                }
            }
            if (step != 44) return;
            var path = tool.Draft.Path;
            if (!tool.CanBuild) TracePreview();
            if (!tool.Draft.Review || tool.Pending?.Drawing == null || path == null ||
                (index == 14 && (!path.Eased || math.abs(path.At(path.Length).Z - path.At(0).Z - 1.2) > .001 ||
                    math.distance(tool.Draft.Position(1).xz, DrawSite(-105, 345).xz) > .001)) ||
                index == 16 && !tool.Draft.Reverse)
                throw new Exception("Draw did not retain the reviewed curve: " + tool.BuildStatus + " " + tool.Draft.Message);
            Mod.Log.Info($"Draw review {tool.Draft.Count} points, {path.Length:F2} m, " +
                $"grade {tool.Draft.Grade:F3}%, reverse {tool.Draft.Reverse}, snapped {tool.Draft.First.Attached}/{tool.Draft.Last.Attached}");
        }

        private void VerifyDraw(int index, Exercise test)
        {
            var plan = test.Plan;
            var courses = plan.Courses;
            var first = AtEnd(courses[0].m_Curve.a, true);
            var last = AtEnd(courses[courses.Length - 1].m_Curve.d, false);
            var chain = RouteProbe.Chain(EntityManager, first, last);
            if (chain.Count != plan.NativeCount * 2 - 1) throw new Exception("Draw road count changed");
            if (index == 16 && (courses[0].m_Curve.a.x < courses[courses.Length - 1].m_Curve.d.x ||
                courses.Length != 3)) throw new Exception("Reverse lost the line or changed direction");
            double maximum = 0;
            foreach (var pose in plan.Reference.Points)
            {
                var position = new float3((float)pose.X, (float)pose.Z, -(float)pose.Y);
                float closest = float.MaxValue;
                for (int j = 0; j < chain.Count; j += 2)
                {
                    var c = EntityManager.GetComponentData<Curve>(chain[j]).m_Bezier;
                    MathUtils.Distance(c.xz, position.xz, out float t);
                    closest = math.min(closest, math.distance(position, MathUtils.Position(c, t)));
                }
                maximum = Math.Max(maximum, closest);
            }
            if (!(maximum < .08)) throw new Exception($"Road missed a Draw station by {maximum:F4} m");
            if (index == 15)
            {
                first = Unchanged(plan.Drawing.Start.Road, true);
                last = Unchanged(plan.Drawing.End.Road, false);
                Mod.Log.Info(MeasureRoad.Compare(EntityManager, first, last, plan));
            }
            bool both = index == 17;
            void Route(Entity a, Entity b, string pair = null)
            {
                if (!RouteProbe.Check(EntityManager, a, b, out string lanes, pair, both: both))
                    throw new Exception(lanes);
                if (!PathProbe.Check(World, a, b, out string graph, both: both)) throw new Exception(graph);
                archive.RecordRoute(EntityManager, a, b, pair, both: both);
                Mod.Log.Info($"PASS {test.Name} {lanes} {graph}, worst sampled miss {maximum * 1000:F3} mm");
            }
            Route(first, last, index == 15 ? "A1->B1" : null);
            if (index == 15) Route(first, last, "A2->B2");
            if (both) Route(last, first);
        }
    }
}
