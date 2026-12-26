// Included in Smoke only. Each case runs even if a previous one failed.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private static readonly string[] Designs = { "entry", "entry-mid", "together", "smooth", "merge", "angled", "tangent" };
        private readonly List<Exercise> designRuns = new List<Exercise>();
        private HighwayPick kept;
        private double autoSize;
        private bool earlierMove;

        private void RunDesignSuite()
        {
            const int duration = 115;
            int index = (frame - 6000) / duration;
            int step = (frame++ - 6000) % duration;
            if (index == Designs.Length)
            {
                if (!designRuns.Exists(x => x.Failed)) Mod.Log.Info("PASS design suite");
                frame = 7000;
                quitAt = UnityEngine.Time.realtimeSinceStartup + 180;
                return;
            }
            string name = Designs[index];
            if (step == 0)
            {
                quitAt = UnityEngine.Time.realtimeSinceStartup + 100;
                designRuns.Add(new Exercise { Name = name, Before = roads.CalculateEntityCount() });
                tool.Command("connect");
                tool.Command("reset");
                tool.Command("road-0");
            }
            var test = designRuns[index];
            if (test.Failed) return;
            var d = tool.Design;
            try
            {
                if (step == 4)
                {
                    if (Has("Anarchy") && !tool.Anarchy.Enabled) throw new Exception("Anarchy did not stay on");
                    tool.Practice = VisitExample;
                    try { tool.Command("visit-" + name); }
                    finally { tool.Practice = null; }
                    if (index < 2 && (!d.Entry || d.Pick.Interior != (index == 1))) throw new Exception("Expected on-ramp");
                }
                if (step == 12)
                {
                    Mod.Log.Info($"Design preview {name}, {tool.BuildStatus}, Anarchy {tool.Anarchy.Enabled}");
                    if (!tool.CanBuild) TracePreview();
                    if (index < 2)
                    {
                        float z = d.Pick.Position.z + (index == 0 ? -8 : 4);
                        if (!(d.RampGuides?.Count > 0) || math.abs(d.RampCentre.z - z) > .003f ||
                            math.abs(d.RampGuides[0].a.z - z) > .003f)
                            throw new Exception("Entry guide does not follow the receiving lane");
                        Mod.Log.Info($"PASS {name} guide, receiving lane {(index == 0 ? 5 : 1)}");
                        if (index == 0) tool.Command("set-lanes:2");
                    }
                    if (index == 1)
                    {
                        kept = d.Pick;
                        tool.Command("exit");
                        if (d.Entry || math.distance(d.Pick.Position, kept.Position) > .01f || d.Pick.FromEnd == kept.FromEnd)
                            throw new Exception("Changing ramp direction moved the cut");
                    }
                    if (index == 2)
                    {
                        if (d.Chain?.Count != 6) throw new Exception("Expected six refitted sections");
                        tool.Command("single");
                    }
                    if (index >= 3 && index <= 5)
                    {
                        kept = d.EndPick;
                        var start = d.Pick;
                        tool.Command("back");
                        if (!d.AwaitingEnd || d.Pick != start || kept == null)
                            throw new Exception("Back must retain the first node");
                    }
                    if (index == 6)
                    {
                        autoSize = tool.Session.Radius;
                        if (!tool.Session.AutoRadius || tool.Session.Path?.Pieces.Count != 5)
                            throw new Exception("Expected a straight run, spiral, arc, spiral and straight run");
                        if (Has("Anarchy"))
                        {
                            if (math.abs(tool.Separation - .5f) > .05f || !tool.NeedsReview)
                                throw new Exception("Expected visible 0.5 m warning");
                            tool.Command("anarchy");
                        }
                    }
                }
                if (step == 20)
                {
                    if (index == 0)
                    {
                        float z = d.Pick.Position.z;
                        if (d.SplitLanes != 2 || !(d.RampGuides?.Count >= 2) ||
                            math.abs(d.RampCentre.z - (z - 6)) > .003f ||
                            !d.RampGuides.Exists(c => math.abs(c.a.z - (z - 8)) < .003f) ||
                            !d.RampGuides.Exists(c => math.abs(c.a.z - (z - 4)) < .003f))
                            throw new Exception("Guide for two entering lanes");
                        Mod.Log.Info($"PASS two entry guides, lanes 4 and 5. {tool.BuildStatus}");
                        tool.Command("set-lanes:1");
                    }
                    if (index == 1) tool.Command("entry");
                    if (index == 2)
                    {
                        if (d.Chain?.Count != 2) throw new Exception("One node must not move the rest");
                        tool.Command("spread");
                    }
                    if (index >= 3 && index <= 5) tool.PickNetwork(kept);
                    if (index == 6)
                    {
                        if (Has("Anarchy"))
                        {
                            if (tool.CanBuild || !tool.BuildStatus.Contains("vertically") || tool.Session.Radius != autoSize)
                                throw new Exception("The low crossing was not blocked with Anarchy off");
                            tool.Command("anarchy");
                        }
                        tool.Command("set-radius:0.01");
                    }
                }
                if (index == 6 && step == 28)
                {
                    if (tool.Session.Radius != tool.Session.MinimumRadius || tool.Session.Path == null)
                        throw new Exception("Radius lower limit lost the preview");
                    Mod.Log.Info($"PASS radius stop at {tool.Session.MinimumRadius:F2} m, picks retained");
                    tool.Command("autoRadius");
                }
                if (step == 39)
                {
                    if (Has("Anarchy") && !tool.Anarchy.Enabled) throw new Exception("Anarchy missing during build");
                    if (index == 6 && (autoSize != tool.Session.Radius || tool.Session.Path?.Pieces.Count != 5))
                        throw new Exception("Auto radius or crossing changed");
                    test.Plan = tool.Pending;
                    test.Second = index >= 4 && index < 6 ? d.StemPart : d.SecondPart;
                    test.Right = d.Right;
                    test.Pick = d.Pick;
                    if (!tool.CanBuild) TracePreview();
                    if (index == 2)
                    {
                        if (!tool.CanBuild) throw new Exception("No Move preview " + tool.BuildStatus);
                        earlierMove = tool.CanUndo;
                        money = Cash - (unlimited ? 0 : tool.BuildCost);
                        tool.ReleaseMove(true, true);
                    }
                    else Apply("Design " + name);
                }
                if (step == 64)
                {
                    int expected = test.Before + (index == 2 || index == 3 ? 0 :
                        test.Plan.NativeCount - (index == 1 ? 1 : 0));
                    if (Cash != money || roads.CalculateEntityCount() != expected)
                        throw new Exception($"Expected {expected} edges and {money} cash, got {roads.CalculateEntityCount()} and {Cash}");
                    CheckDesign(index);
                    if (index == 2)
                    {
                        if (!d.Placing || !tool.CanUndo || tool.CanRedo)
                            throw new Exception("Release failed to record the move " + tool.MoveNote);
                        tool.Command("undoMove");
                    }
                }
                if (index == 2 && step == 83)
                {
                    if (!tool.CanRedo || tool.CanUndo != earlierMove || roads.CalculateEntityCount() != test.Before)
                        throw new Exception("Move undo failed " + tool.MoveNote + " " + tool.BuildStatus);
                    var source = test.Plan.Move.Source;
                    for (int i = 0; i < source.Count; ++i)
                        if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(
                            AtEnd(source.Axes[i].a, true)).m_Bezier, source.Axes[i]))
                            throw new Exception("Undo lost section " + i);
                    tool.Command("redoMove");
                }
                if (index == 2 && step == 104)
                {
                    if (tool.CanRedo || !tool.CanUndo || roads.CalculateEntityCount() != test.Before)
                        throw new Exception("Move redo failed " + tool.MoveNote);
                    for (int i = 0; i < test.Plan.Courses.Length; ++i)
                        if (!JoinPoint.Same(EntityManager.GetComponentData<Curve>(test.Plan.OriginalAt(i)).m_Bezier, test.Plan.Courses[i].m_Curve))
                            throw new Exception("Redo lost section " + i);
                    Mod.Log.Info("PASS six-section Move release, undo and redo");
                }
            }
            catch (Exception ex)
            {
                test.Failed = true;
                if (Has("Anarchy") && !tool.Anarchy.Enabled) tool.Command("anarchy");
                Mod.Log.Warn("Design exercise failed " + name + " " + ex);
            }
        }

        private void VerifyDesignSuite()
        {
            for (int i = 0; i < designRuns.Count; ++i)
                if (!designRuns[i].Failed) CheckDesign(i);
            if (!designRuns.Exists(x => x.Failed)) Mod.Log.Info("PASS all design exercises after reload");
        }

        private void CheckDesign(int index)
        {
            var test = designRuns[index];
            var p = test.Plan.Courses;
            void Route(Entity from, Entity to, string pair = null, Entity both = default)
            {
                if (!RouteProbe.Check(EntityManager, from, to, out var lanes, pair, both)) throw new Exception(lanes);
                if (!PathProbe.Check(World, from, to, out var paths)) throw new Exception(paths);
                archive.RecordRoute(EntityManager, from, to, pair, both);
                Mod.Log.Info("PASS " + test.Name + " " + lanes);
            }
            if (index <= 1)
            {
                var main = AtEnd(test.Pick.FarPosition, false);
                var through = AtEnd(p[index == 0 ? 0 : 1].m_Curve.a, true);
                var ramp = AtEnd(p[test.Second].m_Curve.a, true);
                int n = test.Pick.Out;
                StraightLanes(through, main, test.Right, test.Name);
                for (int i = 1; i < n; ++i) Route(through, main, $"A{i}->B{i + (test.Right ? 0 : 1)}");
                Route(ramp, main, "A1->B" + (test.Right ? n : 1));
            }
            else if (index <= 3)
            {
                float3 a = index == 2 ? PadAt(-192, 561) : PadAt(-192, 634);
                float3 b = index == 2 ? PadAt(128, 561) : PadAt(128, 674);
                var from = AtEnd(a, true);
                var to = AtEnd(b, false);
                var all = RouteProbe.Chain(EntityManager, from, to);
                if (all.Count != 15) throw new Exception("Lost an existing road node");
                for (int i = 0; i < p.Length; i++)
                {
                    var road = AtEnd(p[i].m_Curve.a, true);
                    var axis = EntityManager.GetComponentData<Curve>(road).m_Bezier;
                    if (!JoinPoint.Same(axis, p[i].m_Curve)) throw new Exception("An edited section changed shape");
                    if (i > 0 && math.dot(math.normalize(p[i - 1].m_Curve.d - p[i - 1].m_Curve.c),
                        math.normalize(axis.b - axis.a)) < .99999f) throw new Exception("Tangent break at " + i);
                }
                if (index == 2 && (p.Length != 6 || math.distance(p[2].m_Curve.d, PadAt(-32, 588)) > .01f ||
                    math.abs(p[1].m_Curve.d.z - a.z) < 5)) throw new Exception("Neighbors did not follow the drag");
                Route(from, to);
            }
            else if (index < 6)
            {
                float sign = left ? -1 : 1;
                var first = AtEnd(index == 4 ? PadAt(-670, 220 - 22 * sign) : PadAt(168, -570 - 52 * sign), true);
                var last = AtEnd(index == 4 ? PadAt(-670, 220 + 22 * sign) : PadAt(184, -570 + 48 * sign), false);
                var stem = AtEnd(p[test.Second].m_Curve.a, true);
                var cross = HighwaySection.Read(EntityManager, stem);
                if (cross == null || cross.Forward != 2 || cross.Backward != 2)
                    throw new Exception("Two lanes each way required");
                Route(first, stem, null, stem);
                Route(stem, last, null, stem);
            }
            else
            {
                var first = AtEnd(PadAt(406, 60), true);
                var last = AtEnd(PadAt(712, -90), false);
                VerifyCrossing(test.Plan, first, last, true, Has("Anarchy"));
                if (Has("Anarchy"))
                {
                    var cross = AtEnd(PadAt(361, -42) + new float3(0, .5f, 0), true);
                    var curve = EntityManager.GetComponentData<Curve>(cross).m_Bezier;
                    if (math.distance(curve.d, PadAt(451, -42) + new float3(0, .5f, 0)) > .02f)
                        throw new Exception("Extra road modified by loop");
                }
                Route(first, last, "A1->B1");
            }
        }
    }
}
