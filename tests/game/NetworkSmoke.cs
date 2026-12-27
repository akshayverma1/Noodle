// Smoke only. Several independent constructions on the flat practice pad.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private sealed class Exercise
        {
            internal string Name;
            internal RoadPlan Plan;
            internal HighwayPick Pick;
            internal int Second, Before;
            internal bool Right, Failed;
            internal float3 Point;
        }

        private readonly List<Exercise> exercises = new List<Exercise>();
        private static readonly string[] SuiteNames = { "Split", "Divide", "Move", "Interior split",
            "4 to 3 slip road", "Loop over", "Loop under", "Curved ends", "Bridge",
            "Existing left exit", "Existing right exit" };
        private static readonly string[] ExtraViews = { "loop", "under", "curve", "bridge", "ends", "begins" };
        private float3 PadAt(float x, float z) => origin + new float3(x, 0, z);

        private void RunNetworkSuite()
        {
            int index = (frame - 1000) / 90;
            int step = (frame++ - 1000) % 90;
            if (index == SuiteNames.Length)
            {
                frame = 4000;
                if (!exercises.Exists(x => x.Failed)) Mod.Log.Info("PASS network suite");
                return;
            }
            if (step == 0)
            {
                // One timeout per exercise. A background game can render
                // very few frames per second as the full suite grows.
                quitAt = UnityEngine.Time.realtimeSinceStartup + 120;
                tool.TestLimits = index == 5 || index == 6;
                var name = SuiteNames[index];
                exercises.Add(new Exercise { Name = name, Before = roads.CalculateEntityCount() });
                tool.Command("reset");
                tool.Command(index == 1 ? "divide" : index == 2 ? "move" : index >= 4 ? "connect" : "split");
            }
            var test = exercises[index];
            if (test.Failed) return;
            try
            {
                if (step == 5)
                {
                    if (index >= 5)
                    {
                        tool.Practice = VisitExample;
                        try { tool.Command("visit-" + ExtraViews[index - 5]); }
                        finally { tool.Practice = null; }
                        return;
                    }
                    if (index == 4)
                    {
                        var from = AtEnd(PadAt(-195, 220), true);
                        var to = AtEnd(PadAt(195, 290), false);
                        if (!HighwayLanes.TryPick(EntityManager, from, PadAt(-100, 226), out var first, out _) ||
                            !HighwayLanes.TryPick(EntityManager, to, PadAt(100, 284), out var last, out _))
                            throw new Exception("Could not pick both main roads");
                        tool.Command("road-" + tool.Highways.Standard[0]);
                        tool.Session.Pick(first);
                        tool.Session.Pick(last);
                        tool.Command("keep");
                        Mod.Log.Info($"Mixed A{tool.Session.LaneA}/{first.Count} to B{tool.Session.LaneB}/{last.Count}");
                        return;
                    }
                    var end = index == 0 ? PadAt(-355, -427) : index == 1 ? PadAt(-400, 345) :
                        index == 2 ? PadAt(362, -410) : PadAt(-120, -575);
                    var hit = index == 3 ? PadAt(-225, -575) : end;
                    var edge = AtEnd(end, false);
                    if (!HighwayPick.TryPick(EntityManager, edge, hit, tool.Design.Mode, left, out test.Pick, out var msg))
                        throw new Exception("Could not pick " + test.Name + " " + msg);
                    Mod.Log.Info($"Exercise {test.Name} {msg}, {test.Pick.Out}/{test.Pick.In}, " +
                        $"right {test.Pick.Right}, station {test.Pick.T}");
                    tool.PickNetwork(test.Pick);
                    if (index == 2) tool.PlaceNetwork(PadAt(380, -382));
                    if (index == 3)
                    {
                        tool.Command("right");
                        tool.Command("set-grade:-2");
                    }
                }
                if (index >= 9 && step == 14)
                {
                    var a = tool.Session.A;
                    if (!tool.CanBuild) TracePreview();
                    tool.Command("back");
                    if (tool.Session.A != a || a?.Transition == null || tool.Session.B != null)
                        throw new Exception("Back lost the exit or kept the merge");
                    tool.Session.Pick(PickTransition(PadAt(100, index == 10 ? -413 : -104), false, index == 9));
                    Mod.Log.Info("PASS Back and re-snap " + test.Name);
                }
                if (index >= 9 && step == 21) tool.Command(index == 9 ? "alignA" : "alignB");
                if (index >= 9 && step == 31)
                {
                    if (!tool.CanBuild || tool.Pending.Start.Realigned != (index == 10) ||
                        tool.Pending.End.Realigned != (index == 9) || test.Before != roads.CalculateEntityCount())
                        throw new Exception("Independent through alignment toggle failed at " + test.Name);
                    Mod.Log.Info("PASS preview with alignment off at " + (index == 9 ? "A" : "B"));
                    tool.Command("defaults");
                }
                if ((index == 5 || index == 6) && step == 14)
                {
                    tool.TestLimits = false;
                    if (!tool.CanBuild || !tool.Session.AutoRadius || tool.Session.CentreMoved ||
                        tool.ExceedsGrade || tool.Session.Path?.Crossing?.Over != (index == 5))
                        throw new Exception("Automatic loop with the road limit: " + tool.BuildStatus);
                    var path = tool.Session.Path;
                    double peak = 0;
                    for (double s = 0; s < path.Length; s += .25) peak = Math.Max(peak, Math.Abs(path.GradeAt(s)));
                    if (peak > 6.0005) throw new Exception("Automatic loop grade " + peak);
                    Mod.Log.Info($"PASS automatic {test.Name} within 6%, peak {peak:F3}%, {path.Length:F2} m");
                }
                // Exercise fractional and manual radii on the same picks.
                if (index == 5 && step == 15) tool.Command("set-radius:81.25");
                if (index == 5 && step == 28)
                {
                    Mod.Log.Info($"Loop at {tool.Session.Radius} m, buildable {tool.CanBuild}, {tool.BuildStatus}");
                    if (!tool.CanBuild) TracePreview();
                    tool.Command("set-radius:85");
                }
                if (step == 18 && index < 4) tool.Command("back");
                if (step == 25 && index < 4)
                {
                    if (!tool.Active || tool.Pending != null || tool.CanBuild ||
                        (index == 2 ? !tool.Design.Placing || tool.Design.Pick != test.Pick : tool.Design.Pick != null) ||
                        !test.Pick.Current(EntityManager) || roads.CalculateEntityCount() != test.Before)
                        throw new Exception("Back did not preserve the road and previous step");
                    if (index == 2) tool.PlaceNetwork(PadAt(380, -382));
                    else tool.PickNetwork(test.Pick);
                    if (index == 3) tool.Command("right");
                    Mod.Log.Info("PASS Back " + test.Name);
                }
                if (step == 43)
                {
                    if (index == 5)
                    {
                        if (tool.Session.Radius != 85 || tool.Session.AutoRadius)
                            throw new Exception("Manual loop radius changed");
                        Mod.Log.Info($"Loop at 85 m, buildable {tool.CanBuild}, {tool.BuildStatus}");
                    }
                    test.Plan = tool.Pending;
                    test.Right = tool.Design.Right;
                    test.Second = tool.Design.SecondPart;
                    if (index == 2) test.Point = tool.Design.Target;
                    if (!tool.CanBuild) TracePreview();
                    Apply(test.Name);
                }
                if (step == 78)
                {
                    int expected = test.Before + test.Plan.NativeCount - (index == 2 ? 4 : index == 3 ? 1 : 0) +
                        (index == 4 ? 2 : 0);
                    Mod.Log.Info($"Permanent {test.Name} count {roads.CalculateEntityCount()} expected {expected} " +
                        $"treasury {Cash} expected {money}");
                    if (Cash != money || roads.CalculateEntityCount() != expected) throw new Exception("Count or price mismatch");
                    CheckExercise(index);
                }
            }
            catch (Exception ex)
            {
                test.Failed = true;
                Mod.Log.Warn("Exercise failed " + test.Name + " " + ex);
            }
        }

        private void VerifySuite()
        {
            for (int i = 0; i < exercises.Count; ++i) if (!exercises[i].Failed) CheckExercise(i);
            if (!exercises.Exists(x => x.Failed)) Mod.Log.Info("PASS all network exercises after reload");
        }

        // Measure the specific crossing under test, outside the player tool.
        private static float GapBetween(RoadPlan plan, Bezier4x3 other)
        {
            float gap = float.PositiveInfinity;
            foreach (var course in plan.Courses)
                gap = math.min(gap, (float)ElevationProfile.Centreline(course.m_Curve).Separation(ElevationProfile.Centreline(other)));
            return gap;
        }

        private static float SelfGap(RoadPlan plan)
        {
            float gap = float.PositiveInfinity;
            var courses = plan.Courses;
            for (int i = 2; i < courses.Length; ++i)
            for (int j = 0; j < i - 1; ++j)
                gap = math.min(gap, (float)ElevationProfile.Centreline(courses[i].m_Curve)
                    .Separation(ElevationProfile.Centreline(courses[j].m_Curve)));
            return gap;
        }

        private void VerifyCrossing(RoadPlan plan, Entity first, Entity last, bool over, bool externalOverlap = false)
        {
            if (plan.Reference?.Crossing?.Over != over || !externalOverlap && ElevationProfile.Low(SelfGap(plan)))
                throw new Exception("Wrong crossing order or insufficient height");
            var chain = RouteProbe.Chain(EntityManager, first, last);
            var found = new List<CrossingCurve>();
            var nodes = new HashSet<Entity>();
            int structures = 0;
            NativePoint Point(float3 p) => new NativePoint(p.x, -p.z, p.y);
            for (int i = 1; i < chain.Count - 1; ++i)
            {
                var e = chain[i];
                if ((i & 1) != 0)
                {
                    if (!nodes.Add(e) || HighwaySection.Degree(EntityManager, e) != 2)
                        throw new Exception("The two passes share a junction");
                    continue;
                }
                var c = EntityManager.GetComponentData<Curve>(e).m_Bezier;
                found.Add(new CrossingCurve(Point(c.a), Point(c.b), Point(c.c), Point(c.d)));
                var road = EntityManager.GetComponentData<Composition>(e);
                var flags = EntityManager.GetComponentData<NetCompositionData>(road.m_Edge).m_Flags.m_General;
                if ((flags & CompositionFlags.General.Elevated) != 0) ++structures;
            }
            if (!LoopCrossing.Measure(found, over, out double gap, out int high, out int low) || structures == 0 ||
                math.abs(gap - plan.Reference.Crossing.Clearance) > .05 || found.Count != plan.NativeCount)
                throw new Exception($"Built crossing gap {gap}, elevated {structures}, {found.Count}/{plan.NativeCount} edges");
            var deck = EntityManager.GetComponentData<Composition>(chain[2 + high * 2]).m_Edge;
            var composition = EntityManager.GetComponentData<NetCompositionData>(deck).m_Flags;
            if ((composition.m_General & CompositionFlags.General.Elevated) == 0 ||
                ((composition.m_Left | composition.m_Right) & CompositionFlags.Side.Raised) != 0)
                throw new Exception($"The upper road at the crossing is not an elevated span. {composition}");
            Mod.Log.Info($"PASS elevated deck exactly at the crossing, section {high + 1} above {low + 1}, no raised sides");
            var top = EntityManager.GetComponentData<Curve>(chain[2 + high * 2]).m_Bezier;
            SupportProbe.Check(EntityManager, chain[2 + low * 2], (top.a + top.d) * .5f, false, message => Mod.Log.Info(message));
            Mod.Log.Info($"PASS loop {(over ? "over" : "under")} itself, {gap:F3} m, " +
                $"{structures} native elevated spans, {nodes.Count} distinct joins");
        }

        private Entity Unchanged(HighwaySection original, bool start)
        {
            var id = AtEnd(start ? original.Axis.a : original.Axis.d, start);
            var current = HighwaySection.Read(EntityManager, id);
            if (current == null || current.Forward != original.Forward || current.Backward != original.Backward ||
                current.Type != original.Type || !JoinPoint.Same(original.Axis, current.Axis))
                throw new Exception("A parent changed at an existing lane drop");
            return id;
        }


        // The route graph alone cannot catch a jog inside the intersection.
        // Check the regenerated car lanes all the way through the node.
        // These stock road fixtures run east on flat land.
        private void StraightLanes(Entity from, Entity to, bool right, string label)
        {
            // A Split can produce a separate taper and parallel section.
            // Walk every physical join from the parent to the requested far end.
            var chain = RouteProbe.Chain(EntityManager, from, to);
            var first = HighwaySection.Read(EntityManager, from);
            for (int k = 2; k < chain.Count; k += 2)
            {
                var second = HighwaySection.Read(EntityManager, chain[k]);
                string at = chain.Count == 3 ? label : $"{label} join {k / 2}/{chain.Count / 2}";
                if (first == null || second == null || first.Ends.m_End != chain[k - 1] ||
                    second.Ends.m_Start != chain[k - 1] || first.Backward + second.Backward != 0)
                    throw new Exception("Unmatched through road at " + at);
                StraightJoin(first, second, right, at);
                first = second;
            }
        }

        private void StraightJoin(HighwaySection first, HighwaySection second, bool right, string label)
        {
            var node = first.Ends.m_End;
            var entering = first.Snapshot.FindAll(p => p.Delta.y == 1);
            var leaving = second.Snapshot.FindAll(p => p.Delta.x == 0);
            entering.Sort((x, y) => y.Curve.d.z.CompareTo(x.Curve.d.z));
            leaving.Sort((x, y) => y.Curve.a.z.CompareTo(x.Curve.a.z));
            int common = math.min(first.Forward, second.Forward);
            float worst = 0;
            for (int i = 0; i < common; ++i)
            {
                var a = entering[i + (right ? 0 : entering.Count - common)];
                var b = leaving[i + (right ? 0 : leaving.Count - common)];
                var start = EntityManager.GetComponentData<Lane>(a.Entity).m_EndNode;
                var end = EntityManager.GetComponentData<Lane>(b.Entity).m_StartNode;
                bool seen = start.Equals(end);
                void Check(Bezier4x3 c)
                {
                    var all = new float4(c.a.z, c.b.z, c.c.z, c.d.z);
                    worst = math.max(worst, math.cmax(math.abs(all - a.Curve.a.z)));
                }
                Check(a.Curve);
                Check(b.Curve);
                foreach (var sub in EntityManager.GetBuffer<Game.Net.SubLane>(node, true))
                {
                    var e = sub.m_SubLane;
                    if (!EntityManager.HasComponent<NodeLane>(e) || !EntityManager.HasComponent<Game.Net.CarLane>(e)) continue;
                    var turn = EntityManager.GetComponentData<Lane>(e);
                    if (!turn.m_StartNode.Equals(start) || !turn.m_EndNode.Equals(end)) continue;
                    Check(EntityManager.GetComponentData<Curve>(e).m_Bezier);
                    seen = true;
                }
                if (!seen) throw new Exception($"Through lane {i + 1} has no direct node path at {label}");
            }
            if (common == 0 || !(worst < .025f)) throw new Exception($"Through lane jog at {label}, {worst:F4} m");
            Mod.Log.Info($"PASS straight lanes at {label}, {common} through lanes including node paths, max drift {worst * 1000:F3} mm");
        }

        private Entity Aligned(JoinPoint join, Entity wide, string label)
        {
            var t = join.Source.Transition;
            var narrow = t.Narrow;
            float expected = (join.RightSide ? 1 : -1) * (t.Wide.Width - narrow.Width) / 2;
            var end = join.Outgoing ? narrow.Axis.d : narrow.Axis.a;
            end.z = t.Mouth.z + expected;
            var id = AtEnd(end, !join.Outgoing);
            var current = HighwaySection.Read(EntityManager, id);
            if (current?.Type != narrow.Type || current.Forward != narrow.Forward || current.Backward != narrow.Backward ||
                !JoinPoint.Same(current.Axis, join.NarrowCurve) || !join.Realigned ||
                math.abs((join.Outgoing ? current.Axis.a : current.Axis.d).z - end.z) > .015f)
                throw new Exception("Unaligned narrow road at " + label);
            StraightLanes(join.Outgoing ? wide : id, join.Outgoing ? id : wide, join.RightSide, label);
            return id;
        }

        private void CheckExercise(int index)
        {
            var test = exercises[index];
            var p = test.Plan.Courses;
            void Route(Entity first, Entity last, string pair = null, Entity twoWay = default)
            {
                if (!RouteProbe.Check(EntityManager, first, last, out var lanes, pair, twoWay))
                    throw new Exception("Physical lane check: " + lanes);
                if (!PathProbe.Check(World, first, last, out var graph))
                    throw new Exception("Route check: " + graph);
                archive.RecordRoute(EntityManager, first, last, pair, twoWay);
                Mod.Log.Info("PASS " + test.Name + " " + lanes + " " + graph);
            }
            if (index >= 9)
            {
                bool right = index == 10;
                var a = test.Plan.Start;
                var b = test.Plan.End;
                if (!a.Existing || !b.Existing || a.After != null || b.After != null ||
                    test.Plan.BuildType.Lanes != 1 || test.Plan.BuildType.Back != 0)
                    throw new Exception("A lane continuation must reuse both nodes");
                var first = Unchanged(a.Source.Transition.Wide, true);
                var last = Unchanged(b.Source.Transition.Wide, false);
                var continuing = Aligned(a, first, test.Name + " A");
                var before = Aligned(b, last, test.Name + " B");
                Route(first, continuing, right ? "A1->B1" : "A2->B1");
                Route(first, continuing, right ? "A2->B2" : "A3->B2");
                Route(before, last, right ? "A1->B2" : "A1->B1");
                Route(before, last, right ? "A2->B3" : "A2->B2");
                Route(first, last, right ? "A3->B1" : "A1->B3");
                if (math.distance(p[0].m_Curve.a, a.Contact.Value) > .025f ||
                    math.distance(p[p.Length - 1].m_Curve.d, b.Contact.Value) > .025f)
                    throw new Exception("Ramp is off the original lane axis");
                Mod.Log.Info("PASS original lane-change nodes with wide roads unchanged and through lanes aligned, " + test.Name);
                return;
            }
            if (index >= 5)
            {
                var first = AtEnd(test.Plan.Start.Centre.a, true);
                var last = AtEnd(test.Plan.End.Centre.d, false);
                Route(first, last, index <= 6 ? "A1->B1" : null);
                if (index <= 6) VerifyCrossing(test.Plan, first, last, index == 5);
                Mod.Log.Info(test.Name + " " + MeasureRoad.Compare(EntityManager, first, last, test.Plan));
                if (index == 8)
                {
                    var lowerRoad = AtEnd(PadAt(0, 365), true);
                    if (math.abs(GapBetween(test.Plan, EntityManager.GetComponentData<Curve>(lowerRoad).m_Bezier) - 14) > .05f)
                        throw new Exception("Bridge clearance mismatch");
                    if (lowerRoad != AtEnd(PadAt(0, 515), false))
                        throw new Exception("Bridge cut the highway below");
                }
                return;
            }
            if (index == 4)
            {
                var start = AtEnd(PadAt(-195, 220), true);
                var end = AtEnd(PadAt(195, 290), false);
                Route(start, AtEnd(PadAt(-5, 220), false));
                Route(AtEnd(PadAt(5, 290), true), end);
                Route(start, end, "A1->B3");
                return;
            }
            if (index == 2)
            {
                // Default Elastic follows all four sections of this free run.
                // Neither far end has a junction to pin it at its old position.
                var target = test.Plan.Move.Target;
                if (target.Count != 4 || math.distance(target.Axes[1].d, test.Point) > .01 ||
                    math.distance(target.Axes[1].a, PadAt(235, -440)) < .1 ||
                    math.distance(target.Axes[2].d, PadAt(493, -435)) < .1)
                    throw new Exception("The pull did not reach both neighbours");
                for (int i = 0; i < target.Count; ++i)
                {
                    var curve = target.Axes[i];
                    var built = EntityManager.GetComponentData<Curve>(AtEnd(curve.a, true)).m_Bezier;
                    if (!JoinPoint.Same(built, curve))
                        throw new Exception($"Move changed the preview on section {i}");
                    if (i == 0) continue;
                    var prev = target.Axes[i-1];
                    if (math.distance(prev.d, built.a) > .01 ||
                        math.dot(math.normalize(prev.d-prev.c), math.normalize(built.b-built.a)) < .99999f)
                        throw new Exception($"Move broke tangency at join {i}");
                }
                Route(AtEnd(target.Axes[0].a, true), AtEnd(target.Axes[target.Count-1].d, false));
                return;
            }
            var parent = AtEnd(test.Pick.FarPosition, true);
            var through = AtEnd(p[test.Second - 1].m_Curve.d, false);
            if (index == 1)
            {
                var inward = AtEnd(p[test.Second].m_Curve.a, true);
                Route(parent, through, null, parent);
                Route(inward, parent, null, parent);
                return;
            }
            Route(parent, through, test.Right ? "A1->B1" : "A2->B1");
            Route(parent, AtEnd(p[p.Length - 1].m_Curve.d, false), test.Right ? "A" + test.Pick.Out + "->B1" : "A1->B1");
        }
    }
}
