using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    public sealed partial class ConnectPath
    {
        // After a sideways edit the plan is no longer a sequence of exact
        // clothoids. Retain its transition boundaries for native subdivision.
        internal sealed class CornerBend
        {
            internal int[] Ends;
            internal bool Eased;
        }

        private readonly CornerBend bend;
        private readonly int grip;
        public LanePose BendPoint => grip < 0 ? At(Length * .5) : Points[grip];

        internal IEnumerable<double> TransitionEnds()
        {
            if (bend != null)
                foreach (int i in bend.Ends) yield return stations[i];
            else
                foreach (var piece in Pieces) yield return stations[piece.Last];
        }

        // Refitting the two halves independently can replace a long tangent
        // with an S curve on the very first millimetre of handle movement.
        // Move the original plan along the handle axis instead. The weight
        // (1 - u²)^4 is one at the grip, zero with three zero derivatives at
        // both contacts. Thus position, direction, curvature and rate match.
        public bool TryMoveBend(double bend, double along, out ConnectPath path)
        {
            path = null;
            if (measured || Crossing != null || !LanePose.Finite(bend) || !LanePose.Finite(along)) return false;
            double half = Length / 2;
            var mid = At(half);
            double nx = along * mid.Tx - bend * mid.Ty, ny = along * mid.Ty + bend * mid.Tx, scale = 1 / half;
            int grip = Array.BinarySearch(stations, half);
            bool insert = grip < 0;
            if (insert)
            {
                grip = ~grip;
                // Avoid a near-duplicate sample at the centre of an arc.
                if (half - stations[grip - 1] < 1e-7) { --grip; insert = false; }
                else if (stations[grip] - half < 1e-7) insert = false;
            }
            int count = Points.Count + (insert ? 1 : 0);
            if (count > ConnectSolver.MaxSamples) return false;
            var plan = new List<LanePose>(count);
            for (int i = 0; i < count; ++i)
            {
                int source = insert && i > grip ? i - 1 : i;
                var p = i == grip ? mid : Points[source];
                double u = i == grip ? 0 : (stations[source] - half) * scale;
                double w = 1 - u * u;
                double shift = w * w * w * w;
                double d1 = -8 * scale * u * w * w * w;
                double d2 = 8 * scale * scale * w * w * (7 * u * u - 1);
                double d3 = 48 * scale * scale * scale * u * w * (3 - 7 * u * u);
                // Differentiate in the original station, then convert the
                // tangent and curvature rate to distance on the edited path.
                double vx = p.Tx + d1 * nx, vy = p.Ty + d1 * ny, speed2 = vx * vx + vy * vy;
                if (!(speed2 > 1e-8 && LanePose.Finite(speed2))) return false;
                double speed = Sqrt(speed2), k = p.Curvature;
                double ax = -k * p.Ty + d2 * nx, ay = k * p.Tx + d2 * ny;
                double jx = -p.CurvatureRate * p.Ty - k * k * p.Tx + d3 * nx;
                double jy = p.CurvatureRate * p.Tx - k * k * p.Ty + d3 * ny;
                double cross = vx * ay - vy * ax;
                double rate = (vx * jy - vy * jx - 3 * cross * (vx * ax + vy * ay) / speed2) / (speed2 * speed2);
                var pose = new LanePose(p.X + nx * shift, p.Y + ny * shift, 0,
                    vx / speed, vy / speed, cross / (speed2 * speed), rate);
                if (!pose.IsValid) return false;
                plan.Add(pose);
            }
            if (ConnectSolver.ReturnTurn(plan[0], plan[plan.Count - 1]) && LoopSolver.Crosses(plan)) return false;
            var ends = new int[Pieces.Count];
            for (int i = 0; i < ends.Length; i++)
            {
                int last = Pieces[i].Last;
                ends[i] = insert && last >= grip ? last + 1 : last;
            }
            path = new ConnectPath(plan, new List<Clothoid>(), z0, z1, EntryGrade,
                bend: new CornerBend { Eased = Eased, Ends = ends }, grip: grip);
            return true;
        }
    }
}
