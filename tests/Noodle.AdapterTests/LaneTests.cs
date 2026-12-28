using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Colossal.Mathematics;
using Noodle.Mod;
using Unity.Mathematics;
using Piece = Noodle.Mod.HighwayLanes.Piece;
using static Noodle.AdapterTests.Program;

namespace Noodle.AdapterTests
{
    internal static class LaneTests
    {
        internal static Piece Line(float x0, float x1, float z, float t0 = 0, float t1 = 1)
        {
            float3 a = new float3(x0, 1 + t0, z), d = new float3(x1, 1 + t1, z);
            var curve = new Bezier4x3(a, math.lerp(a, d, 1f / 3), math.lerp(a, d, 2f / 3), d);
            return new Piece(curve, new float2(t0, t1));
        }

        private static void RampGuides()
        {
            // Deliberately shuffle both lanes and halves. The tick at the
            // cut and all highlighted curves should be on the same arm.
            var section = new HighwaySection();
            foreach (float z in new[] { -4f, 8f, 4f, -8f, 0f })
            {
                section.Snapshot.Add(Line(0, 100, z, .5f, 1));
                section.Snapshot.Add(Line(-100, 0, z, 0, .5f));
                section.Snapshot.Add(Line(100, -100, z + 25, 1, 0));
            }
            var pick = new HighwayPick { First = section, Direction = new float2(1, 0),
                T = .75f, FromEnd = true, Interior = true, Position = new float3(50, 1.75f, 0) };
            var guides = new List<Bezier4x3>();
            var offset = pick.LaneCentre(true, true, 2, guides);
            Check(math.abs(offset - 6) < .001 && guides.Count == 4 && guides[0].a.z == -8 &&
                guides[2].a.z == -4 && math.abs(guides[0].d.x - 50) < .001 && guides[1].a.x == -100,
                "Two-lane exit highlights only the outer pair up to the cut");
            guides.Clear();
            var entry = pick.AsRamp(true);
            offset = entry.LaneCentre(false, false, 1, guides);
            Check(math.abs(offset + 8) < .001 && guides.Count == 1 && guides[0].a.z == -8 &&
                math.abs(guides[0].a.x - 50) < .001 && guides[0].d.x == 100,
                "Right-hand entry highlights lane five downstream of the cut");
            pick.T = .5f;
            pick.Position = new float3(0, 1.5f, 0);
            foreach (bool entering in new[] { true, false })
            {
                guides.Clear();
                var ramp = pick.AsRamp(entering);
                offset = ramp.LaneCentre(!entering, entering, 1, guides);
                Check(math.abs(offset - (entering ? 8 : -8)) < .001 && guides.Count == 1 &&
                    guides[0].a.z == 8 && guides[0].a.x == (entering ? 0 : -100) &&
                    guides[0].d.x == (entering ? 100 : 0), "Left ramp selects the correct half at the seam");
            }
            guides.Clear();
            var reverse = new HighwayPick { First = section, Direction = new float2(-1, 0),
                FromEnd = false, T = 0, Position = new float3(-100, 1, 0) };
            offset = reverse.LaneCentre(true, true, 1, guides);
            Check(math.abs(offset - 33) < .001 && guides.Count == 1 && guides[0].a.z == 33 &&
                guides[0].d.x == -100, "Opposite traffic selects its own outside lane");
        }

        private static void OpenHighwayGroups()
        {
            var connector = new HighwayCatalog.Entry { Lanes = 2, ForwardOffsets = new[] { -2f, 2f } };
            var axis = Line(0, 100, 0).Curve;
            foreach (bool inverted in new[] { false, true })
            foreach (bool start in new[] { false, true })
            {
                Piece Lane(float z) => inverted ? Line(96, 4, z, 1, 0) : Line(4, 96, z);
                var pieces = new[] { Lane(-2), Lane(6), Lane(-6), Lane(2) };
                var end = start ? axis.a : axis.d;
                Check(HighwayLanes.TryFromCurves(default, end, true, true, pieces, out var wide, out _) &&
                    wide.Count == 4, "Pick four-lane open end");
                Check(HighwayLanes.TryFromCurves(default, end, true, true, new[] { Lane(-2), Lane(2) },
                    out var narrow, out _) && narrow.OpenGroup(1, connector, wide) == 0 && narrow.OpenGroup(2, connector, wide) == 0,
                    "Either narrow pick supplies both connector lanes");
                for (int lane = 1; lane <= 4; ++lane)
                {
                    int first = lane == 1 ? 0 : lane == 4 ? 2 : 1;
                    Check(wide.OpenGroup(lane, connector, narrow) == first, "Contiguous lane pair at the wider end");
                    var mouth = wide.OpenMouth(axis, lane, connector.DrivingOffsets, out var contact);
                    float sign = inverted ? 1 : -1;
                    Check(math.distance(contact, end + new float3(0, 0, sign * (4 * lane - 10))) < .001,
                        "Keep the clicked lane at the physical end of the highway");
                    for (int i = 0; i < 2; ++i)
                        Check(math.abs(mouth.z + sign * connector.DrivingOffsets[i] - wide.Curve(first + i + 1).a.z) < .001,
                            "Both connector lanes align in driving order");
                }
                Check(!wide.OpenGroup(4, new HighwayCatalog.Entry { Lanes = 1 }, narrow).HasValue &&
                    !wide.OpenGroup(4, new HighwayCatalog.Entry { Lanes = 2, Back = 1 }, narrow).HasValue &&
                    !narrow.OpenGroup(2, connector, narrow).HasValue,
                    "Single-lane, two-way and equal-width connections keep individual lane picks");
            }
        }

