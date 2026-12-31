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
            bool clearJunction = false, double? grade = null, double? rise = null,
            IReadOnlyList<double> connectedOffsets = null)
        {
            fork = null;
            if (guide == null || !(halfWidth >= 0) || !LanePose.Finite(mouth) || !LanePose.Finite(grade ?? 0) ||
                !LanePose.Finite(rise ?? 0)) return false;
            // Only a surveyed run with known shared nodes can cross a stagger
            // between road centres. The new ramp itself must be continuous.
            ConnectPath road;
            if (connectedOffsets != null)
            {
                if (connectedOffsets.Count != guide.Count) return false;
                // Pitched decks can stagger the mouths vertically too. The
                // surveyed profile may jump, the finished ramp never can.
                road = ConnectPath.ExistingProfile(guide);
                if (road == null) return false;
            }
            else if (!ConnectPath.TrySurvey(guide, out road)) return false;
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
            // Use metres along the guide for both the taper and parallel run.
            // Recovered x need not be linear after nearby cubics are joined.
            bool OffsetAt(double s, int i, out LanePose p, out double dz)
            {
                double y = connectedOffsets?[i] ?? offset, dy = 0;
                if (s < taper)
                {
                    int j = 0;
                    while (j + 1 < lateral.Segments.Count && lateral.Segments[j].D.X < s) ++j;
                    var section = lateral.Segments[j];
                    double t = (s - section.A.X) / (section.D.X - section.A.X);
                    var point = section.At(t, out double speed);
                    for (int step = 0; step < 4 && Abs(point.X - s) > 1e-7; ++step)
                    {
                        t = Max(0, Min(1, t + (s - point.X) / (point.Tx * speed)));
                        point = section.At(t, out speed);
                    }
                    y += point.Y - offset;
                    dy = point.Ty / point.Tx;
                }
                var axis = road.At(s);
                double scale = ParallelFit.OffsetScale(axis, y);
                p = new LanePose(axis.X - axis.Ty * y, axis.Y + axis.Tx * y,
                    matchHeight ? axis.Z : road.At(0).Z, scale * axis.Tx - dy * axis.Ty,
                    scale * axis.Ty + dy * axis.Tx);
                dz = matchHeight ? road.GradeAt(s) * .01 : 0;
                return p.IsValid && scale > halfWidth * Abs(axis.Curvature) && LanePose.Finite(dz);
            }
            LanePose Handle(LanePose p, double dz, double fraction) =>
                new LanePose(p.X + p.Tx * fraction, p.Y + p.Ty * fraction, p.Z + dz * fraction, 1, 0);

            // Offsetting two slightly different headings leaves a gap or
            // overlap at their node. Ease across just that neighbourhood,
            // keeping the actual offsets, grades and directions on both sides.
            var ends = new double[guide.Count];
            var blends = new (double reach, NativeSegment curve)[guide.Count];
            for (int i = 0; i < guide.Count; ++i)
            {
                var section = road.SurveySection(i);
                ends[i] = section.End;
                if (i == 0) continue;
                double seam = section.Start;
                var a = road.At(seam);
                var b = section.First;
                double turn = Sqrt((a.Tx - b.Tx) * (a.Tx - b.Tx) + (a.Ty - b.Ty) * (a.Ty - b.Ty));
                double shift = a.DistanceTo(b) + Abs((connectedOffsets?[i] ?? offset) - (connectedOffsets?[i - 1] ?? offset));
                if (turn < 1e-5 && shift < .001 && Abs(a.Z - b.Z) < .001 &&
                    Abs(a.Curvature - b.Curvature) * Abs(offset) < .001 &&
                    (!matchHeight || Abs(road.GradeAt(seam) - road.GradeAt(seam + .0001)) < .05)) continue;
                double room = Min(section.End - seam, seam - (i == 1 ? 0 : ends[i - 2]));
                double heightStep = matchHeight ? Abs(a.Z - b.Z) : 0;
                double reach = Min(.48 * room, Min(40, 6 + 120 * turn + 8 * Sqrt(shift) + 12 * heightStep));
                if (!OffsetAt(seam - reach, i - 1, out var l, out var zl) ||
                    !OffsetAt(seam + reach, i, out var r, out var zr)) return false;
                blends[i] = (reach, new NativeSegment(new[] {
                    l, Handle(l, zl, 2 * reach / 3), Handle(r, zr, -2 * reach / 3), r }));
            }

            bool Project(double s, out LanePose p, out double dz)
            {
                int i = System.Array.BinarySearch(ends, s);
                if (i < 0) i = Min(~i, ends.Length - 1);
                for (int j = Max(i, 1); j <= Min(i + 1, ends.Length - 1); ++j)
                {
                    var (reach, curve) = blends[j];
                    double d = s - ends[j - 1];
                    if (reach == 0 || Abs(d) > reach) continue;
                    double t = .5 * (1 + d / reach);
                    var q = curve.At(t, out double speed);
                    speed /= 2 * reach;
                    p = new LanePose(q.X, q.Y, q.Z, q.Tx * speed, q.Ty * speed);
                    dz = speed * curve.GradeAt(t) * .01;
                    return p.IsValid && !q.FoldsInsideEdge(2 * halfWidth) && LanePose.Finite(dz);
                }
                return OffsetAt(s, i, out p, out dz);
            }

            bool Fit(double from, double to, int depth)
            {
                if (curves.Count >= NativeFit.MaxSegments * 2 ||
                    !Project(from, out var a, out double za) ||
                    !Project(to, out var b, out double zb)) return false;
                double span = to - from;
                var controls = new[] { a, Handle(a, za, span / 3), Handle(b, zb, -span / 3), b };
                var fit = new NativeSegment(controls);
                bool split = a.DistanceTo(b) > NativeFit.MaxLength;
                for (int i = 1; i < 16 && !split; ++i)
                {
                    double t = i / 16d;
                    if (!Project(from + span * t, out var q, out _)) return false;
                    var trial = fit.At(t);
                    double sin = Abs(q.Tx * trial.Ty - q.Ty * trial.Tx) / Sqrt(q.Tx * q.Tx + q.Ty * q.Ty);
                    split = !trial.IsValid || trial.DistanceTo(q) > .018 || Abs(trial.Z - q.Z) > .02 ||
                        sin > .002 || trial.FoldsInsideEdge(2 * halfWidth);
                }
                if (!split) { curves.Add(controls); return true; }
                double mid = (from + to) / 2;
                return depth < 9 && Fit(from, mid, depth + 1) && Fit(mid, to, depth + 1);
            }

            foreach (var section in lateral.Segments)
                if (!Fit(section.A.X, section.D.X, 0)) return false;
            int mark = curves.Count;
            if (run > 0)
            {
                int count = (int)Ceiling(run / NativeFit.MaxLength);
                for (int j = 0; j < count; ++j)
                    if (!Fit(taper + run * j / count, taper + run * (j + 1) / count, 0)) return false;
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
