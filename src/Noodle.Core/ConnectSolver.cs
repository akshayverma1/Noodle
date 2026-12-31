using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Directed corners, free curves and straight chords.</summary>
    public static class ConnectSolver
    {
        internal const double SampleSpacing = .83;
        internal const int MaxSamples = 65536; // Bound preview allocations even for pathological fits.
        private static readonly double[] Fractions = { .26, .18, .35, .43, .10 };

        /// <summary>
        /// Grade is in percent. Bend shifts the middle to the right, along shifts it forward.
        /// Straight mode uses the chord direction. A failed G2 solve returns false without
        /// substituting a different curve. The caller checks lane eligibility and clearance.
        /// </summary>
        public static bool TrySolve(LanePose a, LanePose b, out ConnectPath path,
            bool straight = false, double entryGrade = 0, double bend = 0,
            bool eased = false, double transition = .26, double along = 0)
        {
            path = null;
            double distance = a.DistanceTo(b);
            if (!a.IsValid || !b.IsValid || !LanePose.Finite(entryGrade) || !LanePose.Finite(bend) || !LanePose.Finite(along)
                || !(transition >= .1 && transition <= .45) || !(distance >= .1 && distance <= (MaxSamples - 1) * SampleSpacing)) return false;

            ConnectPath curve;
            if (straight)
            {
                var points = new List<LanePose>();
                var pieces = new List<Clothoid>();
                // Include samples for the vertical profile even though the plan is linear.
                int count = (int)Ceiling(distance / SampleSpacing);
                double dx = b.X - a.X, dy = b.Y - a.Y;
                for (int i = 0; i <= count; i++)
                {
                    double t = (double)i / count;
                    points.Add(new LanePose(a.X + dx * t, a.Y + dy * t, 0, dx / distance, dy / distance));
                }
                pieces.Add(new Clothoid(0, 0, distance, 0, count));
                curve = new ConnectPath(points, pieces, a.Z, b.Z, entryGrade);
            }
            else if (HeadOn(a, b)) return false;
            else if (TryTurn(a, b, distance, entryGrade, eased, transition, out curve))
            {
                if ((Abs(bend) >= .01 || Abs(along) >= .01) && !curve.TryMoveBend(bend, along, out curve)) return false;
            }
            else if (ReturnTurn(a, b) || !TryBlend(a, b, out curve, eased, transition, entryGrade)) return false;
            else if ((Abs(bend) >= .01 || Abs(along) >= .01) && curve.Length >= 1)
            {
                var m = curve.At(curve.Length * .5);
                double k = m.Curvature - 15 * bend / (curve.Length * curve.Length + 6 * bend * bend);
                var mid = new LanePose(m.X - m.Ty * bend + m.Tx * along,
                    m.Y + m.Tx * bend + m.Ty * along, m.Z, m.Tx, m.Ty, k);
                var points = new List<LanePose>();
                var pieces = new List<Clothoid>();
                if (!AppendFit(a, mid, points, pieces, eased, transition)) return false;
                int grip = points.Count - 1;
                if (!AppendFit(mid, b, points, pieces, eased, transition)) return false;
                curve = new ConnectPath(points, pieces, a.Z, b.Z, entryGrade, grip: grip);
            }
            if (!LanePose.Finite(curve.ExitGrade) || !LanePose.Finite(curve.At(curve.Length * .5).Z)) return false;
            path = curve;
            return true;
        }

        // A turn constructed between tangent rays unwinds each end to a
        // straight first. At a break in a curved road that creates two extra
        // dips in curvature. Also fit the end curvatures directly and compare
        // the full turns, including any countersteering and the two joins.
        private static bool TryTurn(LanePose a, LanePose b, double distance, double grade, bool eased,
            double transition, out ConnectPath path)
        {
            bool returning = ReturnTurn(a, b);
            bool curved = Abs(a.Curvature) + Abs(b.Curvature) > 1e-8 ||
                eased && Abs(a.CurvatureRate) + Abs(b.CurvatureRate) > 1e-9;
            if (!curved || returning)
                return LoopSolver.TryCorner(a, b, distance, grade, eased, transition, out path);

            TryBlend(a, b, out path, eased, transition, grade, corner: true);
            if (LoopSolver.TryCorner(a, b, distance, grade, eased, transition, out var corner))
            {
                double radius = Max(1, distance * .5);
                if (path == null || AlignmentQuality.Measure(corner).Cost(radius) + 1e-6 <
                    AlignmentQuality.Measure(path).Cost(radius)) path = corner;
            }
            return path != null;
        }

        // Parallel carriageways going in opposite directions can be joined
        // by a single U-bend. Reject collinear head-on roads and cases
        // where the two free ends would turn to different sides.
        public static bool Opposing(LanePose a, LanePose b)
        {
            if (a.Tx * b.Tx + a.Ty * b.Ty > -.8660254) return false;
            double x = b.X - a.X, y = b.Y - a.Y;
            return (a.Tx * y - a.Ty * x) * (b.Tx * y - b.Ty * x) < -.01;
        }

        // At a long corner the tangent intersection is behind A and beyond B.
        // Both signed lengths in B - A = u A' + v B' are negative. One
        // negative length alone can be an ordinary S-curve or a crossover.
        public static bool ReturnTurn(LanePose a, LanePose b)
        {
            if (Opposing(a, b)) return true;
            double det = a.Tx * b.Ty - a.Ty * b.Tx;
            if (det * det <= 1e-12 * (a.Tx * a.Tx + a.Ty * a.Ty) * (b.Tx * b.Tx + b.Ty * b.Ty)) return false;
            double x = b.X - a.X, y = b.Y - a.Y;
            return (x * b.Ty - y * b.Tx) / det < 0 && (a.Tx * y - a.Ty * x) / det < 0;
        }

        private static bool HeadOn(LanePose a, LanePose b)
        {
            double x = b.X - a.X, y = b.Y - a.Y;
            return a.Tx * b.Tx + a.Ty * b.Ty < 0 &&
                Abs(a.Tx * y - a.Ty * x) < 1e-8 && Abs(b.Tx * y - b.Ty * x) < 1e-8;
        }

        // Tapers and offset roads use the entire span. Inserting a tangent at
        // a fork can put the first node inside the common road mouth.
        internal static bool TryBlend(LanePose a, LanePose b, out ConnectPath path,
            bool eased, double transition = .26, double grade = 0, bool corner = false)
        {
            path = null;
            if (!a.IsValid || !b.IsValid || !(transition >= .1 && transition <= .45)) return false;
            var points = new List<LanePose>();
            var pieces = new List<Clothoid>();
            if (!AppendFit(a, b, points, pieces, eased, transition)) return false;
            var curve = new ConnectPath(points, pieces, a.Z, b.Z, grade, corner: corner);
            if (!LanePose.Finite(curve.ExitGrade) || !LanePose.Finite(curve.At(curve.Length * .5).Z)) return false;
            path = curve;
            return true;
        }

        internal static bool AppendFit(LanePose a, LanePose b, List<LanePose> points, List<Clothoid> pieces,
            bool eased, double transition)
        {
            double chord = a.DistanceTo(b);
            if (!(chord >= .1 && chord <= MaxSamples * SampleSpacing)) return false;
            double heading = Atan2(b.Y - a.Y, b.X - a.X);
            double start = LoopSolver.Wrap(Atan2(a.Ty, a.Tx) - heading);
            double turn = LoopSolver.Wrap(Atan2(b.Ty, b.Tx) - heading) - start;
            Fit best = null;
            // Near a U-turn also try the wrapped heading difference.
            int alternatives = Abs(turn) > PI - .18 ? 2 : 1;
            for (int j = 0; j < alternatives; j++)
            {
                foreach (double fraction in Fractions)
                {
                    double f = fraction == .26 ? transition : fraction;
                    var fit = Solve(chord, start, j == 0 ? turn : LoopSolver.Wrap(turn), a.Curvature, b.Curvature, f,
                        eased, a.CurvatureRate, b.CurvatureRate);
                    if (fit == null) continue;
                    if (best == null || fit.Score < best.Score) best = fit;
                    break;
                }
            }
            if (best == null) return false;

            double theta = start + heading;
            if (points.Count == 0) points.Add(new LanePose(a.X, a.Y, 0, Cos(theta), Sin(theta)));
            for (int i = 0; i < 3; i++)
            {
                double k0 = best.K[i] / best.Length, k1 = best.K[i + 1] / best.Length;
                double length = best.Spans[i] * best.Length;
                double m = eased && i == 0 ? a.CurvatureRate : 0;
                double n = eased && i == 2 ? b.CurvatureRate : 0;
                double steps = Max(6, Max(Ceiling(length / SampleSpacing), Ceiling(Max(Abs(k0), Abs(k1)) * length / .018)));
                if (!(steps <= MaxSamples - points.Count)) return false;
                int first = points.Count - 1;
                var piece = new Clothoid(k0, k1, length, first, first + (int)steps, eased, m, n);
                theta = piece.AppendSamples(points, theta);
                pieces.Add(piece);
            }
            int last = points.Count - 1;
            if (!(points[last].DistanceTo(b) <= .001)) return false;
            points[last] = new LanePose(b.X, b.Y, 0, Cos(theta), Sin(theta));
            return true;
        }

        private sealed class Fit
        {
            public double[] K, Spans;
            public double Length, X, Y, Score;
            public double Cost => X * X + Y * Y;
        }

        // euler.js normalises the three clothoids to total length 1. Total
        // turn fixes the mean internal curvature. Solve for log length and
        // the remaining curvature difference using a damped Newton step.
        private static Fit Solve(double chord, double start, double turn, double ka, double kb, double f,
            bool eased, double ra, double rb)
        {
            double[] spans = { f, 1 - 2 * f, f };
            double[] Knots(double length, double offset)
            {
                double k0 = ka * length, k3 = kb * length;
                double change = eased ? f * f * length * length * (ra - rb) / 12 : 0;
                double mean = (turn - .5 * f * (k0 + k3) - change) / (1 - f);
                return new[] { k0, mean + offset, mean - offset, k3 };
            }

            Fit Evaluate(double logLength, double offset)
            {
                double length = Exp(logLength);
                double[] k = Knots(length, offset);
                double theta = start, x = 0, y = 0;
                for (int i = 0; i < 3; i++)
                {
                    double m = eased && i == 0 ? ra * length * length : 0;
                    double n = eased && i == 2 ? rb * length * length : 0;
                    Integrate(theta, k[i], k[i + 1], spans[i], 0, 1, ref x, ref y, eased, m, n);
                    theta += TurnAt(1, k[i], k[i + 1], spans[i], eased, m, n);
                }
                return new Fit { K = k, Spans = spans, Length = length, X = x * length / chord - 1, Y = y * length / chord };
            }

            double meanAngle = start + turn / 2;
            double logL = Log(chord * (1 + Min(1.5, turn * turn / 22 + meanAngle * meanAngle * .13)));
            double MeanHeading(double offset)
            {
                double[] k = Knots(Exp(logL), offset);
                double theta = start, sum = 0;
                for (int i = 0; i < 3; i++)
                {
                    double h = spans[i];
                    double m = eased && i == 0 ? ra * Exp(2 * logL) : 0;
                    double n = eased && i == 2 ? rb * Exp(2 * logL) : 0;
                    sum += theta * h + h * h * (eased ? .35 * k[i] + .15 * k[i + 1] + h * (m / 20 - n / 30)
                        : (2 * k[i] + k[i + 1]) / 6);
                    theta += TurnAt(1, k[i], k[i + 1], h, eased, m, n);
                }
                return sum;
            }

            double baseline = MeanHeading(0);
            double p = -baseline / (MeanHeading(1) - baseline);
            var v = Evaluate(logL, p);
            for (int i = 0; i < 14 && v.Cost > 2e-20; i++)
            {
                const double e = 1e-5;
                var u = Evaluate(logL + e, p);
                var w = Evaluate(logL, p + e);
                double a = (u.X - v.X) / e, b = (w.X - v.X) / e;
                double c = (u.Y - v.Y) / e, d = (w.Y - v.Y) / e;
                double det = a * d - b * c;
                if (!LanePose.Finite(det) || Abs(det) < 1e-11) return null;
                double dl = (b * v.Y - d * v.X) / det, dp = (c * v.X - a * v.Y) / det;
                bool improved = false;
                for (double step = 1; step > .001; step *= .5)
                {
                    double l1 = logL + dl * step, p1 = p + dp * step;
                    if (l1 > Log(chord * 5) || l1 < Log(chord * .68) || Abs(p1) > 50) continue;
                    var next = Evaluate(l1, p1);
                    if (!(next.Cost < v.Cost)) continue;
                    logL = l1;
                    p = p1;
                    v = next;
                    improved = true;
                    break;
                }
                if (!improved) break;
            }
            if (!(v.Cost <= 1e-14) || v.Length > 4.7 * chord) return null;

            double energy = 0;
            for (int i = 0; i < 3; i++)
            {
                double s = v.K[i], t = v.K[i + 1];
                energy += spans[i] * (s * s + s * t + t * t) / 3;
            }
            v.Score = energy * chord / v.Length + 3 * (v.Length / chord - 1);
            return v;
        }

        internal static double TurnAt(double t, double k0, double k1, double length,
            bool eased = false, double m = 0, double n = 0) =>
            !eased ? length * t * (k0 + .5 * t * (k1 - k0)) :
            length * t * (k0 + (k1 - k0) * t * t * (1 - .5 * t) +
                length * t * (m * (.5 + t * (-2.0 / 3 + t * .25)) + n * t * (-1.0 / 3 + t * .25)));

        // Eight-point Gauss-Legendre nodes and weights on [0,1].
        private static readonly double[] Nodes =
        {
            .0198550717512319, .101666761293187, .237233795041836, .408282678752175,
            .591717321247825, .762766204958164, .898333238706813, .980144928248768
        };
        private static readonly double[] Weights =
        {
            .0506142681451881, .111190517226687, .156853322938944, .181341891689181,
            .181341891689181, .156853322938944, .111190517226687, .0506142681451881
        };

        internal static void Integrate(double theta, double k0, double k1, double length,
            double lo, double hi, ref double x, ref double y, bool eased = false, double m = 0, double n = 0)
        {
            double dx = 0, dy = 0;
            int parts = eased && lo == 0 && hi == 1 ? 3 : 1;
            double width = (hi - lo) / parts;
            for (int j = 0; j < parts; j++)
            for (int i = 0; i < Nodes.Length; i++)
            {
                double t = lo + (j + Nodes[i]) * width;
                double a = theta + TurnAt(t, k0, k1, length, eased, m, n);
                dx += Weights[i] * Cos(a);
                dy += Weights[i] * Sin(a);
            }
            x += dx * length * width;
            y += dy * length * width;
        }
    }
}