        internal static void RoundStubAuto(HighwayLanes stub, bool first)
        {
            var catalog = new HighwayCatalog();
            var main = new HighwayCatalog.Entry { Index = 1, Highway = true, Lanes = 2, Back = 2 };
            var pair = new HighwayCatalog.Entry { Index = 2, Highway = true, Lanes = 2 };
            ((List<HighwayCatalog.Entry>)catalog.Entries).AddRange(new[] { main, pair });
            Piece Lane(float z) => first ? Line(100, 300, z) : Line(300, 100, z);
            var lanes = new[] { Lane(18), Lane(22) };
            Check(HighwayLanes.TryFromCurves(new Unity.Entities.Entity { Index = 74 }, new float3(200, 1, 18),
                true, true, lanes, out var other, out _), "Pick a two-lane one-way highway beside a rounded stub");
            var session = new ConnectSession(fitAtContacts: true);
            session.Pick(first ? stub : other);
            session.Pick(first ? other : stub);
            var a = first ? main : pair;
            var b = first ? pair : main;
            Check(session.B != null && catalog.Connector(session, a, b) == main,
                "Auto continues the four-lane two-way highway from a rounded stub in either pick order");
            session.ChooseConnector(pair, a, b);
            Check(catalog.Connector(session, a, b) == pair, "Manual choice overrides rounded stub continuation");
            session.ChooseConnector(null, a, b);
            Check(catalog.Connector(session, a, b) == main, "Returning to Auto restores the rounded stub's main road");
            var moved = stub.DragStub(new float3(0, 2, first ? 2 : -2));
            session.Reposition(moved, first);
            Check((first ? session.LaneA : session.LaneB) == 2 && stub.NearestLane == 1 &&
                moved.JunctionNode == stub.JunctionNode && !session.ReverseStub(first),
                "A sideways drag moves the selection to another lane on the same arm");
            session.Edit(first ? "reverseA" : "reverseB");
            Check(session.ReverseStub(first) && (first ? session.LaneA : session.LaneB) == 2,
                "Flipping the curve keeps the selected lane at the rounded end");
        }

