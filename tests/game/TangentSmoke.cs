// Curved exits and entrances on the unused half of the locked test pad.
// The same tangent and negative-gap commands are available in the panel.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private readonly List<Exercise> bends = new List<Exercise>();

        private void RunBends()
        {
            int tick = frame++ - 8000;
            int index = tick / 92, step = tick % 92;
            if (index == 4)
            {
                if (!bends.Exists(b => b.Failed)) Mod.Log.Info("PASS tangent ramp suite");
                tool.Command("reset");
                tool.TestLimits = false;
                frame = 8500;
                return;
            }
            bool entry = index % 2 == 1, atJoin = index >= 2, right = index == 0 || index == 3;
            if (step == 0)
            {
                var point = refinementCentre + new float3(380, 0, -345 + 170 * index);
                bends.Add(new Exercise { Name = (right ? "right " : "left ") + (entry ? "curved on-ramp" : "curved off-ramp") +
                    (atJoin ? " at node" : " on interior"), Point = point });
                quitAt = UnityEngine.Time.realtimeSinceStartup + 130;
                tool.Command("connect");
                tool.Command("reset");
            }
            var test = bends[index];
            if (test.Failed) return;
            // Right of +X is -Z in the game's XZ plane. Mirror both the
            // test bend and the lane numbers for the opposite shoulder.
            float3 P(float x, float z) => test.Point + new float3(x, 0, right ? -z : z);
            // The main road turns away from the outside tangent. Keep the
            // interior case within one native edge so CS2 does not insert
            // a node at the point we want to cut.
            var curve = atJoin ? new Bezier4x3(P(-64, -36), P(-32, 12), P(32, 12), P(64, -36)) :
                new Bezier4x3(P(-40, -15), P(-18, 5), P(18, 5), P(40, -15));
            try
            {
                if (step == 4)
                {
                    NetCourse C(Bezier4x3 c) => RoadPlan.Course(c, Entity.Null, Entity.Null, 0, 1);
                    var seed = atJoin ? new[] { C(MathUtils.Cut(curve, new float2(0,.5f))),
                        C(MathUtils.Cut(curve, new float2(.5f,1))) } : new[] { C(curve) };
                    tool.TestPlan = new RoadPlan(tool.Highways.Stock(3).Prefab, seed);
                }
                if (step == 15) Apply("Seed " + test.Name);
                if (step == 31)
                {
                    tool.TestLimits = true;
                    var edge = GradeEdge(curve.a, true);
                    if (!HighwayPick.TryPick(EntityManager, edge, test.Point, WorkMode.Split, left,
                        out var pick, out string reason, entry, true) || pick.Interior == atJoin)
                        throw new Exception("Curve pick missed " + reason);
                    if (pick.Right != right || pick.OutsideOnBend != right)
                        throw new Exception("Centre pick did not prefer the outside of the bend");
                    tool.Command("split");
                    tool.PickNetwork(pick);
                    tool.Command(index == 3 ? "ramp-add" : "ramp-remove");
                    tool.Command("set-gap:-3.25");
                    test.Pick = pick;
                }
                if (step == 41)
                {
                    if (tool.Design.Gap != -3.25) throw new Exception("Negative gap lost " + tool.Design.Gap);
                    tool.Command("tangentRamp");
                }
                if (step == 55)
                {
                    var d = tool.Design;
                    test.Plan = tool.Pending;
                    test.Second = d.SecondPart;
                    if (d.Path == null || !tool.CanBuild)
                    {
                        TracePreview();
                        throw new Exception("No curved tangent " + tool.BuildStatus + " " + d.Message);
                    }
                    var start = d.Path.At(0);
                    foreach (var pose in d.Path.Points)
                        if (Math.Abs(pose.Tx * start.Ty - start.Tx * pose.Ty) > .0001 ||
                            Math.Abs((pose.X - start.X) * start.Ty - (pose.Y - start.Y) * start.Tx) > .005)
                            throw new Exception("Tangent has a sideways jog");
                    Mod.Log.Info($"Tangent gap {d.Gap:F3}, side {d.Right}, Anarchy {tool.Anarchy.Enabled}, {tool.BuildStatus}");
                    Apply(test.Name);
                }
                if (step == 81) VerifyBend(index);
            }
            catch (Exception ex)
            {
                test.Failed = true;
                tool.TestPlan = null;
                tool.Command("reset");
                Mod.Log.Warn($"Tangent ramp failed {test.Name} step {step} " + ex);
            }
        }

        private void VerifyBend(int index)
        {
            var test = bends[index];
            bool entry = (index & 1) != 0;
            var p = test.Plan.Courses;
            var main = index == 2 ? AtEnd(test.Pick.FarPosition, true) : AtEnd(entry ? p[0].m_Curve.d : p[0].m_Curve.a, !entry);
            var through = AtEnd(entry ? p[test.Second - 1].m_Curve.a : p[test.Second - 1].m_Curve.d, entry);
            var ramp = AtEnd(entry ? p[test.Second].m_Curve.a : p[p.Length - 1].m_Curve.d, entry);
            string id = (index < 2 ? "bend-cut" : "bend-node") + (entry ? "-entry" : "-exit");
            void Route(Entity a, Entity b, string pair, bool throughLane = false)
            {
                if (!RouteProbe.Check(EntityManager, a, b, out var lanes, pair)) throw new Exception(lanes);
                if (!PathProbe.Check(World, a, b, out var paths)) throw new Exception(paths);
                archive.RecordRoute(EntityManager, a, b, pair, scenario: id + (throughLane ? "-through" : ""));
            }
            int count = index == 3 ? 4 : 3;
            bool right = index == 0 || index == 3;
            int outer = right ? count : 1;
            for (int i = 1; i < count; i++)
            {
                int wide = right ? i : i + 1;
                Route(entry ? through : main, entry ? main : through,
                    "A" + (entry ? i : wide) + "->B" + (entry ? wide : i), true);
            }
            Route(entry ? ramp : main, entry ? main : ramp, entry ? "A1->B" + outer : "A" + outer + "->B1");
            Mod.Log.Info("PASS " + test.Name + ", outer lane " + outer);
        }
    }
}
