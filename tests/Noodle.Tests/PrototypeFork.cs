using System;
using System.Collections.Generic;
using Noodle.Core;
using static Noodle.Core.ForkSolver;
using static System.Math;

namespace Noodle.Tests
{
    // Replay the split and divide fixtures from the curved-parent prototype.
    // The game's ParallelFork has a straight run and a level junction instead.
    internal static class PrototypeFork
    {
        // Only the curved-parent prototype splices raw offsets between fitted
        // pieces. Its reference data estimates curvature from nearby tangents.
        internal static LanePose Sample(ConnectPath path, double d)
        {
            d = Min(d, path.Length);
            var p = path.At(d);
            foreach (var c in path.Pieces)
                if (d >= path.StationAt(c.First) && d <= path.StationAt(c.Last)) return p;
            double step = Min(1.9, path.Length / 5);
            double centre = Max(step, Min(path.Length - step, d));
            var a = path.At(centre - step);
            var b = path.At(centre + step);
            double turn = Atan2(a.Tx * b.Ty - a.Ty * b.Tx, a.Tx * b.Tx + a.Ty * b.Ty);
            return new LanePose(p.X, p.Y, path.Height(d), p.Tx, p.Ty, turn / (2 * step));
        }

        internal static LanePose Along(ConnectPath parent, double station)
        {
            double d = Max(0, Min(parent.Length, station));
            var p = parent.At(d);
            double extra = station - d;
            return extra == 0 ? p : new LanePose(p.X + p.Tx * extra, p.Y + p.Ty * extra,
                p.Z + extra * parent.GradeAt(d) / 100, p.Tx, p.Ty);
        }

        private static void Parallel(List<LanePose> points, Func<double, LanePose> parent,
            double start, double length, double offset)
        {
            if (length <= 1e-7) return;
            int n = Max(4, (int)Ceiling(length / .8));
            for (int i = 1; i <= n; ++i) points.Add(Offset(parent(start + length * i / n), offset));
        }

        private static double Length(List<LanePose> points)
        {
            double length = 0;
            for (int i = 1; i < points.Count; ++i) length += points[i].DistanceTo(points[i - 1]);
            return length;
        }

        internal static bool TrySplit(Func<double, LanePose> parent, double startOffset, double parallelOffset,
            double run, double gap, double forward, double outward, double grade, bool level,
            out ConnectPath ramp, out double mark, double throat = 0)
        {
            ramp = null;
            mark = 0;
            int side = Sign(parallelOffset);
            double lead = Min(run * .66, Max(66, Min(140, 46 + gap * 4)));
            double turn = throat > 0 ? Atan2(2 * Abs(parallelOffset - startOffset), lead + throat) : 0;
            var start = Offset(parent(0), startOffset, side * turn, throat > 0);
            var merge = Offset(parent(lead), parallelOffset);
            var depart = Offset(parent(run), parallelOffset);
            var end = Offset(parent(run + forward), parallelOffset + side * outward,
                side * 1.65 * Atan2(outward, forward), true);
            var points = new List<LanePose>();
            var pieces = new List<Clothoid>();
            bool Straight(LanePose a, LanePose b)
            {
                if (!ConnectSolver.TrySolve(a, b, out var line, straight: true)) return false;
                int first = Max(0, points.Count - 1);
                for (int i = points.Count == 0 ? 0 : 1; i < line.Points.Count; ++i) points.Add(line.Points[i]);
                pieces.Add(new Clothoid(0, 0, a.DistanceTo(b), first, points.Count - 1));
                return true;
            }
            if (throat > 0)
            {
                double length = throat / Cos(turn);
                var first = new LanePose(start.X + length * start.Tx, start.Y + length * start.Ty,
                    start.Z, start.Tx, start.Ty);
                if (!Straight(start, first)) return false;
                start = first;
            }
            if (!ConnectSolver.AppendFit(start, merge, points, pieces, false, throat > 0 ? .33 : .234)) return false;
            if (throat == 0) Parallel(points, parent, lead, run - lead, parallelOffset);
            else if (!Straight(merge, depart)) return false;
            mark = Length(points);
            if (!ConnectSolver.AppendFit(depart, end, points, pieces, false, .29)) return false;
            double total = Length(points);
            double blend = Min(18, Min(mark * .12, (total - mark) * .65));
            var profile = level ? new VerticalCurve(start.Z, new[] { 0d, mark - blend, mark + blend, total },
                new[] { grade, grade, 0, 0 }) : null;
            ramp = new ConnectPath(points, pieces, start.Z, profile?.End ?? start.Z + grade * total / 100,
                grade, vertical: profile);
            return true;
        }

        internal static bool TryCarriageway(Func<double, LanePose> parent, int side, double startOffset,
            double endOffset, double run, double total, double grade, out ConnectPath path)
        {
            path = null;
            double change = Min(run, total);
            var start = Offset(parent(0), side * startOffset);
            var end = Offset(parent(change), side * endOffset);
            var points = new List<LanePose>();
            var pieces = new List<Clothoid>();
            if (!ConnectSolver.AppendFit(start, end, points, pieces, false, .24)) return false;
            Parallel(points, parent, change, total - change, side * endOffset);
            path = new ConnectPath(points, pieces, start.Z, start.Z + grade * Length(points) / 100, grade);
            return true;
        }
    }
}