        // Keep assembly resolution in Main ahead of JIT compilation of game types.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Run()
        {
            var laneType = new Game.Prefabs.CarLaneData();
            Check(!HighwayLanes.AllowsPersonalCars(laneType), "A lane without car access is not a driving lane");
            laneType.m_RoadTypes = Game.Net.RoadTypes.Car;
            Check(HighwayLanes.AllowsPersonalCars(laneType), "An unrestricted road lane carries private cars");
            laneType.m_RestrictedCarTypes = Game.Vehicles.CarTypes.PersonalCar;
            Check(!HighwayLanes.AllowsPersonalCars(laneType), "Personal-car restrictions override road access");
            RampGuides();
            OpenHighwayGroups();
            foreach (bool inverted in new[] { false, true })
            foreach (bool start in new[] { false, true })
            {
                var pieces = new List<Piece>();
                foreach (int z in new[] { 4, -4, 0 })
                    pieces.Add(inverted ? Line(96, 4, z, 1, 0) : Line(4, 96, z));
                var laneEnd = new float3(start ? 4 : 96, 0, 0);
                Check(HighwayLanes.TryFromCurves(default, laneEnd, true, true, pieces, out var atEnd, out _),
                    "Pick trimmed highway end");
                for (int lane = 1; lane <= 3; lane++)
                {
                    var axis = Line(0, 100, 0).Curve;
                    var actual = atEnd.OpenMouth(axis, lane, new[] { 0f }, out var contact);
                    float z = (2 - lane) * 4 * (inverted ? -1 : 1);
                    var expected = new float3(start ? 0 : 100, start ? 1 : 2, z);
                    Check(math.distance(actual, expected) < .001f && contact.Equals(actual),
                        $"Loop uses lane {lane} at {(start ? "start" : "end")}, inverted {inverted}");
                    var full = atEnd.OpenMouth(axis, lane, new[] { -4f, 0, 4 }, out contact);
                    Check(math.abs(full.z) < .001 && math.distance(contact, expected) < .001f,
                        "Equal-width connector aligns the selected driving lane");
                }
            }
            var lanes = new[] { Line(-300, 0, -4), Line(-300, 0, 4), Line(-300, 0, 0) };
            var hit = new float3(-6, 2, 0.2f);
            Check(HighwayLanes.TryFromCurves(default, hit, false, true, lanes, out var road, out _)
                && road.Count == 3 && road.NearestLane == 2 && road.Station == 1
                && road.Pose(1).Y == -4 && road.Pose(3).Y == 4 && road.Pose(2).Tx == 1
                && road.Pose(3).Z == 2, "Driver-left lane order, free-end snap and elevation");
            Check(road.SnapDistance(new float3(8, 2, 0), true) == HighwayLanes.SnapMetres &&
                road.SnapDistance(new float3(9, 2, 0), true) > HighwayLanes.SnapMetres &&
                road.SnapDistance(new float3(8, 2, 0), false) > HighwayLanes.SnapMetres,
                "An approach from grass snaps only to the correct open end within 8 m");

            Check(HighwayLanes.TryFromCurves(default, hit, false, false, lanes, out road, out _)
                && Math.Abs(road.Pose(1).X + 6) < 0.01 && Math.Abs(road.Station - 0.98) < 0.001
                && road.Pose(1).X == road.Pose(3).X, "Stable station without snapping to a shared end");

            var reverse = new[] { Line(20, -300, -4, 1, 0), Line(20, -300, 4, 1, 0), Line(20, -300, 0, 1, 0) };
            Check(HighwayLanes.TryFromCurves(default, new float3(18, 2, 4), false, true, reverse, out road, out _)
                && road.Station == 1 && road.NearestLane == 3 && road.Pose(1).Y == 4
                && road.Pose(2).Tx == -1, "Reversed edge and lane direction");

            var twoWay = new[] { lanes[0], reverse[2] };
            Check(HighwayLanes.TryFromCurves(default, new float3(-50, 0, .1f), true, true, twoWay, out road, out _) &&
                road.Count == 1 && road.Opposite == 1 && road.Reversed && road.Pose(1).Tx < 0,
                "Two-way pick uses the nearest lane's direction");
            var both = new[] { Line(-300, 0, -2, 0, 1), Line(0, -300, 2, 1, 0) };
            Check(HighwayLanes.TryFromCurves(default, new float3(0, 0, 1), true, true, both, out road, out _, true) &&
                !road.Reversed && road.Station == 1 && !road.Along && road.Opposite == 1,
                "Free A on a two-way road snaps to traffic leaving the end");
            Check(HighwayLanes.TryFromCurves(default, new float3(0, 0, -1), true, true, both, out road, out _, false) &&
                road.Reversed && road.Station == 1, "Free B takes the accepting direction");

            var split = new[] { Line(-100, 0, 0, 0, 0.5f), Line(0, 100, 0, 0.5f, 1) };
            Check(HighwayLanes.TryFromCurves(default, new float3(50, 2, 0), true, true, split, out road, out _)
                && road.Count == 1 && Math.Abs(road.Station - 0.75f) < 0.001, "Two cubics form one lane");
            Check(!HighwayLanes.TryFromCurves(default, default, true, true, new[] { split[0] }, out _, out _),
                "Reject a lane drop");
            var gap = new[] { split[0], Line(5, 100, 0, 0.5f, 1) };
            Check(!HighwayLanes.TryFromCurves(default, default, true, true, gap, out _, out _),
                "Reject disconnected lane halves");
            var converging = Line(-100, 0, 4, 0, 0.5f).Curve;
            converging.d = split[0].Curve.d;
            var merge = new[] { split[0], new Piece(converging, split[0].Delta), split[1], Line(0, 100, 4, 0.5f, 1) };
            Check(!HighwayLanes.TryFromCurves(default, new float3(-50, 1, 0), true, true, merge, out _, out _),
                "Reject ambiguous continuations even with matching lane counts");

            var corner = new Bezier4x3(new float3(0, 0, 0), new float3(10, 0, 0),
                new float3(20, 0, -10), new float3(20, 0, -20));
            var right = new[] { new Piece(corner, new float2(0, 1)) };
            Check(HighwayLanes.TryFromCurves(default, default, true, true, right, out road, out _)
                && Math.Abs(road.Pose(1).Curvature - 1.0 / 15) < 1e-7, "Positive right turn in plan coordinates");
            var left = new[] { new Piece(MathUtils.Invert(corner), new float2(1, 0)) };
            Check(HighwayLanes.TryFromCurves(default, default, true, true, left, out road, out _)
                && Math.Abs(road.Pose(1).Curvature + 1.0 / 15) < 1e-7, "Negative left turn in plan coordinates");
        }
    }
}
