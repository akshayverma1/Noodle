using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    public static partial class ThroughSolver
    {
        // Fair a surveyed alignment with one Euler spiral per original edge.
        // Unknowns are the lateral offsets of the interior nodes. Solve all
        // headings together so the curvature agrees at every interior node.
        // Minimize squared survey errors plus integral (d curvature/ds)^2.
        // A perfect circle has zero roughness, even on an uneven node grid.
        private sealed class SpiralFit
        {
            private const int Samples = 3;
            private readonly int n;
            private readonly bool eased;
            private readonly LanePose[] reference;
            private readonly LanePose[,] survey;
            private readonly double[] station, nx, ny;
            private readonly double width, bend;
            private readonly double[] offset;
            internal readonly LanePose[] Knots;

            internal SpiralFit(IReadOnlyList<LanePose> nodes, bool eased, double bend, double smooth,
                IReadOnlyList<LanePose[]> originals)
            {
                n = nodes.Count - 1;
                this.eased = eased;
                this.bend = bend;
                width = smooth / (2 * PI);
                reference = new LanePose[n + 1];
                Knots = new LanePose[n + 1];
                station = new double[n + 1];
                nx = new double[n + 1];
                ny = new double[n + 1];
                offset = new double[n + 1];
                if (originals != null) survey = new LanePose[n, Samples];
                for (int i = 0; i <= n; i++)
                {
                    reference[i] = nodes[i];
                    if (i == 0) continue;
                    double length = originals == null ? nodes[i].DistanceTo(nodes[i - 1]) :
                        Measure(i - 1, new NativeSegment(originals[i - 1]));
                    station[i] = station[i - 1] + length;
                }
                for (int i = 1; i < n; i++)
                {
                    var left = nodes[i - 1];
                    var centre = nodes[i];
                    var right = nodes[i + 1];
                    double a = left.DistanceTo(centre), b = centre.DistanceTo(right);
                    double x = (centre.X - left.X) / a + (right.X - centre.X) / b;
                    double y = (centre.Y - left.Y) / a + (right.Y - centre.Y) / b;
                    double mag = Max(1e-12, Sqrt(x * x + y * y));
                    nx[i] = -y / mag;
                    ny[i] = x / mag;
                    offset[i] = Bias(station[i]);
                }
            }

            // Compare at equal fractions of horizontal distance. An uneven
            // cubic parameter is a poor proxy for the position on a curve.
            private double Measure(int i, NativeSegment edge)
            {
                const int steps = 48;
                var d = new double[steps + 1];
                var prior = edge.At(0);
                for (int j = 1; j <= steps; j++)
                {
                    var next = edge.At((double)j / steps);
                    d[j] = d[j - 1] + prior.DistanceTo(next);
                    prior = next;
                }
                int pos = 1;
                for (int j = 0; j < Samples; j++)
                {
                    double goal = d[steps] * (j + 1) / (Samples + 1);
                    while (pos < steps && d[pos] < goal) ++pos;
                    double t = (pos - 1 + (goal - d[pos - 1]) / Max(1e-12, d[pos] - d[pos - 1])) / steps;
                    survey[i, j] = edge.At(t);
                }
                return d[steps];
            }

            private double Bias(double s)
            {
                double w = Sin(PI * s / station[n]);
                return bend * w * w;
            }

            private LanePose Shift(int i, double value)
            {
                var p = reference[i];
                return new LanePose(p.X + nx[i] * value, p.Y + ny[i] * value, p.Z, p.Tx, p.Ty);
            }

            private bool Evaluate(double[] values, out double[] theta, out Span[] spans, out double cost)
            {
                cost = 0;
                for (int i = 0; i <= n; i++) Knots[i] = Shift(i, values[i]);
                if (!TryAngles(Knots, eased, true, true, out theta, out spans)) return false;
                for (int i = 0; i < n; i++)
                {
                    double w = station[i + 1] - station[i];
                    double gap = values[i] - Bias(station[i]);
                    double next = values[i + 1] - Bias(station[i + 1]);
                    cost += w * .5 * (gap * gap + next * next);
                    for (int j = 0; j <= Samples; j++)
                    {
                        double r = Residual(i, j, Knots[i], theta[i], spans[i]);
                        cost += r * r;
                    }
                }
                return LanePose.Finite(cost);
            }

            private double Residual(int i, int j, LanePose a, double angle, Span span)
            {
                if (j == Samples)
                    return width * width * width * (span.Last - span.First) / Sqrt(span.Length);
                if (survey == null) return 0;
                var p = survey[i, j];
                double t = (double)(j + 1) / (Samples + 1), x = a.X, y = a.Y;
                ConnectSolver.Integrate(angle, span.First, span.Last, span.Length, 0, t, ref x, ref y, eased);
                double size = station[i + 1] - station[i];
                double error = (y - p.Y) * p.Tx - (x - p.X) * p.Ty - Bias(station[i] + size * t);
                return error * Sqrt(size / Samples) * Min(1, 2 * width / size);
            }

            // A local perturbation affects two curvature equations. Reuse
            // the same tridiagonal factorization for each column instead
            // of solving a completely new path for every node.
            private bool Step(double[] theta, Span[] spans, out double[] step)
            {
                step = new double[n + 1];
                const double dx = 1e-4, dt = 1e-6;
                int m = n - 1;
                var lower = new double[n + 1];
                var diag = new double[n + 1];
                var upper = new double[n + 1];
                var jac = new double[n + 1, n + 1];
                var shifted = new Span[n, 4];
                for (int i = 1; i <= m; i++)
                {
                    lower[i] = spans[i - 1].LastA;
                    upper[i] = -spans[i].FirstB;
                    diag[i] = spans[i - 1].LastB - spans[i].FirstA;
                    if (i > 1)
                    {
                        lower[i] /= diag[i - 1];
                        diag[i] -= lower[i] * upper[i - 1];
                    }
                    if (Abs(diag[i]) < 1e-12) return false;
                }
                for (int i = 0; i < n; i++)
                for (int j = 0; j < 4; j++)
                {
                    var a = j == 0 ? Shift(i, offset[i] + dx) : Knots[i];
                    var b = j == 1 ? Shift(i + 1, offset[i + 1] + dx) : Knots[i + 1];
                    double bearing = Atan2(b.Y - a.Y, b.X - a.X);
                    double p = LoopSolver.Wrap(theta[i] - bearing), q = LoopSolver.Wrap(theta[i + 1] - bearing);
                    if (!FitSpan(p + (j == 2 ? dt : 0), q + (j == 3 ? dt : 0), a.DistanceTo(b), eased, out var s))
                        return false;
                    shifted[i, j] = s;
                    if (j >= 2) continue;
                    jac[i, i + j] += (s.First - spans[i].First) / dx;
                    jac[i + 1, i + j] -= (s.Last - spans[i].Last) / dx;
                }
                for (int col = 1; col <= m; col++)
                {
                    jac[0, col] = jac[n, col] = 0;
                    for (int i = 2; i <= m; i++) jac[i, col] -= lower[i] * jac[i - 1, col];
                    for (int i = m; i > 0; i--) jac[i, col] = (jac[i, col] - upper[i] * jac[i + 1, col]) / diag[i];
                }

                var h = new double[n, n];
                for (int i = 1; i <= m; ++i)
                {
                    h[i, i] = .5 * (station[i + 1] - station[i - 1]);
                    step[i] = -h[i, i] * (offset[i] - Bias(station[i]));
                }
                var row = new double[n];
                var local = new double[4];
                for (int i = 0; i < n; ++i)
                for (int j = survey == null ? Samples : 0; j <= Samples; ++j)
                {
                    double r = Residual(i, j, Knots[i], theta[i], spans[i]);
                    for (int k = 0; k < 4; ++k)
                    {
                        var a = k == 0 ? Shift(i, offset[i] + dx) : Knots[i];
                        double s = Residual(i, j, a, theta[i] + (k == 2 ? dt : 0), shifted[i, k]);
                        local[k] = (s - r) / (k < 2 ? dx : dt);
                    }
                    for (int u = 1; u <= m; u++)
                    {
                        row[u] = (u == i ? local[0] : u == i + 1 ? local[1] : 0) +
                            local[2] * jac[i, u] + local[3] * jac[i + 1, u];
                        step[u] -= r * row[u];
                        for (int v = 1; v <= u; ++v) h[u, v] += row[u] * row[v];
                    }
                }

                // The node measurements make the normal matrix positive
                // definite. Solve by Cholesky, then backtrack on actual cost.
                for (int i = 1; i <= m; i++)
                {
                    for (int j = 1; j <= i; j++)
                    {
                        double q = h[i, j];
                        for (int k = 1; k < j; k++) q -= h[i, k] * h[j, k];
                        if (j == i && !(q > 0)) return false;
                        h[i, j] = i == j ? Sqrt(q) : q / h[j, j];
                    }
                    for (int j = 1; j < i; ++j) step[i] -= h[i, j] * step[j];
                    step[i] /= h[i, i];
                }
                for (int i = m; i > 0; i--)
                {
                    for (int j = i + 1; j <= m; ++j) step[i] -= h[j, i] * step[j];
                    step[i] /= h[i, i];
                }
                return true;
            }

            internal bool Solve()
            {
                if (!(station[n] > 0) || !LanePose.Finite(width + bend) || width < 0) return false;
                if (!Evaluate(offset, out var theta, out var spans, out double cost)) return false;
                if (width == 0) return true;
                var trial = new double[n + 1];
                for (int pass = 0; pass < 7 && cost > 1e-12; ++pass)
                {
                    if (!Step(theta, spans, out var change)) break;
                    double prior = cost;
                    for (double t = 1; t >= 1.0 / 32; t *= .5)
                    {
                        for (int i = 1; i < n; i++) trial[i] = offset[i] + t * change[i];
                        if (!Evaluate(trial, out var angles, out var fitted, out double score) || !(score < prior))
                            continue;
                        Array.Copy(trial, offset, n + 1);
                        theta = angles;
                        spans = fitted;
                        cost = score;
                        break;
                    }
                    if (prior - cost <= 1e-7 * (1 + prior)) break;
                }
                for (int i = 0; i <= n; ++i) Knots[i] = Shift(i, offset[i]);
                return true;
            }
        }
    }
}
