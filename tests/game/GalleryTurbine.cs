// Smoke only. Charlotte I-85 / I-485. The reference gives plan-view
// stations, not traffic counts or grades. One unit in the survey is 0.63 m.
using System;
using Colossal.Mathematics;
using Game.Tools;
using Noodle.Core;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class MapSmokeTest
    {
        private void GalleryTurbine()
        {
            var centre = GalleryPoint(1, 480, 270);
            // Clockwise in the map plane, starting with I-485 southeast.
            var a = math.normalize(new float2(694, 1000));
            var b = math.normalize(new float2(-807, 1000));
            var directions = new[] { a, b, -a, -b };
            LanePose At(double x, double y, double h, double tx, double ty) =>
                new LanePose(centre.x + (x - 886) * .63, -centre.z + (y - 1042) * .63, centre.y + h, tx, ty);
            float3 Point(LanePose p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
            void Add(int lanes, Bezier4x3 curve, float3? start = null, float3? end = null)
            {
                GalleryAdd(lanes, curve);
                var c = courses[courses.Count - 1];
                c.m_StartPosition.m_Position = start ?? curve.a;
                c.m_EndPosition.m_Position = end ?? curve.d;
                c.m_StartPosition.m_Flags |= CoursePosFlags.DisableMerge;
                c.m_EndPosition.m_Flags |= CoursePosFlags.DisableMerge;
                courses[courses.Count - 1] = c;
            }
            var outgoing = new LanePose[4];
            var returning = new LanePose[4];
            var wide = tool.Highways.Stock(4);
            var half = tool.Highways.Stock(2);
            // The first exit carries both turns. Keep the inner two lanes
            // straight and peel the outer pair away on a short parallel ramp.
            for (int i = 0; i < 4; i++)
            {
                var d = directions[i];
                LanePose Main(double s, double offset, double h = 0) =>
                    new LanePose(centre.x + s*d.x - offset*d.y, -centre.z + s*d.y + offset*d.x,
                        centre.y + h, d.x, d.y);
                double median = 2 + wide.Width * .5;
                double through = median + ParallelFork.ThroughOffset(wide.Width, half.Width, true);
                double exit = new[] { 340, 428, 382, 414 }[i];
                double entry = new[] { 467, 425, 491, 450 }[i];
                const double taper = 108, run = 80, lead = taper + run;
                double lo = -exit - lead, hi = entry + lead;
                void Straight(int n, LanePose start, LanePose end, float3? from = null, float3? to = null)
                {
                    if (!ConnectSolver.TrySolve(start, end, out var straight, straight: true) ||
                        !NativeFit.TryFit(straight.WithVertical(VerticalCurve.Between(start.Z, end.Z, straight.Length)),
                            out var fit)) throw new InvalidOperationException("Turbine mainline");
                    for (int j = 0; j < fit.Segments.Count; j++)
                        Add(n, RoadPlan.Cubic(fit.Segments[j], false), j == 0 ? from : null,
                            j == fit.Segments.Count - 1 ? to : null);
                }
                Straight(4, Main(-874, median), Main(lo, median));
                Straight(4, Main(hi, median), Main(874, median));
                double deck = (i & 1) == 0 ? 11 : 0;
                double[] stations = { lo, -340, -194, -143, -88, -32, 32, 88, 143, 194, 340, hi };
                LanePose Through(double s) => Main(s, through, Math.Abs(s) <= 194 ? deck : 0);
                for (int k = 1; k < stations.Length; k++)
                    Straight(2, Through(stations[k - 1]), Through(stations[k]),
                        k == 1 ? Point(Main(lo, median)) : (float3?)null,
                        k == stations.Length - 1 ? Point(Main(hi, median)) : (float3?)null);
                LanePose Pair(bool on)
                {
                    int sign = on ? -1 : 1;
                    double s = on ? hi : lo;
                    double near = ParallelFork.ConnectorOffset(ParallelFork.OutsideLane(wide.DrivingOffsets, true),
                        half.DrivingOffsets, true);
                    double far = ParallelFork.BranchOffset(wide.Width, half.Width, half.Width, 0, true);
                    var start = Main(s, median + near);
                    var node = Point(Main(s, median));
                    var p = new LanePose(start.X, start.Y, start.Z, sign*d.x, sign*d.y);
                    if (!ParallelFork.TryCreate(p, sign * (far - near), taper, run, 0, 0,
                        out var fork, 0, true)) throw new InvalidOperationException("Turbine fork");
                    for (int j = 0; j < fork.Segments.Count; j++)
                        Add(2, RoadPlan.Cubic(fork.Segments[j], on),
                            j == 0 && !on ? node : (float3?)null, j == 0 && on ? node : (float3?)null);
                    parallelRuns.Add(courses[courses.Count - 1].m_Curve);
                    var end = fork.Path.At(fork.Path.Length);
                    return new LanePose(end.X, end.Y, end.Z, d.x, d.y);
                }
                outgoing[i] = Pair(false);
                returning[i] = Pair(true);
            }

            // Fit survey points with Noodle's Smooth solver. The heights
            // and intervals between picks keep piers off the lower pavement.
            void Route(int lanes, LanePose from, LanePose to, int side, params (int x, int y, double h)[] picks)
            {
                LanePose Mouth(LanePose node, int sign)
                {
                    if (side == 0) return node;
                    var origin = ForkSolver.Offset(node, side * 2);
                    // Keep the inner lane tangent where the pair still touches
                    // the mainline. Only the outside lane turns away here.
                    bool close = sign > 0 || node.Equals(returning[0]);
                    double degrees = close ? (side > 0 ? 9 : 0) : side * 5;
                    double heading = Math.Atan2(node.Ty, node.Tx) + sign * degrees * Math.PI / 180;
                    return new LanePose(origin.X, origin.Y, origin.Z, Math.Cos(heading), Math.Sin(heading));
                }
                var knots = new LanePose[picks.Length + 2];
                knots[0] = Mouth(from, 1);
                knots[knots.Length - 1] = Mouth(to, -1);
                for (int k = 0; k < picks.Length; ++k)
                {
                    var q = picks[k];
                    knots[k+1] = At(q.x, q.y, q.h, 1, 0);
                }
                for (int k = 1; k < knots.Length - 1; ++k)
                {
                    var p = knots[k];
                    double angle = Math.Atan2(knots[k+1].Y - knots[k-1].Y, knots[k+1].X - knots[k-1].X);
                    knots[k] = new LanePose(p.X,p.Y,p.Z,Math.Cos(angle),Math.Sin(angle));
                }
                if (!ThroughSolver.TrySmooth(knots, 0, true, false, 0, 0, out var segments, out _, smoothing: 120))
                    throw new InvalidOperationException("Turbine turn at " + picks[0]);
                for (int j = 0; j < segments.Length; j++)
                    Add(lanes, RoadPlan.Cubic(segments[j], false),
                        j == 0 ? Point(from) : (float3?)null, j == segments.Length - 1 ? Point(to) : (float3?)null);
            }

            // Three of the receiving roads bend for some distance before
            // joining their through lanes. The west and east sides are unequal.
            var join = new[] { returning[0], At(604, 984, 0, 0, 1),
                At(829, 589, 0, -.94, -.34), At(1230, 996, 0, .08, -1) };
            Route(2, join[1], returning[1], 0, (603,1115,0), (590,1243,0), (556,1362,0), (501,1461,0));
            Route(2, join[2], returning[2], 0, (715,546,0), (609,496,0), (534,450,0));
            Route(2, join[3], returning[3], 0, (1240,863,0), (1258,731,0), (1294,616,0));

            // The four short turns follow the perimeter.
            Route(1, outgoing[0], join[1], 1, (581,733,0), (593,845,0));
            Route(1, outgoing[1], join[2], 1, (1179,566,0), (1072,613,0), (946,616,0));
            Route(1, outgoing[2], join[3], 1, (1218,1374,0), (1217,1260,0), (1227,1146,0), (1232,1067,0));
            Route(1, outgoing[3], join[0], 1, (622,1509,0), (754,1488,0), (891,1498,0),
                (1024,1526,0), (1120,1558,0), (1200,1605,0));

            // The four left turns weave across the centre of the interchange.
            Route(1, outgoing[0], join[3], -1, (610,708,5), (655,783,9.5), (695,901,11.5),
                (703,1022,11.5), (722,1135,11), (793,1227,10.7), (880,1268,8.5),
                (957,1283,3.8), (1068,1264,0), (1140,1220,0), (1185,1138,0), (1211,1061,0));
            Route(1, outgoing[1], join[0], -1, (1186,604,0), (1092,700,0), (1016,760,0),
                (916,816,0), (815,849,0), (724,917,0), (678,998,3), (660,1090,8),
                (685,1204,11), (741,1278,11), (849,1339,10), (957,1379,8),
                (1058,1428,6), (1148,1510,1), (1220,1589,0));
            Route(1, outgoing[2], join[1], -1, (1191,1419,1.8), (1132,1322,6.8), (1103,1225,11),
                (1104,1121,11.5), (1119,998,11), (1102,878,11), (1029,785,11),
                (939,732,9), (843,716,4.7), (752,746,0), (663,813,0), (620,896,0));
            Route(1, outgoing[3], join[2], -1, (587,1463,0), (679,1364,0),
                (772,1284,0), (855,1234,0), (931,1201,0), (1032,1154,0),
                (1119,1076,1.5), (1164,972,7), (1152,853,10.5), (1080,753,10.5),
                (996,685,5.5), (887,626,0));
        }
    }
}
