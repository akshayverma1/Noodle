using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Euler interpolation through editable locations with natural or fixed headings at the ends.</summary>
    public static partial class ThroughSolver
    {
        private struct Span
        {
            internal double Length, First, Last;
            // Derivatives with respect to each of the two knot angles.
            internal double FirstA, FirstB, LastA, LastB;
        }

        private static readonly double[] Nodes = {
            .1252334085114689, .3678314989981802, .5873179542866175, .7699026741943047,
            .9041172563704749, .9815606342467192 };
        private static readonly double[] Weights = {
            .2491470458134028, .2334925365383548, .2031674267230659, .1600783285433462,
            .1069393259953184, .04717533638651183 };

        // In a chord's coordinate frame, integrate tangent and its partial
        // derivatives together. Solve the free heading term for zero side drift.
        private static bool FitSpan(double a, double b, double chord, bool eased, out Span span)
        {
            span = default;
            if (Max(Abs(a), Abs(b)) > PI) return false;
            double h = (eased ? -2.5 : -3) * (a + b);
            int bins = eased ? 2 : 1;
            for (int pass = 0; pass < 9; ++pass)
            {
                double x = 0, y = 0, xb = 0, yb = 0, xh = 0, yh = 0;
                for (int j = 0; j < bins; ++j)
                for (int q = 0; q < Nodes.Length; ++q)
                for (int side = -1; side <= 1; side += 2)
                {
                    double u = (j + (1 + side * Nodes[q]) / 2) / bins, v = u * (1 - u);
                    if (eased) v *= 1 + v;
                    double w = Weights[q] / (2 * bins), angle = a + (b - a) * u + h * v;
                    double c = w * Cos(angle), s = w * Sin(angle);
                    x += c; y += s; xb -= s * u; yb += c * u; xh -= s * v; yh += c * v;
                }
                if (yh < 1e-6) return false;
                if (Abs(y) > 1e-13) { h -= y / yh; continue; }
                if (x < .4) return false;
                double ha = (yb - x) / yh, hb = -yb / yh;
                double xa = (-y - xb + xh * ha) / chord, dx = (xb + xh * hb) / chord;
                double first = b - a + h, last = b - a - h, inv = x / chord;
                span = new Span {
                    Length = 1 / inv, First = first * inv, Last = last * inv,
                    FirstA = (ha - 1) * inv + first * xa, FirstB = (hb + 1) * inv + first * dx,
                    LastA = (-ha - 1) * inv + last * xa, LastB = (1 - hb) * inv + last * dx
                };
                return true;
            }
            return false;
        }

        private static bool TryAngles(IReadOnlyList<LanePose> knots, bool eased, bool lockStart, bool lockEnd,
            out double[] headings, out Span[] solved, bool closed = false)
        {
            headings = null;
            solved = null;
            if (knots == null || knots.Count < 2 || knots.Count > 512 ||
                !knots[knots.Count - 1].IsValid || lockStart && !knots[0].IsValid) return false;
            int count = knots.Count;
            var bearing = new double[count - 1];
            var distance = new double[count - 1];
            var theta = new double[count];
            for (int i = 0; i < count - 1; ++i)
            {
                var a = knots[i]; var b = knots[i + 1];
                distance[i] = a.DistanceTo(b);
                if (!(distance[i] > 1e-7 && distance[i] < ConnectSolver.MaxSamples) || !LanePose.Finite(a.Z)) return false;
                double angle = Atan2(b.Y - a.Y, b.X - a.X);
                if (i > 0)
                {
                    angle += 2 * PI * Round((bearing[i - 1] - angle) / (2 * PI));
                    if (Abs(angle - bearing[i - 1]) > PI - 1e-6) return false;
                    double f = distance[i - 1] / (distance[i - 1] + distance[i]);
                    theta[i] = bearing[i - 1] + f * (angle - bearing[i - 1]);
                }
                bearing[i] = angle;
            }
            theta[0] = bearing[0];
            theta[count - 1] = bearing[count - 2];
            double Pin(int i)
            {
                double angle = Atan2(knots[i].Ty, knots[i].Tx);
                return angle + 2 * PI * Round((theta[i] - angle) / (2 * PI));
            }
            if (lockStart) theta[0] = Pin(0);
            if (lockEnd) theta[count - 1] = Pin(count - 1);
            if (closed)
            {
                // Duplicate the first knot for sampling, with the angle
                // unwrapped into the same revolution as the closing chord.
                double first = bearing[0], last = bearing[count - 2];
                double revolution = 2 * PI * Round((last - first) / (2 * PI));
                double turn = first + revolution - last;
                if (Abs(turn) >= PI - 1e-6) return false;
                theta[0] = first - turn * distance[0] / (distance[0] + distance[count - 2]);
                theta[count - 1] = theta[0] + revolution;
            }
            var spans = new Span[count - 1];
            var lower = new double[count];
            var diagonal = new double[count];
            var upper = new double[count];
            var delta = new double[count];
            var trial = new double[count];
            var influence = closed ? new double[count] : null;

            // Each curvature discontinuity depends on at most three angles.
            // The natural boundary conditions make the outer curvatures zero.
            double Evaluate(double[] angles, bool derivatives)
            {
                double max = 0;
                for (int i = 0; i < count; ++i)
                {
                    if (i < count - 1 && !FitSpan(angles[i] - bearing[i], angles[i + 1] - bearing[i],
                        distance[i], eased, out spans[i])) return double.PositiveInfinity;
                    // A fixed direction replaces that end's natural curvature
                    // equation. Its Newton correction is always zero.
                    if (i == 0 && (lockStart || closed) || i == count - 1 && (lockEnd || closed))
                    {
                        diagonal[i] = 1;
                        delta[i] = 0;
                        continue;
                    }
                    var l = i == 0 ? default : spans[i - 1];
                    var r = i == count - 1 ? default : spans[i];
                    double scale = Min(distance[Max(0, i - 1)], distance[Min(i, count - 2)]);
                    double jump = (r.First - l.Last) * scale;
                    max = Max(max, Abs(jump));
                    if (!derivatives) continue;
                    lower[i] = l.LastA * scale;
                    upper[i] = -r.FirstB * scale;
                    diagonal[i] = (l.LastB - r.FirstA) * scale;
                    delta[i] = jump;
                }
                if (closed)
                {
                    var l = spans[count - 2];
                    var r = spans[0];
                    double scale = Min(distance[0], distance[count - 2]);
                    double jump = (r.First - l.Last) * scale;
                    max = Max(max, Abs(jump));
                    if (derivatives)
                    {
                        lower[0] = l.LastA * scale;
                        upper[0] = -r.FirstB * scale;
                        diagonal[0] = (l.LastB - r.FirstA) * scale;
                        delta[0] = jump;
                    }
                }
                return max;
            }

            for (int iteration = 0; iteration < 15; ++iteration)
            {
                double error = Evaluate(theta, true);
                if (!LanePose.Finite(error)) return false;
                if (error < 1e-10) break;
                if (iteration == 14) return false;
                // A closed curve adds the first unknown to the two end
                // equations. Eliminate the interior once for both the residual
                // and the response to a change of the common seam angle.
                int lo = closed ? 1 : 0, hi = closed ? count - 2 : count - 1;
                if (closed)
                {
                    Array.Clear(influence, 0, count);
                    influence[lo] = -lower[lo];
                    influence[hi] -= upper[hi];
                }
                for (int i = lo; i <= hi; ++i)
                {
                    if (Abs(diagonal[i]) < 1e-9) return false;
                    if (i == hi) break;
                    double f = lower[i + 1] / diagonal[i];
                    diagonal[i + 1] -= f * upper[i];
                    delta[i + 1] -= f * delta[i];
                    if (closed) influence[i + 1] -= f * influence[i];
                }
                for (int i = hi; i >= lo; --i)
                {
                    delta[i] = (delta[i] - (i < hi ? upper[i] * delta[i + 1] : 0)) / diagonal[i];
                    if (closed) influence[i] = (influence[i] - (i < hi ? upper[i] * influence[i + 1] : 0)) / diagonal[i];
                }
                if (closed)
                {
                    double pivot = diagonal[0] + upper[0] * influence[lo] + lower[0] * influence[hi];
                    if (Abs(pivot) < 1e-9) return false;
                    delta[count - 1] = delta[0] = (delta[0] - upper[0] * delta[lo] - lower[0] * delta[hi]) / pivot;
                    for (int i = lo; i <= hi; ++i) delta[i] += influence[i] * delta[0];
                }
                bool improved = false;
                for (double step = 1; step >= 1.0 / 64; step *= .5)
                {
                    for (int i = 0; i < count; ++i) trial[i] = theta[i] + step * delta[i];
                    if (!(Evaluate(trial, false) < error)) continue;
                    var tmp = theta; theta = trial; trial = tmp;
                    improved = true;
                    break;
                }
                if (!improved) return false;
            }

            for (int i = 0; i < count - 1; ++i)
                if (Max(Abs(theta[i] - bearing[i]), Abs(theta[i + 1] - bearing[i])) > 2.2) return false;
            headings = theta;
            solved = spans;
            return true;
        }

        // Straight chords separate independent runs of curves. Start a ring
        // just after a straight so a curved run can cross the drawing seam.
        private static bool TryMixedAngles(IReadOnlyList<LanePose> knots, IReadOnlyList<bool> straight,
            bool eased, bool lockStart, bool lockEnd, bool closed, out double[] theta, out Span[] spans)
        {
            int n = knots.Count - 1;
            theta = new double[n];
            spans = new Span[n];
            int first = -1;
            for (int i = 0; i < n; ++i)
            {
                if (!straight[i]) continue;
                if (first < 0) first = i;
                var a = knots[i];
                var b = knots[i + 1];
                double length = a.DistanceTo(b);
                if (!(length > 1e-7 && length < ConnectSolver.MaxSamples && LanePose.Finite(a.Z) && LanePose.Finite(b.Z)))
                    return false;
                theta[i] = Atan2(b.Y - a.Y, b.X - a.X);
                spans[i].Length = length;
            }
            if (first < 0) return TryAngles(knots, eased, lockStart, lockEnd, out theta, out spans, closed);

            LanePose Along(LanePose p, double angle) => new LanePose(p.X, p.Y, p.Z, Cos(angle), Sin(angle));
            int origin = closed ? first + 1 : 0;
            for (int offset = 0; offset < n;)
            {
                int start = (origin + offset) % n;
                if (straight[start]) { ++offset; continue; }
                var run = new List<LanePose> { knots[start] };
                while (offset < n && !straight[(origin + offset) % n])
                {
                    run.Add(knots[(origin + offset) % n + 1]);
                    ++offset;
                }
                bool left = closed || start > 0, right = closed || offset < n;
                int end = run.Count - 1;
                if (left) run[0] = Along(run[0], theta[(start + n - 1) % n]);
                if (right) run[end] = Along(run[end], theta[(origin + offset) % n]);
                // If a turn cannot meet both chords, let it form a corner
                // against a straight. Never release a snapped curved end.
                double[] angles;
                Span[] arcs;
                bool Solve(bool a, bool b) => TryAngles(run, eased, left ? a : lockStart, right ? b : lockEnd,
                    out angles, out arcs);
                if (!Solve(true, true) && !(left && Solve(false, true)) && !(right && Solve(true, false)) &&
                    !(left && right && Solve(false, false))) return false;
                for (int j = 0; j < end; ++j)
                {
                    int index = (start + j) % n;
                    theta[index] = angles[j];
                    spans[index] = arcs[j];
                }
            }
            return true;
        }

        public static bool TrySolve(IReadOnlyList<LanePose> knots, out ConnectPath result, bool eased = false,
            double spacing = 1.2, double grade = 0, bool lockStart = false, bool lockEnd = false, bool closed = false,
            IReadOnlyList<bool> straight = null)
        {
            result = null;
            if (closed)
            {
                if (knots == null || knots.Count < 3 || knots.Count >= 512 || lockStart || lockEnd || grade != 0) return false;
                var ring = new List<LanePose>(knots) { knots[0] };
                knots = ring;
            }
            if (!(spacing >= .05 && spacing <= 4) || !LanePose.Finite(grade) ||
                knots == null || knots.Count < 2 || knots.Count > 512) return false;
            int count = knots.Count;
            double[] theta;
            Span[] spans;
            if (straight == null)
            {
                if (!TryAngles(knots, eased, lockStart, lockEnd, out theta, out spans, closed)) return false;
            }
            else if (straight.Count != count - 1 ||
                !TryMixedAngles(knots, straight, eased, lockStart, lockEnd, closed, out theta, out spans)) return false;
            var plan = new List<LanePose> { new LanePose(knots[0].X, knots[0].Y, 0, Cos(theta[0]), Sin(theta[0])) };
            var pieces = new List<Clothoid>();
            for (int i = 0; i < count - 1; ++i)
            {
                var arc = spans[i];
                double n = Max(eased ? 16 : 4, Max(Ceiling(arc.Length / spacing),
                    Ceiling(arc.Length * Max(Abs(arc.First), Abs(arc.Last)) / .05)));
                if (!(n <= ConnectSolver.MaxSamples - plan.Count)) return false;
                int start = plan.Count - 1;
                bool join = straight != null && i > 0 && (straight[i - 1] || straight[i]);
                var piece = new Clothoid(arc.First, arc.Last, arc.Length, start, start + (int)n, eased,
                    departure: join ? theta[i] : (double?)null);
                piece.AppendSamples(plan, theta[i]);
                var end = plan[piece.Last];
                plan[piece.Last] = new LanePose(knots[i + 1].X, knots[i + 1].Y, 0, end.Tx, end.Ty);
                pieces.Add(piece);
            }
            result = new ConnectPath(plan, pieces, knots[0].Z, null, grade);
            return true;
        }
    }
}
