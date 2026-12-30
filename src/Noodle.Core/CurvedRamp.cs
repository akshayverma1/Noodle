using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    public sealed partial class ParallelFork
    {
        // A and B bound a stretch of the actual through road, oriented
        // away from the split (also for an entrance). The local x coordinate
        // is distance along that road, not distance along its first tangent.
        public static bool TryFollow(IReadOnlyList<LanePose[]> guide, double mouth, double offset,
            double taper, double halfWidth, out ParallelFork fork, double approachDegrees = 0,
            bool clearJunction = false, double? grade = null, double? rise = null)
        {
            fork = null;
            if (!(halfWidth >= 0) || !LanePose.Finite(mouth) || !LanePose.Finite(grade ?? 0) ||
                !LanePose.Finite(rise ?? 0) || !ConnectPath.TryFromBeziers(guide, out var road)) return false;
            taper = Min(taper, road.Length);
            double run = road.Length - taper;
            if (run < .001) { taper = road.Length; run = 0; }
            if (run == 0 && (rise ?? grade ?? 0) != 0) return false;
            if (!TryCreate(new LanePose(0, mouth, 0, 1, 0), offset - mouth, taper, 0, 0, null,
                out var lateral, approachDegrees, clearJunction)) return false;

            bool matchHeight = !grade.HasValue && !rise.HasValue;
            var curves = new List<LanePose[]>();
            // An offset of a cubic is generally not a cubic. Transform its
            // derivative too, then subdivide where the intermediate gap or
            // heading would drift. This also handles a taper across a seam.
            bool Project(NativeSegment local, double t, out LanePose p, out double dz)
            {
                var point = local.At(t, out double speed);
                var axis = road.At(point.X);
                double scale = ParallelFit.OffsetScale(axis, point.Y);
                double dx = speed * point.Tx, dy = speed * point.Ty;
                p = new LanePose(axis.X - axis.Ty * point.Y, axis.Y + axis.Tx * point.Y,
                    matchHeight ? axis.Z : road.At(0).Z, dx * scale * axis.Tx - dy * axis.Ty,
                    dx * scale * axis.Ty + dy * axis.Tx);
                dz = matchHeight ? dx * road.GradeAt(point.X) * .01 : 0;
                return p.IsValid && dx > 0 && scale > halfWidth * Abs(axis.Curvature) && LanePose.Finite(dz);
            }
            LanePose Handle(LanePose p, double dz, double fraction) =>
                new LanePose(p.X + p.Tx * fraction, p.Y + p.Ty * fraction, p.Z + dz * fraction, 1, 0);

            bool Fit(NativeSegment local, double from, double to, int depth)
            {
                if (curves.Count >= NativeFit.MaxSegments * 2 ||
                    !Project(local, from, out var a, out double za) ||
                    !Project(local, to, out var b, out double zb)) return false;
                double span = to - from;
                var controls = new[] { a, Handle(a, za, span / 3), Handle(b, zb, -span / 3), b };
                var fit = new NativeSegment(controls);
                bool split = a.DistanceTo(b) > NativeFit.MaxLength;
                for (int i = 1; i < 16 && !split; ++i)
                {
                    double t = i / 16d;
                    if (!Project(local, from + span * t, out var q, out _)) return false;
                    var trial = fit.At(t);
                    double sin = Abs(q.Tx * trial.Ty - q.Ty * trial.Tx) / Sqrt(q.Tx * q.Tx + q.Ty * q.Ty);
                    split = !trial.IsValid || trial.DistanceTo(q) > .018 || Abs(trial.Z - q.Z) > .02 ||
                        sin > .002 || trial.FoldsInsideEdge(2 * halfWidth);
                }
                if (!split) { curves.Add(controls); return true; }
                double mid = (from + to) / 2;
                return depth < 9 && Fit(local, from, mid, depth + 1) && Fit(local, mid, to, depth + 1);
            }

            foreach (var section in lateral.Segments)
                if (!Fit(section, 0, 1, 0)) return false;
            int mark = curves.Count;
            if (run > 0)
            {
                LanePose Point(double u) => new LanePose(taper + u * run, offset, 0, 1, 0);
                var line = new NativeSegment(new[] { Point(0), Point(1d / 3), Point(2d / 3), Point(1) });
                int count = (int)Ceiling(run / NativeFit.MaxLength);
                for (int j = 0; j < count; ++j)
                    if (!Fit(line, (double)j / count, (double)(j + 1) / count, 0)) return false;
            }
            var chosen = SpanReduction.Reduce(curves, i => i == mark, out var index, halfWidth, .022);
            if (chosen.Length > NativeFit.MaxSegments) return false;
            mark = index[mark];
            var lengths = new double[chosen.Length + 1];
            for (int i = 0; i < chosen.Length; ++i)
                lengths[i + 1] = lengths[i] + ThroughSolver.MeasureRun(chosen[i]);
            double start = lengths[mark], length = lengths[chosen.Length] - start;
            double height = matchHeight ? road.At(road.Length).Z - road.At(0).Z : rise ?? grade.Value * length * .0075;
            if (!matchHeight && length < .001 && height != 0) return false;
            double slope = length > .001 && !matchHeight ? height / (.0075 * length) : grade ?? 0;

            // Recompute on the ramp's own length. Four percent on an
            // inside bend should not steepen just because the road is longer.
            if (!matchHeight && height != 0)
            {
                double z = road.At(0).Z;
                var profile = VerticalCurve.Between(z, z + height, length);
                var lifted = new List<LanePose[]>(chosen.Length + 2);
                for (int i = 0; i < mark; ++i) lifted.Add(chosen[i]);
                for (int i = mark; i < chosen.Length; ++i)
                {
                    var c = chosen[i];
                    double a = lengths[i] - start, b = lengths[i + 1] - start;
                    var segment = new NativeSegment(c);
                    double t = 0, s = a;
                    void Add(double until, double end)
                    {
                        var l = segment.At(t, out double lu);
                        var r = segment.At(until, out double ru);
                        LanePose Lift(LanePose p, double at, double handle = 0) =>
                            new LanePose(p.X + handle * p.Tx, p.Y + handle * p.Ty,
                                profile.Height(at) + handle * profile.Grade(at) * .01, 1, 0);
                        lifted.Add(new[] { Lift(l, s), Lift(l, s, lu * (until - t) / 3),
                            Lift(r, end, -ru * (until - t) / 3), Lift(r, end) });
                        s = end;
                        t = until;
                    }
                    foreach (double cut in profile.Knots)
                    {
                        if (cut - s < NativeFit.MinimumSpan || b - cut < NativeFit.MinimumSpan) continue;
                        double lo = t, hi = 1;
                        for (int step = 0; step < 22; ++step)
                        {
                            double mid = (lo + hi) / 2;
                            if (ThroughSolver.MeasureRun(c, mid) < cut - a) lo = mid;
                            else hi = mid;
                        }
                        Add((lo + hi) / 2, cut);
                    }
                    Add(1, b);
                }
                if (lifted.Count > NativeFit.MaxSegments) return false;
                chosen = lifted.ToArray();
            }
            if (!ConnectPath.TryFromBeziers(chosen, out var path)) return false;
            var segments = new List<NativeSegment>(chosen.Length);
            foreach (var c in chosen) segments.Add(new NativeSegment(c));
            fork = new ParallelFork(path, segments, start, slope, height);
            return true;
        }
    }
}
