// Independent roads on the unused east edge of the practice ground.
using System;
using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private readonly MoveFrame[] elastic = new MoveFrame[4];
        private readonly string[] moveNames = { "between nodes", "open end", "sharp corner", "whole road" };
        private int expectedEdges;
        private float3 moveTarget;
        private float beforeTuning;
        private MoveFrame beforeAdjustment;
        private bool skippedMove;

        private void RunElastic()
        {
            int tick = frame++ - 8500, index = tick / 120, step = tick % 120;
            if (index == 4)
            {
                if (Array.TrueForAll(elastic, m => m != null)) Mod.Log.Info("PASS elastic move suite");
                tool.TestLimits = false;
                tool.Command("connect");
                tool.Command("reset");
                frame = 9000;
                return;
            }
            string title = moveNames[index];
            float3 P(float i) => refinementCentre + new float3(217 + 42*i, 0, 300 + 78*index);
            if (step == 0)
            {
                skippedMove = false;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 100;
                tool.Command("connect");
                tool.Command("reset");
                tool.TestLimits = true;
                Mod.Log.Info("Elastic test " + title);
            }
            if (skippedMove) return;
            var d = tool.Design;
            try
            {
                if (step == 3)
                {
                    var courses = new NetCourse[6];
                    for (int i = 0; i < 6; i++)
                        courses[i] = RoadPlan.Course(NetUtils.StraightCurve(P(i),P(i+1)),Entity.Null,Entity.Null,0,1);
                    tool.TestPlan = new RoadPlan(tool.Highways.Stock(2).Prefab,courses);
                }
                if (step == 13) Apply("Seed elastic " + title);
                if (step == 25)
                {
                    tool.Command("move");
                    if (index == 3) tool.Command("whole");
                    int edge = index == 1 ? 5 : 2;
                    float at = index == 0 || index == 3 ? 2.5f : edge + 1;
                    if (!HighwayPick.TryPick(EntityManager, GradeEdge(P(edge),true), P(at), WorkMode.Move,left,
                        out var pick,out string msg) || pick.Interior != (at == 2.5f))
                        throw new Exception("Wrong pick " + msg);
                    expectedEdges = roads.CalculateEntityCount();
                    tool.PickNetwork(pick);
                    moveTarget = pick.Position + new float3(0,0,index == 2 ? 11 : 18);
                }
                if (step == 30)
                {
                    if (tool.Pending != null || roads.CalculateEntityCount() != expectedEdges)
                        throw new Exception("A click alone changed the road");
                    if (index == 2) tool.Command("corner");
                    tool.PlaceNetwork(moveTarget);
                }
                if (step == 42 || step == 67 && index < 2)
                {
                    if (!tool.CanBuild || tool.Pending?.Move == null)
                    {
                        TracePreview();
                        throw new Exception("Move preview " + tool.BuildStatus);
                    }
                    var p = tool.Pending.Move;
                    if (p.Target.Count != (index == 0 ? 7 : 6)) throw new Exception("Wrong edge count");
                    if (index == 3)
                    {
                        for (int i = 0; i < p.Target.Count; i++) if
                            (math.distance(p.Target.Axes[i].a, P(i)+new float3(0,0,18))>.01f)
                            throw new Exception("Rigid move distorted the road");
                    }
                    else if (math.distance(p.Target.Axes[p.Pivot-1].d, moveTarget) > .01f)
                        throw new Exception("Grab moved off the cursor");
                    if (index == 2)
                    {
                        var a = p.Target.Axes[2]; var b = p.Target.Axes[3];
                        if (!p.Target.Corner[3] || math.dot(math.normalize(a.d-a.c), math.normalize(b.b-b.a))>.9999f)
                            throw new Exception("Corner rounded");
                    }
                    if (step == 42)
                    {
                        beforeTuning = p.Target.Axes[1].a.z;
                        beforeAdjustment = p.Target;
                    }
                    else if (!d.Adjusting || math.abs(p.Target.Axes[1].a.z-beforeTuning)<.05f)
                        throw new Exception("Stiffness had no effect");
                    elastic[index] = p.Target;
                    if (step == 42) tool.ReleaseMove(true,true); else Apply("Retune " + title);
                }
                if (step == 55)
                {
                    if (!d.Placing || (index == 3 ? !d.Pick.Interior : d.Selection.Length != 1) ||
                        !tool.CanUndo || tool.CanRedo || tool.MoveNote != "")
                        throw new Exception("Release " + tool.BuildStatus + " " + tool.MoveNote);
                    VerifyElastic(index,false);
                    if (index < 2) tool.Command("set-stiffness:82");
                }
                if (step == 60 && index < 2)
                {
                    tool.Command("discardMove");
                    if (d.Adjusting || !d.Placing || d.Stiffness != 45 || !tool.CanUndo || tool.CanRedo)
                        throw new Exception("Discarding stiffness damaged the selection or history");
                    tool.Command("set-stiffness:82");
                }
                if (step == 80)
                {
                    VerifyElastic(index,false);
                    tool.Command("undoMove");
                }
                if ((step == 89 || step == 105) && index < 2)
                {
                    if (!d.Placing || d.Stiffness != 45 || !tool.CanUndo || !tool.CanRedo ||
                        beforeAdjustment.Read(EntityManager, 1) == null)
                        throw new Exception("Stiffness did not get a separate undo step " + tool.BuildStatus + " " + tool.MoveNote);
                    tool.Command(step == 89 ? "undoMove" : "redoMove");
                }
                if (step == 97)
                {
                    if (!tool.CanRedo || roads.CalculateEntityCount() != expectedEdges)
                        throw new Exception("Undo " + tool.MoveNote + " " + tool.BuildStatus);
                    for (int i = 0; i < 6; i++)
                    {
                        var old = EntityManager.GetComponentData<Curve>(GradeEdge(P(i),true)).m_Bezier;
                        if (math.distance(old.d, P(i+1)) > .01f) throw new Exception("Undo did not restore original stations");
                    }
                    tool.Command("redoMove");
                }
                if (step == 115)
                {
                    if (tool.CanRedo || !tool.CanUndo || tool.MoveNote.Length > 0) throw new Exception("Redo " + tool.MoveNote);
                    VerifyElastic(index,false);
                    if (index < 2 && d.Stiffness != 82) throw new Exception("Lost adjusted stiffness on redo");
                    Mod.Log.Info("PASS elastic release, undo and redo " + title);
                }
            }
            catch (Exception ex)
            {
                elastic[index] = null;
                skippedMove = true;
                tool.TestPlan = null;
                tool.Command("reset");
                Mod.Log.Warn($"Elastic move failed {title} step {step} " + ex);
            }
        }

        private void VerifyElastic(int index, bool reload)
        {
            var expected = elastic[index];
            if (expected == null) return;
            for (int i = 0; i < expected.Count; i++)
            {
                var c = expected.Axes[i];
                if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(GradeEdge(c.a,true)).m_Bezier,c))
                    throw new Exception("Different applied curve at " + i);
            }
            var a = GradeEdge(expected.Axes[0].a,true);
            var b = GradeEdge(expected.Axes[expected.Count-1].d,false);
            if (!RouteProbe.Check(EntityManager, a, b, out var lanes)) throw new Exception(lanes);
            if (!PathProbe.Check(World,a,b,out var paths)) throw new Exception(paths);
            if (reload) Mod.Log.Info("PASS reloaded elastic " + moveNames[index]);
        }
    }
}
