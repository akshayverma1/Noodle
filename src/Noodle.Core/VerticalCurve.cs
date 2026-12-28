using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Horizontal station in metres, tangent grade in percent.
    /// Linear changes in grade integrate to exact vertical parabolas.</summary>
    public sealed class VerticalCurve
    {
        private readonly double[] station, height, grade;
        public double Length => station[station.Length - 1];
        public double Start => height[0];
        public double End => height[height.Length - 1];
        public double FlatStart { get; private set; }
        public double FlatEnd { get; private set; }
        public IReadOnlyList<double> Knots { get; }

        internal VerticalCurve(double z, double[] distances, double[] slopes)
        {
            station = distances;
            Knots = Array.AsReadOnly(station);
            grade = slopes;
            height = new double[distances.Length];
            height[0] = z;
            for (int i = 1; i < station.Length; ++i)
            {
                double run = station[i] - station[i - 1];
                height[i] = height[i - 1] + .005 * run * (grade[i] + grade[i - 1]);
                if (!(run > 0) || !LanePose.Finite(height[i]))
                    throw new ArgumentException("A vertical curve needs increasing stations and finite elevations.");
            }
        }

        private int Segment(double at)
        {
            int i = Array.BinarySearch(station, at);
            return i >= 0 ? Min(i, station.Length - 2) : ~i - 1;
        }

        public double Grade(double at)
        {
            if (at <= 0) return grade[0];
            if (at >= Length) return grade[grade.Length - 1];
            int i = Segment(at);
            return grade[i] + (grade[i + 1] - grade[i]) * (at - station[i]) / (station[i + 1] - station[i]);
        }

        public double Height(double at)
        {
            if (at <= 0) return Start;
            if (at >= Length) return End;
            int i = Segment(at);
            double d = at - station[i];
            return height[i] + .01 * d * (grade[i] + .5 * (grade[i + 1] - grade[i]) * d / (station[i + 1] - station[i]));
        }

        // The first and last quarters ease the slope. A level-to-level
        // climb gains as much height as 3/4 of the length at full grade.
        public static VerticalCurve Between(double z0, double z1, double length, double entry = 0, double exit = 0,
            double? easing = null)
        {
            double e = Max(0, Min(length * .5, easing ?? length * .25));
            return Between(z0, z1, length, entry, exit, e, e, out _);
        }

        // A parabola contributes its length times the mean of its end
        // grades. Solve for the common tangent, even if the eases meet.
        internal static VerticalCurve Between(double z0, double z1, double length, double entry, double exit,
            double easeIn, double easeOut, out double sustained)
        {
            double g = sustained = (100 * (z1 - z0) - .5 * (easeIn * entry + easeOut * exit)) /
                (length - .5 * (easeIn + easeOut));
            double end = length - easeOut;
            bool startCurve = easeIn > 0 && Abs(entry - g) > 1e-10;
            bool endCurve = easeOut > 0 && Abs(exit - g) > 1e-10;
            if (!startCurve && !endCurve)
                return new VerticalCurve(z0, new[] { 0d, length }, new[] { g, g });
            if (!startCurve) entry = g;
            if (!endCurve) exit = g;
            if (end <= 0 || easeIn >= length)
                return new VerticalCurve(z0, new[] { 0d, length }, new[] { entry, exit });
            if (!startCurve || !endCurve || end - easeIn < 1e-8)
                return new VerticalCurve(z0, new[] { 0d, startCurve ? easeIn : end, length }, new[] { entry, g, exit });
            return new VerticalCurve(z0, new[] { 0d, easeIn, end, length }, new[] { entry, g, g, exit });
        }

        public static double RiseForGrade(double grade, double length, double entry, double exit, double easing)
        {
            double e = Max(0, Min(length * .5, easing));
            return RiseForGrade(grade, length, entry, exit, e, e);
        }

        internal static double RiseForGrade(double grade, double length, double entry, double exit,
            double easeIn, double easeOut) =>
            ((length - .5 * (easeIn + easeOut)) * grade + .5 * (easeIn * entry + easeOut * exit)) * .01;

        // A terrain trace has many short sample intervals. Only subdivide
        // the actual road where the cubic height error calls for it.
        public bool TerrainProfile { get; private set; }

        /// <summary>Interpolate each sampled elevation with two parabolas,
        /// sharing a tangent at every sample, including a closed road's seam.</summary>
        public static VerticalCurve Terrain(IReadOnlyList<double> x, IReadOnlyList<double> z, bool closed,
            bool levelStart = false, bool levelEnd = false, double entry = 0, double exit = 0)
        {
            if (x == null || z == null || x.Count != z.Count || x.Count < 2 || x[0] != 0 ||
                closed && z[0] != z[z.Count - 1]) throw new ArgumentException("Invalid terrain trace.");
            int n = x.Count - 1;
            var secant = new double[n];
            var s = new double[2 * n + 1];
            var g = new double[s.Length];
            for (int i = 0; i < n; ++i) secant[i] = 100 * (z[i + 1] - z[i]) / (x[i + 1] - x[i]);
            // A harmonic mean preserves the slope on a uniform hillside
            // and gives a level tangent at summits and valleys.
            double Mean(double a, double b) => a * b <= 0 ? 0 : 2 * a * b / (a + b);
            g[0] = closed ? Mean(secant[n - 1], secant[0]) : levelStart ? entry : secant[0];
            g[2 * n] = closed ? g[0] : levelEnd ? exit : secant[n - 1];
            for (int i = 1; i < n; ++i) g[2 * i] = Mean(secant[i - 1], secant[i]);
            for (int i = 0; i < n; ++i)
            {
                int k = 2 * i;
                s[k + 1] = (x[i] + x[i + 1]) * .5;
                s[k + 2] = x[i + 1];
                // Integrating the two linear grades must give z[i+1]-z[i].
                g[k + 1] = 2 * secant[i] - .5 * (g[k] + g[k + 2]);
            }
            return new VerticalCurve(z[0], s, g) { TerrainProfile = true };
        }

        // Grade is the sustained slope after the first easing. Keep a
        // flat length at either lane mouth when requested. A midpoint edit
        // uses the affine response at the actual halfway station, even
        // with unequal flat lengths.
        // Integrate the two 1/8-length outer easements, the 1/4
        // transition in the middle and both tangent landings.
        public static double CrestGrade(double z0, double z1, double length, double flatStart,
            double flatEnd, double entry, double exit)
        {
            double run = length - flatStart - flatEnd;
            return (100 * (z1 - z0) - (flatStart + .0625 * run) * entry -
                (flatEnd + .0625 * run) * exit) / (.875 * run);
        }

        public static VerticalCurve Crest(double z0, double z1, double length, double grade,
            double? midpoint, out double sustained, double flatStart = 0, double flatEnd = 0,
            double entry = 0, double exit = 0)
        {
            double run = length - flatStart - flatEnd;
            VerticalCurve Make(double first)
            {
                double last = 2 * CrestGrade(z0, z1, length, flatStart, flatEnd, entry, exit) - first;
                if (first == 0 && last == 0 && entry == 0 && exit == 0) return Between(z0, z1, length);
                var x = new List<double>(8) { 0 };
                var g = new List<double>(8) { entry };
                void Add(double d, double slope) { x.Add(d); g.Add(slope); }
                if (flatStart > 0) Add(flatStart, entry);
                Add(flatStart + .125 * run, first);
                Add(flatStart + .375 * run, first);
                Add(flatStart + .625 * run, last);
                Add(flatStart + .875 * run, last);
                if (flatEnd > 0) Add(length - flatEnd, exit);
                Add(length, exit);
                return new VerticalCurve(z0, x.ToArray(), g.ToArray()) { FlatStart = flatStart, FlatEnd = flatEnd };
            }
            if (midpoint.HasValue)
            {
                double mid = .5 * length;
                double baseHeight = Make(0).Height(mid);
                double response = Make(100).Height(mid) - baseHeight;
                grade = 100 * (midpoint.Value - baseHeight) / response;
            }
            sustained = grade;
            return Make(grade);
        }
    }
}
