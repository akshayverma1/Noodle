using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>A signed grade extremum in percent on a cubic. X and
    /// Y are horizontal. Z is elevation. The parameter is in [0,1].</summary>
    public readonly struct GradeExtrema
    {
        public readonly double Grade, Parameter;
        public double Magnitude => Abs(Grade);
        private GradeExtrema(double grade, double t) { Grade = grade; Parameter = t; }

        private static double At(double[] c, double t)
        {
            double v = c[c.Length - 1];
            for (int i = c.Length - 2; i >= 0; --i) v = v * t + c[i];
            return v;
        }

        // Split at derivative roots. On each monotone interval bisection
        // finds the single crossing, even next to a very short steep part.
        private static List<double> Roots(double[] c)
        {
            var result = new List<double>();
            double scale = 0;
            for (int i = 0; i < c.Length; i++) scale = Max(scale, Abs(c[i]));
            if (scale == 0 || c.Length == 1) return result;
            if (c.Length == 2)
            {
                double t = -c[0] / c[1];
                if (t > 0 && t < 1) result.Add(t);
                return result;
            }
            var d = new double[c.Length - 1];
            for (int i = 0; i < d.Length; i++) d[i] = (i + 1) * c[i + 1];
            var edges = Roots(d);
            edges.Add(1);
            double left = 0;
            foreach (double right in edges)
            {
                double a = left, b = right, low = At(c, a), high = At(c, b);
                if (high * low < 0)
                {
                    for (int i = 0; i < 52; ++i)
                    {
                        double mid = (a + b) * .5, value = At(c, mid);
                        if (value == 0) { a = b = mid; break; }
                        if ((low < 0) == (value < 0)) a = mid;
                        else b = mid;
                    }
                    result.Add((a + b) * .5);
                }
                if (right < 1 && Abs(high) < 1e-12 * scale) result.Add(right);
                left = right;
            }
            return result;
        }

        public static GradeExtrema Measure(NativePoint a, NativePoint b, NativePoint c, NativePoint d)
        {
            var (low, high) = Range(a, b, c, d);
            if (low.Magnitude == high.Magnitude) return low.Parameter < high.Parameter ? low : high;
            return low.Magnitude > high.Magnitude ? low : high;
        }

        public static (GradeExtrema Minimum, GradeExtrema Maximum) Range(
            NativePoint a, NativePoint b, NativePoint c, NativePoint d)
        {
            // A common factor of three in every derivative cancels.
            double[] Velocity(double p, double q, double r, double s) =>
                new[] { q - p, 2 * (p - 2 * q + r), s - p + 3 * (q - r) };
            var x = Velocity(a.X, b.X, c.X, d.X);
            var y = Velocity(a.Y, b.Y, c.Y, d.Y);
            var z = Velocity(a.Z, b.Z, c.Z, d.Z);
            if (z[0] == 0 && z[1] == 0 && z[2] == 0) return default;
            var speed = new double[5];
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 3; ++j)
                    speed[i + j] += x[i] * x[j] + y[i] * y[j];

            // At an extremum of z/sqrt(speed), 2 z' speed - z speed'
            // vanishes. The terms of degree five cancel identically.
            var critical = new double[5];
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 5; ++j)
                    if (2 * i != j) critical[i + j - 1] += (2 * i - j) * z[i] * speed[j];

            var low = new GradeExtrema(double.PositiveInfinity, 0);
            var high = new GradeExtrema(double.NegativeInfinity, 0);
            void Test(double t)
            {
                double dx = At(x, t), dy = At(y, t), dz = At(z, t);
                if (dx * dx + dy * dy < 1e-20 && Abs(dz) < 1e-10)
                {
                    // A repeated endpoint can have zero velocity but a
                    // well-defined tangent from the next derivative.
                    dx = x[1] + 2 * x[2] * t;
                    dy = y[1] + 2 * y[2] * t;
                    dz = z[1] + 2 * z[2] * t;
                    // Approach the final endpoint from below in t.
                    if (t == 1) { dx = -dx; dy = -dy; dz = -dz; }
                    if (dx * dx + dy * dy < 1e-20 && Abs(dz) < 1e-10)
                    { dx = x[2]; dy = y[2]; dz = z[2]; }
                }
                double run = Sqrt(dx * dx + dy * dy);
                double grade = run < 1e-10 ? (dz < 0 ? double.NegativeInfinity : double.PositiveInfinity) : 100 * dz / run;
                if (grade < low.Grade) low = new GradeExtrema(grade, t);
                if (grade > high.Grade) high = new GradeExtrema(grade, t);
            }
            Test(0); Test(1);
            foreach (double at in Roots(critical)) Test(at);
            return (low, high);
        }
    }
}
