using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Adjust the vertical alignment of fitted native spans without moving
    /// their horizontal controls. Crossings are one-sided height requests, so a
    /// passing deck can keep climbing. End heights, grades and pinned nodes stay put.</summary>
    public static class ClearanceFit
    {
        private static double Run(NativePoint a, NativePoint b)
        {
            double x = b.X - a.X, y = b.Y - a.Y;
            return Sqrt(x*x + y*y);
        }

        // Two unknowns per knot, change in height (m) and grade (%). A
        // cubic depends only on the four unknowns at its adjacent knots.
        private sealed class Row
        {
            internal readonly int Start;
            internal readonly double[] Weights;
            internal readonly double Required;
            internal readonly double Softness;
            private double[] response;
            private double scale, multiplier;

            internal Row(int span, double[] weights, double required = 0, double softness = 0)
            {
                Start = 2 * span;
                Weights = weights;
                Required = required;
                Softness = softness;
            }

            private double Dot(double[] x)
            {
                double d = 0;
                for (int i = 0; i < 4; ++i) d += x[Start+i]*Weights[i];
                return d;
            }

            // Dual coordinate descent for a one-sided bound. The banded
            // solve spreads a correction over a smooth run up to each pin.
            internal double Correct(double[] x, Metric metric)
            {
                double shortfall = Required - Dot(x) - multiplier*Softness;
                if (shortfall <= 0 && multiplier == 0) return 0;
                if (response == null)
                {
                    response = metric.Solve(this);
                    scale = Dot(response) + Softness;
                }
                if (scale < 1e-12) return 0;
                double step = Max(-multiplier, shortfall / scale);
                multiplier += step;
                for (int i = 0; i < x.Length; ++i) x[i] += step*response[i];
                return Abs(step)*scale;
            }
        }

        // Penalise both displacements and changes in curvature. Only the
        // diagonal and the next three diagonals can be nonzero.
        private sealed class Metric
        {
            private readonly double[,] l;
            private readonly int n;

            internal Metric(int size)
            {
                n = size;
                l = new double[n,4];
                for (int i = 0; i < n; ++i) l[i,0] = i%2 == 0 ? .16 : .24;
            }

            internal void Smooth(int span, double[] a, double[] b)
            {
                for (int i = 0; i < 4; ++i)
                for (int j = 0; j <= i; ++j)
                    l[2*span+i,i-j] += 2*(a[i]-b[i])*(a[j]-b[j]);
            }

            internal void Factor()
            {
                for (int i = 0; i < n; ++i)
                for (int j = Max(0,i-3); j <= i; ++j)
                {
                    double v = l[i,i-j];
                    for (int k = Max(0,i-3); k < j; ++k) v -= l[i,i-k]*l[j,j-k];
                    l[i,i-j] = i == j ? Sqrt(v) : v / l[j,0];
                }
            }

            internal double[] Solve(Row row)
            {
                var x = new double[n];
                Array.Copy(row.Weights,0,x,row.Start,4);
                for (int i = 0; i < n; ++i)
                {
                    for (int j = 1; j <= Min(i,3); ++j) x[i] -= l[i,j]*x[i-j];
                    x[i] /= l[i,0];
                }
                for (int i = n-1; i >= 0; --i)
                {
                    for (int j = 1; j <= Min(n-1-i,3); ++j) x[i] -= l[i+j,j]*x[i+j];
                    x[i] /= l[i,0];
                }
                return x;
            }
        }

        public static NativePoint[][] Fit(IReadOnlyList<NativePoint[]> spans,
            IReadOnlyList<(int Span, double T, double Height, bool Above)> bounds,
            IReadOnlyList<int> fixedNodes, double limit)
        {
            int n = spans.Count;
            var locked = new bool[n+1];
            locked[0] = locked[n] = true;
            foreach (int index in fixedNodes) locked[index] = true;
            var x = new double[2*n+2];
            var metric = new Metric(x.Length);
            var constraints = new List<Row>();

            double[] Weights(int i, double a, double b, double c, double d)
            {
                var p = spans[i];
                return new[] { locked[i] ? 0 : a+b, locked[i] ? 0 : b*Run(p[0],p[1])/100,
                    locked[i+1] ? 0 : c+d, locked[i+1] ? 0 : -c*Run(p[2],p[3])/100 };
            }

            foreach (var (i,t,height,above) in bounds)
            {
                var p = spans[i];
                double u = 1-t, a = u*u*u, b = 3*u*u*t, c = 3*u*t*t, d = t*t*t;
                double y = p[0].Z*a + p[1].Z*b + p[2].Z*c + p[3].Z*d;
                double sign = above ? 1 : -1;
                constraints.Add(new Row(i,Weights(i,a*sign,b*sign,c*sign,d*sign),sign*(height-y),.002));
            }

            double[] Grade(int i, double t, bool constrain)
            {
                var p = spans[i];
                double u = 1-t, a = -u*u, b = u*(u-2*t), c = t*(2*u-t), d = t*t;
                double Speed(double s0, double s1, double s2, double s3) => s0*a+s1*b+s2*c+s3*d;
                double dx = Speed(p[0].X,p[1].X,p[2].X,p[3].X);
                double dy = Speed(p[0].Y,p[1].Y,p[2].Y,p[3].Y);
                double run = Sqrt(dx*dx+dy*dy);
                if (run < 1e-8) return new double[4];
                double k = 100/run;
                double g = k*Speed(p[0].Z,p[1].Z,p[2].Z,p[3].Z);
                var w = Weights(i,a*k,b*k,c*k,d*k);
                if (constrain)
                {
                    // A steep existing contact may already exceed the brief.
                    // Keep that end fixed and avoid increasing the excess.
                    bool fixedEnd = t == 0 && locked[i] || t == 1 && locked[i+1];
                    double cap = fixedEnd ? Max(limit,Abs(g)) : Max(limit*.99,limit-.002);
                    constraints.Add(new Row(i,w,-cap-g));
                    constraints.Add(new Row(i,Array.ConvertAll(w,v=>-v),g-cap));
                }
                return w;
            }
            for (int i = 0; i < n; ++i)
            {
                var left = Grade(i,0,true);
                var mid = Grade(i,.5,true);
                metric.Smooth(i,left,mid);
                metric.Smooth(i,mid,Grade(i,1,true));
            }
            metric.Factor();

            var output = new NativePoint[n][];
            NativePoint Move(NativePoint p, double dz) => new NativePoint(p.X,p.Y,p.Z+dz);
            for (int pass = 0; pass < 8; ++pass)
            {
                for (int iteration = 0; iteration < 240; ++iteration)
                {
                    double max = 0;
                    foreach (var row in constraints) max = Max(max,row.Correct(x,metric));
                    if (max < 1e-6) break;
                }
                bool clear = true;
                for (int i = 0; i < n; ++i)
                {
                    int j = 2*i;
                    var p = spans[i];
                    var q = output[i] = new[] {
                        Move(p[0],x[j]), Move(p[1],x[j]+x[j+1]*Run(p[0],p[1])/100),
                        Move(p[2],x[j+2]-x[j+3]*Run(p[2],p[3])/100), Move(p[3],x[j+2]) };
                    var peak = GradeExtrema.Measure(q[0],q[1],q[2],q[3]);
                    if (peak.Magnitude <= limit+.001) continue;
                    if (peak.Parameter == 0 && locked[i] || peak.Parameter == 1 && locked[i+1]) continue;
                    Grade(i,peak.Parameter,true);
                    clear = false;
                }
                if (clear) break;
            }
            // A tight set of bounds can leave a small residual grade
            // excess. Keep the feasible part of the correction instead of
            // losing the entire crossing. With fixed horizontal controls,
            // grade at every parameter is affine in this one fraction.
            // Use one fraction for all spans to keep tangent continuity.
            double Peak(IReadOnlyList<NativePoint[]> curves)
            {
                double high = 0;
                foreach (var c in curves)
                    high = Max(high, GradeExtrema.Measure(c[0],c[1],c[2],c[3]).Magnitude);
                return high;
            }
            if (Peak(output) > limit+.001 && Peak(spans) <= limit+.001)
            {
                var adjusted = (NativePoint[][])output.Clone();
                void Blend(double amount)
                {
                    for (int i = 0; i < n; ++i)
                    {
                        var p = spans[i];
                        var row = output[i];
                        for (int k = 0; k < 4; ++k)
                            row[k] = Move(p[k], (adjusted[i][k].Z-p[k].Z)*amount);
                    }
                }
                for (int i = 0; i < n; ++i) output[i] = new NativePoint[4];
                double low = 0, high = 1;
                for (int i = 0; i < 16; ++i)
                {
                    double mid = (low+high)/2;
                    Blend(mid);
                    if (Peak(output) <= limit+.001) low = mid;
                    else high = mid;
                }
                Blend(low);
            }
            return output;
        }
    }
}
