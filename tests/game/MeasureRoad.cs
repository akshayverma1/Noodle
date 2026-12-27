// Smoke build only. Measure the actual edge centrelines after network regeneration.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal static class MeasureRoad
    {
        // Measure the two built-in transitions between the crossing stations.
        // The approach bends outside these stations have their own ratio.
        internal static double CheckSpiral(ConnectPath path, int percent)
        {
            var loop = path?.Crossing ?? throw new InvalidOperationException("Expected a loop for the spiral check.");
            // The loop solver shortens the transitions at shallow crossings.
            double expected = Math.Min(percent / 100.0, .82 * loop.CrossingAngle) * loop.Radius;
            int count = 0;
            double length = 0;
            for (int i = 0; i < path.Pieces.Count; ++i)
            {
                var piece = path.Pieces[i];
                if (piece.Start == piece.End) continue;
                double middle = path.EndStation(i) - piece.Length * .5;
                if (middle <= loop.First || middle >= loop.Second) continue;
                length = piece.Length;
                if (Math.Abs(length - expected) > 1e-6)
                    throw new InvalidOperationException($"Requested {percent}% spiral. Expected {expected:F4} m, got {length:F4} m.");
                ++count;
            }
            if (count != 2) throw new InvalidOperationException($"Expected two loop spirals, found {count}.");
            return length;
        }

#if NOODLE_SMOKE
        internal static string Compare(EntityManager em, Entity approach, Entity departure, RoadPlan plan)
        {
            var chain = RouteProbe.Chain(em, approach, departure);
            var built = new List<Bezier4x3>();
            for (int i = 2; i < chain.Count - 1; i += 2)
            {
                var edge = em.GetComponentData<Edge>(chain[i]);
                var curve = em.GetComponentData<Curve>(chain[i]).m_Bezier;
                built.Add(edge.m_Start == chain[i - 1] ? curve : MathUtils.Invert(curve));
            }

            // The prefab can require courses submitted B-to-A even when traffic runs A-to-B.
            var submitted = new List<Bezier4x3>();
            var start = plan.Reference.At(0);
            double DistanceSq(float3 p) => (p.x - start.X) * (p.x - start.X) + (p.z + start.Y) * (p.z + start.Y);
            int last = plan.Courses.Length - 1;
            bool reverse = DistanceSq(plan.Courses[last].m_Curve.d) < DistanceSq(plan.Courses[0].m_Curve.a);
            for (int i = 0; i <= last; ++i)
                submitted.Add(reverse ? MathUtils.Invert(plan.Courses[last - i].m_Curve) : plan.Courses[i].m_Curve);

            return $"Centreline maxima vs reference ({plan.Reference.Length:F3} m), sampled every <=0.25 m: " +
                $"submitted {Measure(plan.Reference, submitted)}, built {Measure(plan.Reference, built)}";
        }

#endif
        // Measure both sides of every join, even when the game changes the segment count.
        // Promote the actual float control points before differentiating to avoid cancellation.
        internal static string Measure(ConnectPath reference, List<Bezier4x3> curves)
        {
            double plan = 0, height = 0, angle = 0, curvature = 0, gap = 0, previous = 0;
            double[] stations = new double[reference.Points.Count];
            for (int i = 1; i < stations.Length; ++i)
            {
                var u = reference.Points[i - 1];
                var v = reference.Points[i];
                stations[i] = stations[i - 1] + math.length(new double2(v.X - u.X, v.Y - u.Y));
            }

            for (int i = 0; i < curves.Count; ++i)
            {
                var curve = curves[i];
                if (i > 0) gap = Math.Max(gap, math.distance(curves[i - 1].d, curve.a));
                double3 a = curve.a, b = curve.b, c = curve.c, d = curve.d;
                double3 ab = b - a, bc = c - b, cd = d - c;
                // The derivative lies in the convex hull of 3*ab, 3*bc and 3*cd.
                double maxSpeed = 3 * Math.Max(math.length(ab), Math.Max(math.length(bc), math.length(cd)));
                int n = Math.Max(1, (int)Math.Ceiling(maxSpeed / 0.25));
                for (int j = 0; j <= n; ++j)
                {
                    double t = (double)j / n, s = 1 - t;
                    double3 p = s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
                    double2 v = 3 * (s * s * ab + 2 * s * t * bc + t * t * cd).xz;
                    double2 acc = 6 * (s * (bc - ab) + t * (cd - bc)).xz;
                    double speed = math.length(v);
                    if (!(speed > 1e-8)) throw new InvalidOperationException("Undefined centreline tangent.");
                    double k = (v.y * acc.x - v.x * acc.y) / (speed * speed * speed);
                    double station = i == 0 && j == 0 ? 0 : i == curves.Count - 1 && j == n
                        ? reference.Length : Project(reference.Points, stations, p.x, -p.z, previous);
                    previous = station;
                    var q = reference.At(station);
                    plan = Math.Max(plan, math.length(new double2(p.x - q.X, -p.z - q.Y)));
                    height = Math.Max(height, Math.Abs(p.y - q.Z));
                    double heading = Math.Atan2(v.x * q.Ty + v.y * q.Tx, v.x * q.Tx - v.y * q.Ty);
                    angle = Math.Max(angle, Math.Abs(heading) * 180 / Math.PI);
                    curvature = Math.Max(curvature, Math.Abs(k - q.Curvature));
                }
            }
            string summary = $"[{curves.Count} cubics, plan {plan:F5} m, height {height:F5} m, " +
                $"heading {angle:F5} deg, curvature {curvature:F7} /m, join gap {gap:F5} m]";
            // Include small allowances for Unity float coordinates and the
            // independent projection onto the solver's sampled centreline.
            if (!(curves.Count > 0 && plan <= .035 && height <= .045 && angle <= .17 &&
                curvature <= .0005 && gap <= .002))
                throw new InvalidOperationException("Centreline outside tolerance " + summary);
            return summary;
        }

        // ConnectPath.At interpolates linearly in plan. Project onto those same segments,
        // avoiding any assumption that the game's Bezier t is proportional to station.
        // Samples are at most 25 cm apart, including at segment boundaries. Use
        // continuity to disambiguate coincident plan locations on a crossover.
        // Height and heading remain independent measurements, never tie breakers.
        internal static double Project(IReadOnlyList<LanePose> points, double[] stations, double x, double y, double previous)
        {
            double best = double.PositiveInfinity, station = 0;
            int start = Array.BinarySearch(stations, previous - .10);
            for (int i = Math.Max(1, start < 0 ? ~start : start); i < points.Count; ++i)
            {
                if (stations[i - 1] > previous + .5) break;
                var a = points[i - 1];
                var b = points[i];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double size = dx * dx + dy * dy;
                if (size == 0) continue;
                double t = math.clamp(((x - a.X) * dx + (y - a.Y) * dy) / size, 0, 1);
                double candidate = math.lerp(stations[i - 1], stations[i], t);
                if (candidate < previous - .1 || candidate > previous + .5) continue;
                double ex = x - a.X - t * dx, ey = y - a.Y - t * dy;
                double distance = ex * ex + ey * ey;
                if (distance >= best) continue;
                best = distance;
                station = candidate;
            }
            if (double.IsInfinity(best)) throw new InvalidOperationException("No continuous projection onto the preview.");
            return station;
        }
    }
}
