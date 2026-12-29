using System;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Noodle.Mod;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.AdapterTests
{
    internal static class DrawTests
    {
        private static void ElevationSteps()
        {
            foreach (string field in new[] { "step", "defaultStep" })
            {
                double value = 10;
                void Expect(string command, double target)
                {
                    if (!DesignValue.EditStep(command, field, value, out value) || value != target)
                        throw new InvalidOperationException($"Expected {target} m from {command}, got {value} m");
                }
                Expect("set-" + field + ":0.375", .375);
                foreach (double preset in new[] { 1.25, 2.5, 5, 10, 1.25 }) Expect(field + "+", preset);
                foreach (double preset in new[] { 10, 5, 2.5, 1.25, 10 }) Expect(field + "-", preset);
                Expect("set-" + field + ":0,375", .375);
                Expect(field + "-", 10);
                string other = field == "step" ? "defaultStep" : "step";
                Program.Check(!DesignValue.EditStep(other + "+", field, value, out _) &&
                    !DesignValue.EditStep("set-" + other + ":1.25", field, value, out _) &&
                    !DesignValue.EditStep("set-" + field + ":0", field, value, out _),
                    field + " accepts a custom elevation step and wraps the four presets independently");
            }
            var draw = new DrawSession();
            draw.Edit("set-step:0.375");
            draw.Edit("height+");
            Program.Check(draw.Step == .375 && draw.Height == .375, "Draw advances by the exact typed step");
        }

        // Start on a street, bend through a free point and cross a second street
        // at x=114. Different terrain samples used to block either fit.
        private static void CurvedIntersections()
        {
            var street = new HighwaySection
            {
                Id = new Entity { Index = 14 }, Forward = 1, Backward = 1,
                Axis = NetUtils.StraightCurve(new float3(-70, 102, 0), new float3(70, 102, 0))
            };
            foreach (var (bump, run) in new[] { (1d, 20d), (.25, 7d) })
            foreach (bool eased in new[] { false, true })
            {
                double Ground(double x, double z) => 102 + .01 * z + bump * Math.Sin((x - z) / run);
                var draft = new DrawSession { Eased = eased };
                draft.Add(new DrawPoint(new float3(0, 102, 0), street, station: .5f));
                draft.Add(new DrawPoint(new float3(38, (float)Ground(38, -55), -55)));
                draft.Add(new DrawPoint(new float3(175, (float)Ground(175, -31), -31)));
                draft.Solve(Ground);
                double span = NativeFit.PreferredSpan(16);
                if (!NativeFit.TryFitDrawing(draft.Path, out _, span))
                    throw new Exception("Draw failed before locating the crossing on uneven terrain");
                double at = 140;
                for (int i = 0; i < 4; i++)
                {
                    var p = draft.Path.At(at);
                    at += (114 - p.X) / p.Tx;
                }
                double height = Ground(114, -draft.Path.At(at).Y);
                if (!draft.FitJunctions(new[] { (0d, 102d, 17d), (at, height, 17d) }, span, out var fit))
                    throw new Exception("Draw blocked a curve crossing a second street");
                int shared = 0;
                for (int i = 1; i < fit.Segments.Count; i++)
                {
                    var a = fit.Segments[i - 1];
                    var b = fit.Segments[i];
                    if (a.End == at && b.Start == at && Math.Abs(a.D.Z - height) < .00001 && b.A.Z == a.D.Z) ++shared;
                }
                if (shared != 1 || fit.Segments[0].A.Z != 102)
                    throw new Exception("Draw moved a crossing while fitting a curve");
            }
            Program.Check(true, "Draw keeps the snapped start and crossing on curved streets over uneven terrain");
        }

        internal static void Run()
        {
            ElevationSteps();
            CurvedIntersections();
            bool Near(double a, double b) => Math.Abs(a - b) < .00001;
            var s = new DrawSession();
            DrawPoint P(float x, float z, float y = 102) => new DrawPoint(new float3(x, y, z));
            var mixed = new DrawSession();
            mixed.Add(P(0, 0));
            mixed.Add(P(70, 0), line: true);
            mixed.Add(P(130, 60));
            var straightAim = mixed.Candidate(P(130, 130), line: true);
            var curvedAim = mixed.Candidate(P(130, 130));
            straightAim.Solve();
            curvedAim.Solve();
            Program.Check(!mixed.LastStraight && !curvedAim.LastStraight && straightAim.LastStraight &&
                Near(straightAim.Path.At(35).Y, 0) && Near(straightAim.Path.At(straightAim.Path.Length - 35).X, 130) &&
                Math.Abs(curvedAim.Path.At(curvedAim.Path.Length - 35).X - 130) > .01,
                "Holding or releasing Shift changes only the pending Draw span at the same cursor position");
            mixed.Add(P(130, 130), line: true);
            mixed.Edit("finish");
            mixed.Move(1, P(65, 0));
            mixed.Edit("reverse");
            mixed.Edit("set-height:5");
            mixed.Solve();
            Program.Check(Near(mixed.Path.EndStation(0), 65) && Near(mixed.Path.Length - mixed.Path.EndStation(1), 70) &&
                Near(mixed.Path.At(32).Z, 107) && mixed.LastStraight,
                "Dragging, reversing and raising an entire draft keep each straight section");
            mixed.Edit("extend");
            var closing = mixed.ClosingCandidate(line: true);
            Program.Check(closing.Closed && closing.LastStraight && !mixed.Closed && mixed.Add(mixed.First, line: true) &&
                mixed.Closed && mixed.Back() && mixed.LastStraight && mixed.Back() && !mixed.LastStraight &&
                mixed.Count == 3, "Closing preview and Back do not change earlier straight sections");
            mixed.Edit("finish");
            bool reverseBefore = mixed.Reverse;
            Program.Check(!mixed.Resume(1) && mixed.Resume(0) && !mixed.Review && mixed.LastStraight &&
                mixed.Reverse != reverseBefore && Near(mixed.Last.At.x, 0) && mixed.Add(P(-40, 0)),
                "Draw can continue from the first point without flipping traffic or losing straight segments");
            mixed.Edit("finish");
            Program.Check(mixed.Resume(mixed.Count - 1) && !mixed.Review && Near(mixed.Last.At.x, -40),
                "Draw can continue from the last point");
            mixed.Clear();
            mixed.Add(P(0, 0));
            mixed.Add(P(20, 0));
            mixed.Solve();
            Program.Check(!mixed.LastStraight && Near(mixed.Path.Length, 20), "New draft forgets previous straight sections");
            s.Add(P(0, 10));
            var candidate = s.Candidate(P(100, 10, 105));
            candidate.Solve();
            Program.Check(!candidate.CanResetValues, "A computed Draw grade does not need resetting");
            Program.Check(!s.FinishOnRelease(0, false, true) && candidate.FinishOnRelease(1, false, true) &&
                !candidate.FinishOnRelease(1, true, true) && !candidate.FinishOnRelease(1, false, false) &&
                !candidate.FinishOnRelease(0, false, true),
                "Only a tap on the last point finishes a Draw draft. Drags and releases over UI keep drawing");
            Program.Check(s.Count == 1 && s.Path == null && candidate.Count == 2 && Near(candidate.Grade, 3) &&
                Near(candidate.Path.Length, 100), "Draw cursor preview is independent and follows endpoint heights");
            s.Add(P(100, 10));
            s.Add(P(200, 30));
            s.Add(P(300, 10));
            s.Edit("byGrade");
            s.Edit("set-height:1");
            s.Edit("set-grade:2.13");
            s.Edit("grade+");
            s.Solve();
            Program.Check(s.Path.Pieces.Count == 3 && Near(s.Path.At(0).Z, 103) && Near(s.Grade, 2.5) &&
                Near(s.Rise, s.Path.Length * .025 * .75) && Near(s.Path.ExitGrade, 0) && Near(s.Path.GradeAt(s.Path.Length * .5), 2.5),
                "Draw solves through multiple points with a typed start elevation and a snapped grade with level ends");
            s.Edit("byHeight");
            double height = s.Rise;
            s.Edit("g3");
            s.Edit("finish");
            s.Move(1, P(103, 14));
            s.Solve();
            Program.Check(s.Review && !s.FinishOnRelease(3, false, true) &&
                s.Path.Eased && Near(s.Position(1).x, 103) && Near(s.Position(1).z, 14)
                && Near(s.Rise, height) && NativeFit.TryFit(s.Path, out _, 5),
                "Draw retains exact points, eased curvature and fixed end rise through edits");
            s.Edit("extend");
            Program.Check(!s.Review && !s.Add(P(300, 10)) && s.Count == 4 && s.Back() && s.Count == 3 &&
                !s.Review && s.ByHeight && s.Eased, "Draw resumes after Finish and Back removes only the last point");
            float2 snap = DrawSession.SnapToAxis(new float2(80, 42), 0, new float2(2, 1), out bool aligned);
            var free = DrawSession.SnapToAxis(new float2(80, 60), 0, new float2(2, 1), out bool loose);
            Program.Check(aligned && Near(snap.x, 2 * snap.y) && !loose && free.Equals(new float2(80, 60)),
                "Draw snaps near an oblique heading without pulling distant points");
            s = new DrawSession();
            s.Add(P(0, 0, 100));
            s.Edit("set-step:1.25");
            s.Edit("height+");
            s.Add(P(192, 0, 100));
            double Hill(double x, double z) => 100 + 5 * Math.Sin(Math.PI * x / 192);
            s.Solve(Hill);
            Program.Check(s.AutoGrade && Near(s.Path.At(0).Z, 100) && Near(s.Path.At(96).Z, 105.625) &&
                Near(s.Path.At(192).Z, 101.25) && NativeFit.TryFit(s.Path, out _, 3),
                "Draw samples hills between placements and applies the bracket step only to the next point");
            s.Edit("finish");
            s.Edit("height-");
            s.Solve(Hill);
            Program.Check(Near(s.Path.At(0).Z, 98.75) && Near(s.Path.At(96).Z, 104.375) && Near(s.Path.At(192).Z, 100),
                "Changing elevation in review shifts the full profile");
            Program.Check(s.CanResetValues, "Draw remembers changed point heights even when the current offset is zero");
            s.Edit("g3");
            s.Edit("reverse");
            s.Edit("intersections-off");
            s.ResetValues();
            s.Solve(Hill);
            Program.Check(!s.CanResetValues && s.Count == 2 && s.Review && s.Eased && s.Intersections && !s.Reverse &&
                s.AutoGrade && Near(s.Path.At(0).Z, 100) && Near(s.Path.At(96).Z, 105) && Near(s.Path.At(192).Z, 100),
                "Draw reset restores terrain heights and keeps the reviewed points and curvature preference");
            var ground = new DrawSession();
            ground.Add(P(0, 0, 100));
            ground.Add(P(384, 0, 100));
            ground.Solve((x, z) => 100 + 4 * Math.Sin(Math.PI * x / 48));
            if (!ground.FitDrawing(6, out var native) || !NativeFit.TryFitDrawing(ground.Path, out var dense, 6))
                throw new Exception("Could not fit terrain comparison");
            Program.Check(ground.GroundDrawing && native.Segments.Count <= 4 &&
                native.Segments.Count < dense.Segments.Count && Near(ground.Path.At(24).Z, 104),
                $"Ground Draw over 384 m of hills uses {native.Segments.Count} courses instead of {dense.Segments.Count} and keeps the sampled profile");
            int rings = 0;
            foreach (bool eased in new[] { false, true })
            foreach (int direction in new[] { -1, 1 })
            foreach (int n in new[] { 3, 4, 6, 11 })
            {
                s = new DrawSession { Eased = eased };
                for (int i = 0; i < n; ++i)
                {
                    double a = 2 * Math.PI * i / n * direction;
                    s.Add(P((float)(125 * Math.Cos(a)), (float)(106 * Math.Sin(a)), (float)(100 + Math.Cos(a) * 2)));
                }
                if (!s.CloseOnRelease(0, false, true) || s.CloseOnRelease(0, true, true) ||
                    s.CloseOnRelease(1, false, true) || s.CloseOnRelease(0, false, false)) throw new Exception("Close gesture");
                var aim = s.ClosingCandidate();
                aim.Solve();
                if (aim.Path == null || s.Closed) throw new Exception("Closing preview changed draft");
                s.Edit("closeRoad");
                s.Solve();
                if (!s.Review || !s.Closed || s.Count != n || s.Path?.Pieces.Count != n)
                    throw new Exception("Closing duplicated the first point");
                var start = s.Path.At(0);
                var end = s.Path.At(s.Path.Length);
                if (!Near(start.X, end.X) || !Near(start.Y, end.Y) || !Near(start.Tx, end.Tx) || !Near(start.Ty, end.Ty) ||
                    !Near(start.Curvature, end.Curvature) || !Near(start.Z, end.Z) || !Near(s.Path.EntryGrade, s.Path.ExitGrade) ||
                    !NativeFit.TryFit(s.Path, out _, 3)) throw new Exception($"Open seam {n} {eased} {direction}");
                if (!s.Back() || s.Review || s.Closed || s.Count != n) throw new Exception("Back deleted a control point");
                rings++;
            }
            Program.Check(rings == 16, "16 closed roads match position, tangent, curvature, height and slope at the seam");
            var host = NetUtils.StraightCurve(new float3(-45, 102, 10), new float3(135, 102, 10));
            Bezier4x3 Cross(float lift, float z = -70) => NetUtils.StraightCurve(
                new float3(0, 102 + lift, z), new float3(0, 102 + lift, 50));
            Program.Check(DrawPoint.CrossesAtGrade(Cross(0), host, out var hit) &&
                Near(hit.x, 2d / 3) && Near(hit.y, .25) &&
                DrawPoint.CrossesAtGrade(Cross(.25f), host, out _) &&
                DrawPoint.CrossesAtGrade(Cross(0, 10), host, out var seam) && Near(seam.x, 0) &&
                !DrawPoint.CrossesAtGrade(Cross(1.25f), host, out _) &&
                !DrawPoint.CrossesAtGrade(Cross(-9), host, out _) &&
                DrawPoint.CrossesAtGrade(NetUtils.StraightCurve(
                    new float3(-50, 102, 5), new float3(50, 102, 15)), host, out _) &&
                !DrawPoint.CrossesAtGrade(Cross(0, 30), host, out _),
                "Draw joins shallow crossings at grade and subdivision seams, leaving bridges and tunnels separate");
            foreach (float degrees in new[] { .1f, 5.7f, 10f, 14f, 15f, 89.9f, 90f, 90.1f, 165f, 170f })
            {
                float angle = math.radians(degrees);
                var centre = new float3(0, 102, 10);
                var arm = new float3(math.cos(angle), 0, math.sin(angle)) * 120;
                bool joined = DrawPoint.CrossesAtGrade(NetUtils.StraightCurve(centre - arm, centre + arm), host,
                    out var crossing, out var skipped);
                if (joined != (degrees > 1) || skipped == joined || !Near(crossing.x, .5))
                    throw new Exception("Draw angle " + degrees + " at " + crossing);
            }
            Program.Check(true, "Draw detects shallow through perpendicular crossings and reports a nearly parallel contact");

            s = new DrawSession();
            s.Add(P(0, 0));
            s.Add(P(0, 150));
            s.Solve();
            var route = NetUtils.StraightCurve(s.First.At, s.Last.At);
            var shallow = NetUtils.StraightCurve(new float3(-.03f, 102, 74), new float3(1.47f, 102, 174));
            Program.Check(DrawPoint.CrossesAtGrade(route, shallow, out var contact) &&
                DrawPoint.NearNode(shallow, MathUtils.Position(shallow, contact.y), false) &&
                DrawPoint.TryCrossingNode(s.Path, shallow.a, contact.x * 150, 10, out var shared) &&
                Near(shared, 74) &&
                !DrawPoint.TryCrossingNode(s.Path, new float3(1, 102, 76), 76, 10, out _) &&
                !DrawPoint.TryCrossingNode(s.Path, new float3(0, 102.25f, 76), 76, 10, out _) &&
                !DrawPoint.TryCrossingNode(s.Path, new float3(0, 102, 4), 6, 10, out _),
                "Draw can reuse a through node across a fit seam without bending the route or adding a short end");

            // The stock roadbed depressed the terrain by about 20 cm in a
            // 150 m drawing. The old fit made multiple 4 m pieces and put a
            // section boundary just 5 m past the actual junction.
            s = new DrawSession();
            s.Add(P(0, 0));
            s.Add(P(0, 150));
            s.Solve((x, z) => 102 - .2 * Math.Max(0, 1 - Math.Abs(z - 70) / 10));
            var junctions = new[] { (at: 70d, height: 102d, radius: 17d) };
            Program.Check(s.Path.At(70).Z < 101.95 &&
                s.FitJunctions(junctions, 10, out var fit) && fit.Segments.Count == 2 &&
                fit.Segments[0].End == 70 && fit.Segments[1].Start == 70 &&
                Near(s.Path.At(70).Z, 102) && Near(s.Path.GradeAt(70), 0),
                "Draw reserves a crossing 5 m from the normal subdivision and ignores the 20 cm roadbed depression");
            foreach (double length in new[] { 80d, 96, 100, 140, 150, 192, 220, 333 })
            foreach (double gap in new[] { 0d, .03, 2, 4, 10 })
            {
                var at = length * .5 + gap;
                s = new DrawSession();
                s.Add(P(0, 0));
                s.Add(P(0, (float)length));
                s.Solve((x, z) => Math.Abs(z - at) < 10 ? 101.75 : 102);
                if (!s.FitJunctions(new[] { (at, 102d, 17d) }, 10, out var pinned))
                    throw new Exception("Intersection fit " + length + " at " + at);
                int ends = 0;
                foreach (var part in pinned.Segments)
                {
                    if (part.End == at) ++ends;
                    else if (Math.Abs(part.End - at) < 17) throw new Exception("Node in junction");
                }
                if (ends != 1 || !Near(s.Path.At(at).Z, 102)) throw new Exception("Junction was not shared");
            }
            Program.Check(true, "40 Draw intersections avoid short stubs at, near and between the normal road splits");
            s = new DrawSession();
            s.Add(P(0, 0));
            s.Add(P(0, 250));
            s.Solve((x, z) => 102);
            var two = new[] { (72d, 102d, 17d), (180d, 102d, 17d) };
            Program.Check(s.FitJunctions(two, 10, out var both) && both.Segments.Count == 4 &&
                both.Segments[0].End == 72 && both.Segments[2].End == 180 &&
                !NativeFit.TryFit(s.Path, out _, 3, requiredNodes: new[] { 72d, 73d }) &&
                !NativeFit.TryFit(s.Path, out _, 3, requiredNodes: new[] { double.NaN }),
                "The standard fit keeps ordinary junctions apart and rejects invalid stations");
            Program.Check(s.FitJunctions(new[] { (72d, 102d, 17d), (73d, 102d, 17d) }, 10, out var close) &&
                close.Segments[0].End == 72 && close.Segments[1].End == 73,
                "Draw submits even closely spaced crossings to the game's preview");

            var street = new HighwaySection
            {
                Id = new Entity { Index = 14 }, Forward = 1, Backward = 0, Axis = host,
                Ends = new Edge { m_Start = new Entity { Index = 20 }, m_End = new Entity { Index = 21 } }
            };
            var side = new DrawPoint(MathUtils.Position(host, .25f), street, station: .25f);
            s = new DrawSession();
            s.Add(P(0, -80));
            s.Add(side);
            s.Solve();
            Program.Check(s.Intersections && s.Review && s.Last.Junction && !s.Last.Extension &&
                side.Allows(false, true) && side.Allows(false, false) && side.Node == Entity.Null &&
                Near(s.Path.Length, 90) && Near(s.Path.At(90).Tx, 0) && Near(s.Path.At(90).Ty, -1),
                "T-junction ends on the street without inheriting its heading or traffic direction");
            s.Edit("intersections-off");
            s.Solve();
            Program.Check(!s.Intersections && !s.Last.Attached && Near(s.Path.Length, 90),
                "Turning off intersections detaches the branch without moving it");
            s.Edit("intersections-on");
            s.Clear();
            var deck = new DrawSession();
            deck.Edit("set-height:12.5");
            deck.Add(P(0, -80));
            deck.Add(new DrawPoint(new float3(0, 114.5f, 10), street, station: .25f));
            Program.Check(deck.Resume(1) && deck.Add(P(0, 100)) && deck.HasInternalContact &&
                deck[1].Junction && deck.Back(), "Resuming from a snapped end retains the contact inside the drawing");
            deck.Edit("intersections-off", _ => 102);
            deck.Solve((x, z) => 102);
            Program.Check(!deck.Last.Attached && Near(deck.Last.Offset, 12.5) &&
                Near(deck.Path.At(45).Z, 114.5) && Near(deck.Path.At(90).Z, 114.5),
                "Disabling intersections on a bridge keeps the whole approach at deck height");
            deck.Clear();
            deck.Defaults(keepIntersections: true);
            Program.Check(!deck.Intersections, "Switching tools keeps the player's Draw intersection choice");
            deck.Defaults();
            Program.Check(deck.Intersections, "Resetting Draw restores intersection creation");
            street.Axis = NetUtils.StraightCurve(new float3(-100, 97, 10), new float3(0, 102, 10));
            var extension = new DrawPoint(street.Axis.d, street, true);
            s.Add(extension);
            s.Add(P(120, 10));
            foreach (string mode in new[] { "autoGrade", "byHeight", "set-grade:-5" })
            {
                s.Edit(mode);
                s.Solve();
                if (!Near(s.Path.EntryGrade, 5) || !Near(extension.ContactGrade(false), -5))
                    throw new Exception("Sloped end lost at Draw contact in " + mode);
            }
            Program.Check(true, "Draw carries the real slope of an open end into terrain, height and grade profiles");
            int checks = 0;
            foreach (bool reverse in new[] { false, true })
            foreach (bool left in new[] { false, true })
            foreach (bool right in new[] { false, true })
            foreach (bool eased in new[] { false, true })
            {
                DrawPoint End(bool start, bool flip)
                {
                    float3 p = new float3(start ? 0 : 300, start ? 96 : 99, start ? 0 : 40);
                    float3 q = p + new float3(start ? -100 : 100, 0, 0);
                    var road = new HighwaySection
                    {
                        Id = new Entity { Index = start ? 3 : 4 },
                        Ends = new Edge { m_Start = new Entity { Index = 10 }, m_End = new Entity { Index = 11 } },
                        Axis = NetUtils.StraightCurve(start != flip ? q : p, start != flip ? p : q),
                        Forward = flip != reverse ? 0 : 2, Backward = flip != reverse ? 2 : 0
                    };
                    return new DrawPoint(p, road, start != flip);
                }
                var a = End(true, left);
                var b = End(false, right);
                s = new DrawSession { Eased = eased };
                s.Add(a);
                s.Add(P(95, 4));
                s.Add(P(198, 33));
                s.Add(b);
                s.Solve();
                if (!s.Review || s.Reverse != reverse || !a.Allows(true, reverse) || b.Allows(false, !reverse) ||
                    !Near(s.Path.At(0).Tx, 1) || !Near(s.Path.At(s.Path.Length).Tx, 1) ||
                    !Near(s.Path.At(s.Path.Length).Z, 99) || !NativeFit.TryFit(s.Path, out _, 4))
                    throw new Exception("Lost a physical road end, heading or travel direction");
                s.Edit("set-rise:3");
                s.Solve();
                if (!Near(s.Path.At(s.Path.Length * .5).Z, 99) || !Near(s.Path.At(s.Path.Length).Z, 99))
                    throw new Exception("Moved a pinned height");
                ++checks;
            }
            Program.Check(checks == 16, "Draw locks both open ends, directions and heights in 16 orientations");
        }
    }
}
