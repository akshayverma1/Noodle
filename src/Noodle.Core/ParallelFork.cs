using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>One branch of a native fork, measured away from its common junction.</summary>
    public sealed class ParallelFork
    {
        public ConnectPath Path { get; }
        public IReadOnlyList<NativeSegment> Segments { get; }
        public double TaperLength { get; }
        public double Grade { get; }
        public double Rise { get; }

        // Preserve the edge opposite the changed lanes. The sign is always
        // relative to the driver, independent of the stored curve direction.
        public static double ThroughOffset(double oldWidth, double newWidth, bool right) =>
            (right ? 1 : -1) * (newWidth - oldWidth) * .5;

        public static double BranchOffset(double oldWidth, double newWidth, double branchWidth,
            double gap, bool right, double? throughOffset = null) => (throughOffset ?? ThroughOffset(oldWidth, newWidth, right)) +
            (right ? 1 : -1) * ((newWidth + branchWidth) * .5 + gap);

        // A zero physical gap puts the shoulders together. A straight
        // continuation of the selected lane can need a negative gap.
        public static double TangentGap(double oldWidth, double newWidth, double branchWidth,
            double laneCentre, bool right, double? throughOffset = null) => (right ? 1 : -1) *
                (laneCentre - BranchOffset(oldWidth, newWidth, branchWidth, 0, right, throughOffset));

        // Offsets are ordered from the driver's left. Align the actual
        // outside lanes, including roads with unequal shoulders and lane
        // widths. The receiving road's axis may itself have moved.
        public static double OutsideLane(IReadOnlyList<float> offsets, bool right) =>
            offsets[right ? offsets.Count - 1 : 0];

        public static double ConnectorOffset(double lane, IReadOnlyList<float> connector, bool right) =>
            lane - OutsideLane(connector, right);

        private ParallelFork(ConnectPath path, List<NativeSegment> segments, double taper, double grade, double rise)
        {
            Path = path;
            Segments = segments.AsReadOnly();
            TaperLength = taper;
            Grade = grade;
            Rise = rise;
        }

        // The lane mouths can share the first few metres. Keep the first
        // bend smooth and end the taper with zero slope and curvature.
        public static bool TryCreate(LanePose origin, double offset, double taper, double run,
            double grade, double? rise, out ParallelFork fork, double? approachDegrees = null, bool clearJunction = false)
        {
            fork = null;
            if (!origin.IsValid || !(taper > 0 && run >= 0) || !LanePose.Finite(grade) ||
                !LanePose.Finite(rise ?? 0) || !(taper + run + Abs(offset) <= NativeFit.MaxSegments * NativeFit.MaxLength)) return false;
            double norm = Sqrt(origin.Tx * origin.Tx + origin.Ty * origin.Ty);
            double tx = origin.Tx / norm, ty = origin.Ty / norm;
            // The integral of a quadratic B-spline gives three exact cubics,
            // with zero curvature at the parallel run and no abrupt turn at
            // the lane mouth. A small optional initial slope helps a shared
            // junction separate. It can never overshoot the parallel offset.
            if (approachDegrees.HasValue && !(approachDegrees >= 0 && approachDegrees < 90)) return false;
            double weight = approachDegrees.HasValue && Abs(offset) > .00001 ?
                Min(1, Tan(approachDegrees.Value * PI / 180) * taper / (3 * Abs(offset))) : 1;
            double Power(double x, int degree) => x <= 0 ? 0 : degree == 2 ? x * x : x * x * x;
            // Where the game checks for shoulder overlap, let the whole
            // first two thirds of the taper belong to the junction edge.
            // Repeating the first knot gives a quadratic velocity that
            // starts separating sooner. Its integral is two exact cubics.
            double Spline(double t, int n)
            {
                if (!clearJunction)
                    return Power(3 * t, n) - 3 * Power(3 * t - 1, n) + 3 * Power(3 * t - 2, n);
                if (n == 2) return 6 * (Power(1 - t, 2) - Power(1 - 1.5 * t, 2));
                return 6 * (1 - 3 * Power(1 - t, 3) + 2 * Power(1 - 1.5 * t, 3));
            }
            double Side(double t) => offset * (weight * (1 - (1 - t) * (1 - t) * (1 - t)) +
                (1 - weight) * Spline(t, 3) / 6);
            double Velocity(double t) => offset * (weight * 3 * (1 - t) * (1 - t) +
                (1 - weight) * 1.5 * Spline(t, 2));
            double Speed(double t) => Sqrt(taper * taper + Velocity(t) * Velocity(t));
            double Length(double end)
            {
                // Composite Simpson quadrature of the true horizontal speed.
                double sum = Speed(0) + Speed(end);
                for (int i = 1; i < 64; ++i) sum += (i % 2 == 0 ? 2 : 4) * Speed(end * i / 64);
                return sum * end / 192;
            }

            double arc = Length(1);
            // The entire fork, including every native subdivision of
            // the taper, stays in the plane of the junction. A slope on
            // the shared pavement removes road paint in Cities II.
            if (run == 0 && (rise ?? 0) != 0) return false;
            double height = rise ?? grade * run * .0075;
            double slope = run > 0 && rise.HasValue ? height / (.0075 * run) : rise.HasValue ? 0 : grade;
            if (!LanePose.Finite(slope) || !LanePose.Finite(height)) return false;
            LanePose At(double x, double y, double z) => new LanePose(
                origin.X + tx * x - ty * y, origin.Y + ty * x + tx * y, z, tx, ty);
            LanePose Control(double t, double handle = 0) => At(taper * (t + handle),
                Side(t) + Velocity(t) * handle, origin.Z);
            var curves = new List<LanePose[]>();
            var segments = new List<NativeSegment>();
            void Add(LanePose a, LanePose b, LanePose c, LanePose d)
            {
                var points = new[] { a, b, c, d };
                segments.Add(new NativeSegment(points));
                curves.Add(points);
            }

            // Keep the first node out of the shared junction. Long tapers are
            // partitioned exactly. All four vertical handles stay level.
            void Section(double from, double to, int parts)
            {
                for (int i = 0; i < parts; ++i)
                {
                    double a = from + (to - from) * i / parts;
                    double b = from + (to - from) * (i + 1) / parts;
                    Add(Control(a), Control(a, (b - a) / 3), Control(b, (a - b) / 3), Control(b));
                }
            }
            if (weight == 1) Section(0, 1, (int)Ceiling(arc / NativeFit.MaxLength));
            else if (!clearJunction) Section(0, 1, 3 * (int)Ceiling(arc / (3 * NativeFit.MaxLength)));
            else
            {
                double cut = Length(2.0 / 3);
                Section(0, 2.0 / 3, (int)Ceiling(cut / NativeFit.MaxLength));
                Section(2.0 / 3, 1, (int)Ceiling((arc - cut) / NativeFit.MaxLength));
            }
            if (run > 0)
            {
                // Elevation is quadratic or linear on each interval.
                // Convert it exactly to cubic handles without moving the
                // road sideways, even if a long run has extra nodes.
                var profile = VerticalCurve.Between(origin.Z, origin.Z + height, run);
                LanePose Straight(double x, double handle = 0) => At(taper + x + handle, offset,
                    profile.Height(x) + handle * profile.Grade(x) * .01);
                for (int k = 1; k < profile.Knots.Count; ++k)
                {
                    double lo = profile.Knots[k - 1], hi = profile.Knots[k];
                    int count = (int)Ceiling((hi - lo) / NativeFit.MaxLength);
                    for (int i = 0; i < count; ++i)
                    {
                        double a = lo + (hi - lo) * i / count, b = lo + (hi - lo) * (i + 1) / count;
                        Add(Straight(a), Straight(a, (b - a) / 3), Straight(b, (a - b) / 3), Straight(b));
                    }
                }
            }
            if (segments.Count > NativeFit.MaxSegments || !ConnectPath.TryFromBeziers(curves, out var path)) return false;
            fork = new ParallelFork(path, segments, arc, slope, height);
            return true;
        }
    }
}
