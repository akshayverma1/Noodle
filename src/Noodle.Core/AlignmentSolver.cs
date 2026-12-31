using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    // Keep the metric independent of the number of game segments. A connection
    // can be tangent at every node and still make the driver countersteer.
    public readonly struct AlignmentQuality
    {
        public readonly double Length, Peak, Variation, Turn, Sweep, Energy;
        public readonly int Reversals;
        // Total steering against the net turn. Unlike the count above,
        // retain sub-degree corrections on long, mostly straight runs.
        public double CounterTurn => Max(0, Turn - Abs(Sweep)) * .5;
        public double Radius => Peak > 1e-8 ? 1 / Peak : double.PositiveInfinity;

        private AlignmentQuality(double length, double peak, double variation, double turn,
            double sweep, double energy, int reversals)
        {
            Length = length;
            Peak = peak;
            Variation = variation;
            Turn = turn;
            Sweep = sweep;
            Energy = energy;
            Reversals = reversals;
        }

        // A preference only. Saturate the effect of an unavoidable sharp
        // bend so the rest of a long route still benefits from a better fit.
        public double Cost(double radius)
        {
            double r = Max(1, radius);
            double tight = Max(0, r * Peak - 1);
            return .002 * Length + Turn + 4 * CounterTurn +
                r * (.7 * Peak + .35 * Variation + .75 * Energy) +
                tight * tight / (1 + tight) + .09 * Reversals;
        }

        internal struct Trace
        {
            private LanePose last;
            private double length, peak, variation, turn, sweep, energy, bend;
            private int direction, previous, reversals;
            private bool started;

            private void FinishBend()
            {
                // Ignore sub-degree noise in a native cubic approximation.
                if (bend > PI / 180)
                {
                    if (previous != 0 && previous != direction) ++reversals;
                    previous = direction;
                }
                bend = 0;
            }

            internal void Add(LanePose p)
            {
                if (started)
                {
                    double d = p.DistanceTo(last);
                    double a = Atan2(last.Tx * p.Ty - last.Ty * p.Tx, last.Tx * p.Tx + last.Ty * p.Ty);
                    length += d;
                    sweep += a;
                    turn += Abs(a);
                    if (Abs(a) > 1e-8)
                    {
                        if (direction != Sign(a)) FinishBend();
                        direction = Sign(a);
                        bend += Abs(a);
                    }
                    variation += Abs(p.Curvature - last.Curvature);
                    energy += d * (p.Curvature * p.Curvature + last.Curvature * last.Curvature) / 2;
                }
                started = true;
                peak = Max(peak, Abs(p.Curvature));
                last = p;
            }

            internal AlignmentQuality Finish()
            {
                FinishBend();
                return new AlignmentQuality(length, peak, variation, turn, sweep, energy, reversals);
            }
        }

        public static AlignmentQuality Measure(ConnectPath path)
        {
            var sum = new Trace();
            foreach (var point in path.Points) sum.Add(point);
            return sum.Finish();
        }

        public static AlignmentQuality Measure(IReadOnlyList<LanePose[]> curves)
        {
            if (!TryMeasure(curves, out var quality)) throw new ArgumentException("A curve has no travel direction.");
            return quality;
        }

        internal static bool TryMeasure(IReadOnlyList<LanePose[]> curves, out AlignmentQuality result)
        {
            result = default;
            if (curves == null || curves.Count == 0) return false;
            var sum = new Trace();
            foreach (var c in curves)
            {
                if (c?.Length != 4) return false;
                var curve = new NativeSegment(c);
                int count = (int)Min(128, Max(20, Ceiling(c[0].DistanceTo(c[3]) / 2)));
                for (int j = 0; j <= count; ++j)
                {
                    var p = curve.At((double)j / count);
                    if (!p.IsValid) return false;
                    sum.Add(p);
                }
            }
            result = sum.Finish();
            return true;
        }
    }

    public static class AlignmentSolver
    {
        public static double Preference(bool rail, bool path) => rail ? 240 : path ? 12 : 120;

        // The map tool and the planner use the same horizontal fit, including
        // the user's bend adjustment. Modes change the target radius only.
        public static bool TryJoin(LanePose a, LanePose b, out ConnectPath path, bool auto,
            bool straight, double preferredRadius, double entryGrade, bool eased, double bend = 0,
            double along = 0, double transition = .26, double gradeLimit = double.PositiveInfinity)
        {
            if (!auto || straight)
                return ConnectSolver.TrySolve(a, b, out path, straight, entryGrade, bend, eased, transition, along);
            if (!TryConnect(a, b, out path, preferredRadius, entryGrade, eased, transition, gradeLimit)) return false;
            return bend == 0 && along == 0 || path.TryMoveBend(bend, along, out path);
        }

        // A fixed heading in the interpolating spline uses up the freedom
        // normally used to match curvature. Refit the end spans with the
        // same transition as a direct Connect. Keep the spline when fitting
        // a conflicting fixed guide would introduce worse countersteering.
        public static bool TryGuided(IReadOnlyList<LanePose> knots, out ConnectPath path,
            double preferredRadius, bool eased, bool lockStart, bool lockEnd,
            IReadOnlyList<bool> straight = null)
        {
            if (!ThroughSolver.TrySolve(knots, out path, eased, lockStart: lockStart,
                lockEnd: lockEnd, straight: straight)) return false;
            if ((!lockStart && !lockEnd) || straight != null || knots.Count < 3) return true;
            int last = knots.Count - 1;
            var source = path;
            var a = knots[0];
            var b = knots[last];
            double mismatch = (lockStart ? Abs(source.At(0).Curvature - a.Curvature) : 0) +
                (lockEnd ? Abs(source.At(source.Length).Curvature - b.Curvature) : 0);
            if (mismatch < 1e-7) return true;
            var natural = AlignmentQuality.Measure(source);
            double best = natural.Cost(preferredRadius) + .85 * preferredRadius * mismatch;
            foreach (var fraction in new[] { .26, .16, .4 })
            {
                var points = new List<LanePose>();
                var pieces = new List<Clothoid>();
                var start = lockStart ? a : source.At(0);
                for (int i = 0; i < last; i++)
                {
                    var end = i + 1 == last && lockEnd ? b : source.At(source.EndStation(i));
                    if (i == 0 && lockStart || i + 1 == last && lockEnd)
                    {
                        if (!ConnectSolver.AppendFit(start, end, points, pieces, eased, fraction)) break;
                    }
                    else
                    {
                        var arc = source.Pieces[i];
                        if (points.Count == 0) points.Add(start);
                        int first = points.Count - 1;
                        for (int j = arc.First + 1; j <= arc.Last; j++) points.Add(source.Points[j]);
                        pieces.Add(new Clothoid(arc.Start, arc.End, arc.Length, first, points.Count - 1, arc.Eased));
                    }
                    start = end;
                    if (i + 1 < last) continue;
                    var candidate = new ConnectPath(points, pieces, a.Z, b.Z, 0);
                    var quality = AlignmentQuality.Measure(candidate);
                    if (quality.Reversals > natural.Reversals) continue;
                    double score = quality.Cost(preferredRadius);
                    if (score < best) { best = score; path = candidate; }
                }
            }
            return true;
        }

        // All candidates keep both contacts exactly. A caller allowing the
        // take-off to slide along a road also compares these costs at each pick.
        public static bool TryConnect(LanePose a, LanePose b, out ConnectPath path,
            double preferredRadius, double entryGrade = 0, bool eased = true, double transition = .26,
            double gradeLimit = double.PositiveInfinity)
        {
            ConnectPath best = null;
            double cost = double.PositiveInfinity;
            void Consider(ConnectPath candidate)
            {
                var q = AlignmentQuality.Measure(candidate);
                double excess = Max(0, 100 * Abs(b.Z - a.Z) / candidate.Length - gradeLimit);
                double value = q.Cost(preferredRadius) + 4 * excess;
                if (value < cost - 1e-6) { best = candidate; cost = value; }
            }
            path = null;
            if (!a.IsValid || !b.IsValid || !LanePose.Finite(preferredRadius) ||
                !LanePose.Finite(entryGrade) || !(transition >= .1 && transition <= .45)) return false;
            double span = a.DistanceTo(b);
            if (!(span >= .1 && span <= (ConnectSolver.MaxSamples - 1) * ConnectSolver.SampleSpacing)) return false;

            if (ConnectSolver.TrySolve(a, b, out var direct, false, entryGrade, 0, eased, transition))
                Consider(direct);
            bool returning = ConnectSolver.ReturnTurn(a, b);
            if (best == null || AlignmentQuality.Measure(best).Turn >= 1e-5)
            {
                foreach (double f in new[] { .16, .35, .43 })
                {
                    if (Abs(f - transition) < .001) continue;
                    if (ConnectSolver.TrySolve(a, b, out var other, false, entryGrade, 0, eased, f))
                        Consider(other);
                }
                // A long tangent ahead of a turn can remove a second bend
                // near the landing. Only use a straight where the contact
                // itself is straight. Never flatten the end of a curved road.
                if (!returning && span > 16)
                {
                    bool first = CanExtend(a), last = CanExtend(b);
                    foreach (double f in new[] { .14, .32, .52 })
                    {
                        double lead = span * f;
                        if (first && WithTangents(a, b, lead, 0, entryGrade, eased, transition, out var start)) Consider(start);
                        if (last && WithTangents(a, b, 0, lead, entryGrade, eased, transition, out var finish)) Consider(finish);
                        if (first && last && f < .5 &&
                            WithTangents(a, b, lead, lead, entryGrade, eased, transition, out var both)) Consider(both);
                    }
                }
            }
            path = best;
            return path != null;
        }

        private static bool CanExtend(LanePose p) => Abs(p.Curvature) < 1e-8 && Abs(p.CurvatureRate) < 1e-8;

        private static bool WithTangents(LanePose a, LanePose b, double before, double after,
            double grade, bool eased, double transition, out ConnectPath result)
        {
            result = null;
            LanePose Along(LanePose p, double d) => new LanePose(p.X + d * p.Tx, p.Y + d * p.Ty, p.Z, p.Tx, p.Ty, p.Curvature, p.CurvatureRate);
            var l = Along(a, before);
            var r = Along(b, -after);
            double x = r.X - l.X, y = r.Y - l.Y;
            if (x * a.Tx + y * a.Ty <= 0 || x * b.Tx + y * b.Ty <= 0) return false;
            var points = new List<LanePose> { a };
            var pieces = new List<Clothoid>();
            bool Straight(LanePose p, LanePose q, double length)
            {
                if (length <= 0) return true;
                int steps = (int)Ceiling(length / ConnectSolver.SampleSpacing);
                if (steps > ConnectSolver.MaxSamples - points.Count) return false;
                int start = points.Count - 1;
                for (int j = 1; j < steps; j++) points.Add(Along(p, j * length / steps));
                points.Add(q);
                pieces.Add(new Clothoid(0, 0, length, start, start + steps));
                return true;
            }
            if (!Straight(a, l, before) || !ConnectSolver.AppendFit(l, r, points, pieces, eased, transition) ||
                !Straight(r, b, after)) return false;
            result = new ConnectPath(points, pieces, a.Z, b.Z, grade);
            return true;
        }
    }
}
