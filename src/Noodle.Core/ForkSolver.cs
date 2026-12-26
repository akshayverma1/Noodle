using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    // The parent can be an interpolated prototype alignment, a measured game
    // edge, or its tangent extension. Positive offset is to the driver's right.
    public static class ForkSolver
    {
        public static LanePose Along(ConnectPath parent, double station)
        {
            double d = Max(0, Min(parent.Length, station));
            var p = parent.At(d);
            double extra = station - d;
            return extra == 0 ? p : new LanePose(p.X + p.Tx * extra, p.Y + p.Ty * extra,
                p.Z + extra * parent.GradeAt(d) / 100, p.Tx, p.Ty);
        }

        public static LanePose Offset(LanePose p, double offset, double turn = 0, bool straight = false)
        {
            double scale = Max(.2, 1 - offset * p.Curvature);
            return new LanePose(p.X - p.Ty * offset, p.Y + p.Tx * offset, p.Z,
                p.Tx * Cos(turn) - p.Ty * Sin(turn), p.Ty * Cos(turn) + p.Tx * Sin(turn),
                straight ? 0 : p.Curvature / scale, straight ? 0 : p.CurvatureRate / (scale * scale * scale));
        }

        private sealed class Builder
        {
            private readonly List<LanePose> points = new List<LanePose>();
            private readonly List<Clothoid> pieces = new List<Clothoid>();
            internal double Length { get; private set; }

            private void Add(LanePose p)
            {
                if (points.Count > 0) Length += p.DistanceTo(points[points.Count - 1]);
                points.Add(p);
            }

            internal void Append(ConnectPath path)
            {
                int start = Max(0, points.Count - 1);
                foreach (var c in path.Pieces)
                    pieces.Add(new Clothoid(c.Start, c.End, c.Length, c.First + start, c.Last + start,
                        c.Eased, c.StartRate, c.EndRate));
                for (int i = points.Count == 0 ? 0 : 1; i < path.Points.Count; ++i) Add(path.Points[i]);
            }

            internal void Parallel(Func<double, LanePose> parent, double start, double length, double offset)
            {
                if (length <= 1e-7) return;
                int n = Max(4, (int)Ceiling(length / .8));
                for (int i = 1; i <= n; ++i) Add(Offset(parent(start + length * i / n), offset));
            }

            internal ConnectPath Finish(double z, double grade, double levelAt = 0) =>
                new ConnectPath(points, pieces, z, z + grade * (levelAt > 0 ? levelAt : Length) / 100,
                    grade, levelAt: levelAt);
        }

        /// <summary>Drop one outer lane, follow a parallel offset, then peel away.</summary>
        public static bool TrySplit(Func<double, LanePose> parent, double startOffset, double parallelOffset,
            double run, double gap, double forward, double outward, double grade, bool level,
            out ConnectPath ramp, out double mark, bool eased = false, double departureAngle = 0,
            double throat = 0)
        {
            ramp = null;
            mark = 0;
            if (parent == null || !(run >= 10 && run <= 2000 && gap >= 0 && gap <= 500 &&
                forward >= 5 && forward <= 2000 && outward >= 0 && outward <= 1000) ||
                !LanePose.Finite(grade) || !LanePose.Finite(parallelOffset) || parallelOffset == 0) return false;
            int side = Sign(parallelOffset);
            double lead = Min(run * .66, Max(66, Min(140, 46 + gap * 4)));
            if (!(throat >= 0 && throat < lead)) return false;
            // A stock junction consumes the start of either branch. Put its
            // first node past the gore and ease to parallel after that node.
            if (throat > 0) departureAngle = Atan2(2 * Abs(parallelOffset - startOffset), lead + throat);
            var start = Offset(parent(0), startOffset, side * departureAngle, departureAngle != 0);
            var merge = Offset(parent(lead), parallelOffset);
            var depart = Offset(parent(run), parallelOffset);
            var end = Offset(parent(run + forward), parallelOffset + side * outward,
                side * 1.65 * Atan2(outward, forward), true);
            var path = new Builder();
            if (throat > 0)
            {
                double length = throat / Cos(departureAngle);
                var first = new LanePose(start.X + length * start.Tx, start.Y + length * start.Ty,
                    start.Z, start.Tx, start.Ty);
                if (!ConnectSolver.TrySolve(start, first, out var straight, true)) return false;
                path.Append(straight);
                start = first;
            }
            if (!ConnectSolver.TryBlend(start, merge, out var taper, eased, throat > 0 ? .33 : .234) ||
                !ConnectSolver.TryBlend(depart, end, out var tail, eased, .29)) return false;
            path.Append(taper);
            // For a tangent extension, keep the parallel as a real zero-
            // curvature piece. Diffencing across either join would introduce
            // a fictitious curvature spike and unnecessary short cubics.
            if (throat > 0)
            {
                if (!ConnectSolver.TrySolve(merge, depart, out var parallel, true)) return false;
                path.Append(parallel);
            }
            else path.Parallel(parent, lead, run - lead, parallelOffset);
            mark = path.Length;
            path.Append(tail);
            ramp = path.Finish(start.Z, grade, level ? mark : 0);
            return true;
        }

        /// <summary>Fit one side of a divided highway, measured away from the common junction.</summary>
        public static bool TryCarriageway(Func<double, LanePose> parent, int side, double startOffset,
            double endOffset, double run, double total, double grade, out ConnectPath path,
            bool eased = false, double departureAngle = 0)
        {
            path = null;
            if (parent == null || (side != 1 && side != -1) || !(total >= 2 && total <= 10000) ||
                !(run >= 2 && run <= 2000) || !(endOffset >= 0 && endOffset < 1000) || !LanePose.Finite(grade))
                return false;
            double change = Min(run, total);
            var start = Offset(parent(0), side * startOffset, side * departureAngle, departureAngle != 0);
            var end = Offset(parent(change), side * endOffset);
            if (!ConnectSolver.TryBlend(start, end, out var lead, eased, .24)) return false;
            var alignment = new Builder();
            alignment.Append(lead);
            alignment.Parallel(parent, change, total - change, side * endOffset);
            path = alignment.Finish(start.Z, grade);
            return true;
        }
    }
}
