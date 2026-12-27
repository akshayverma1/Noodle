using System;
using static System.Math;

namespace Noodle.Core
{
    public static partial class LoopSolver
    {
        // Scale the loop diameter with the diagonal of the available span.
        // A second term leaves room for the pavement on close picks. This is
        // a compact default, independent of the orientation search below.
        public static double SuggestRadius(double span, double width) =>
            Ceiling(Sqrt(span * span / 12 + 16 * width * width));

        // The inside edge must have positive radius. The level tangent on
        // each side must also span the projected width at this crossing angle.
        // Round outwards to the centimetre displayed by the controls.
        public static double RadiusFloor(double halfWidth, double angle = 0, double ratio = SpiralRatio,
            bool eased = false)
        {
            double inside = (Floor(halfWidth * 100) + 1) / 100;
            if (angle <= 0 || angle >= PI || halfWidth == 0) return inside;
            double factor = Span(2 * PI - angle, Min(ratio, .82 * angle), eased) / (2 * Cos(angle / 2));
            double projected = Footprint(halfWidth, angle);
            return factor > 0 ? Max(inside, Ceiling(projected * 100 / factor) / 100) : inside;
        }

        private static double Footprint(double halfWidth, double angle) =>
            halfWidth * (1 + Abs(Cos(angle))) / Sin(angle);

        // Use the same flat allowance for an automatic crossing and a dragged loop.
        private static double IdealDeck(double footprint, double angle) => footprint + 8 + 2 / Sin(angle);

        // Keep some approach length for the climb, but never shorten a
        // level deck into the projected width of the crossing itself. Keep
        // extra flat length on the straight, clear of the approach spiral.
        private static double Deck(double footprint, double ideal, double approach, double straight) =>
            Max(footprint, Min(Min(ideal, .7 * approach), Min(straight, NativeFit.MaxLength * .5)));

        // A change of radius dilates only the arc and its spirals about the
        // crossing. All approach bends, the crossing point and both tangents
        // stay in place. Reusing this layout also avoids fitting new approach
        // angles on each pointer event.
        internal sealed class Alignment
        {
            internal readonly Layout Shape;
            internal readonly LanePose start, end;
            internal readonly bool eased;
            internal readonly double width, ratio;

            internal Alignment(LanePose a, LanePose b, double halfWidth, bool smooth, double spiral, Layout shape)
            {
                start = a;
                end = b;
                width = halfWidth;
                eased = smooth;
                ratio = spiral;
                Shape = shape;
            }

            internal bool Matches(LanePose a, LanePose b, double halfWidth, bool smooth, double spiral, bool? right) =>
                width == halfWidth && eased == smooth && ratio == spiral &&
                (!right.HasValue || right.Value == (Shape.Sweep > 0)) && start.Equals(a) && end.Equals(b);
        }

        private readonly struct CrossingCandidate : IComparable<CrossingCandidate>
        {
            internal readonly Layout Shape;
            internal readonly double Score, Radius;
            public int CompareTo(CrossingCandidate other) => Score.CompareTo(other.Score);
            internal CrossingCandidate(Layout shape, double score, double radius)
            {
                Shape = shape;
                Score = score;
                Radius = radius;
            }
        }

        // A rising or descending loop must cross its own path. From A, turn
        // onto the first tangent and pass through C. The main turn returns
        // along the other tangent, passing through C again on the way to B.
        // The exterior turns have their own radii, so parallel, opposing and
        // offset approaches do not impose a radius on the main arc.
        public static bool TryCrossing(LanePose a, LanePose b, double radius, bool? right, bool over,
            double clearance, double grade, double? rise, out ConnectPath path, bool eased = false,
            double ratio = SpiralRatio, double halfWidth = 0, Func<ConnectPath, bool> accept = null,
            LoopCrossing previous = null, bool clampToMinimum = false, double flatStart = 0, double flatEnd = 0,
            double gradeLimit = double.PositiveInfinity, double tangentStart = 0, double tangentEnd = 0,
            double contactGradeA = 0, double contactGradeB = 0)
        {
            // A player-placed centre or bend must stay put when the grade
            // changes. The strict build check applies to every preview.
            bool solveGrade = gradeLimit > 0 && LanePose.Finite(gradeLimit) && (rise ?? grade) == 0;
            var runs = solveGrade ? new GradeRuns(gradeLimit, a.Z, b.Z, over, clearance, flatStart, flatEnd) : default;
            if (solveGrade && runs.Turn < NativeFit.MaxSegments * NativeFit.MaxLength &&
                SolveCrossing(a,b,radius,right,over,clearance,grade,rise,out path,eased,ratio,halfWidth,accept,
                    previous,clampToMinimum,flatStart,flatEnd,runs,tangentStart,tangentEnd,contactGradeA,contactGradeB)) return true;
            // Keep a useful, adjustable preview even when the current
            // junctions cannot accommodate that climb.
            return SolveCrossing(a,b,radius,right,over,clearance,grade,rise,out path,eased,ratio,halfWidth,accept,
                previous,clampToMinimum,flatStart,flatEnd,default,tangentStart,tangentEnd,contactGradeA,contactGradeB);
        }

        private static bool SolveCrossing(LanePose a, LanePose b, double radius, bool? right, bool over,
            double clearance, double grade, double? rise, out ConnectPath path, bool eased, double ratio,
            double halfWidth, Func<ConnectPath, bool> accept, LoopCrossing previous, bool clampToMinimum,
            double flatStart, double flatEnd, GradeRuns runs, double tangentStart, double tangentEnd,
            double contactGradeA, double contactGradeB)
        {
            path = null;
            double distance = a.DistanceTo(b);
            if (!a.IsValid || !b.IsValid || !(distance > 0 && distance <= ConnectSolver.MaxSamples) ||
                !(radius > halfWidth && halfWidth >= 0 && radius < ConnectSolver.MaxSamples) ||
                !(ratio >= .1 && ratio <= 1.25) || !(clearance > 0) || !LanePose.Finite(clearance) ||
                !LanePose.Finite(grade) || !LanePose.Finite(rise ?? 0) || flatStart < 0 || flatEnd < 0 ||
                !LanePose.Finite(flatStart + flatEnd) || !LanePose.Finite(contactGradeA) || !LanePose.Finite(contactGradeB) ||
                !(tangentStart >= 0 && tangentStart <= NativeFit.MaxLength &&
                  tangentEnd >= 0 && tangentEnd <= NativeFit.MaxLength)) return false;

            bool Form(Layout shape, double turnRadius, out ConnectPath result, bool screen = false)
            {
                // Preserve the junction landing when the user drags the circle or swaps decks.
                shape.FlatStart = flatStart;
                shape.FlatEnd = flatEnd;
                shape.ContactGradeA = contactGradeA;
                shape.ContactGradeB = contactGradeB;
                return Build(a, b, turnRadius, grade, shape, eased, out result,
                    new Alignment(a, b, halfWidth, eased, ratio, shape), screen, runs.FitLimit);
            }

            var kept = previous?.Alignment;
            if (kept != null && kept.Matches(a, b, halfWidth, eased, ratio, right) &&
                kept.Shape.LeadA >= tangentStart && kept.Shape.LeadB >= tangentEnd)
            {
                var layout = kept.Shape;
                layout.Over = over;
                layout.Clearance = clearance;
                layout.Rise = rise;
                double limit = RadiusFloor(halfWidth, layout.CrossingAngle, ratio, eased);
                if (clampToMinimum) radius = Max(radius, limit);
                if (runs.Enabled && layout.Moved) return false;
                double r = runs.Radius(radius, Abs(layout.Sweep) + layout.Ratio, layout.Factor, layout.DeckLimit);
                double Length(double angle) => Abs(angle) + Min(Abs(angle), layout.ApproachRatio);
                double aRun = layout.LeadA + layout.ExtensionA + layout.InRadius * Length(layout.InTurn) + layout.RunA;
                double bRun = layout.LeadB + layout.ExtensionB + layout.OutRadius * Length(layout.OutTurn) + layout.RunB;
                if (runs.Fits(aRun, bRun, Min(r * layout.Factor, layout.DeckLimit)))
                {
                    if (r < limit || !Form(layout, r, out var resized) ||
                        (accept != null && !accept(resized))) return false;
                    path = resized;
                    return true;
                }
            }
            var (leadA, leadB, u0, v0, x, y) = Tangents(a, b, distance, eased, tangentStart, tangentEnd);

            double bearing = Atan2(y, x);
            bool opposing = Abs(Wrap(v0 - u0 - PI)) < 1e-9;
            bool symmetric = runs.Enabled && Abs(Wrap(u0 + v0 - 2 * bearing)) < 1e-4;
            // The two rays already define a crossing whenever their intersection
            // is ahead of A and behind B. Solve it at its actual angle, including
            // bearings between the sampled alternatives. A preference for equal
            // approach lengths must never introduce a small reverse bend here.
            int tested = 0;
            double delta0 = Wrap(u0 - v0);
            double angle0 = Abs(delta0);
            if (Sin(angle0) > 1e-7 && (!right.HasValue || right.Value == (delta0 > 0)))
            {
                double determinant = Sin(v0 - u0);
                double approach = (x * Sin(v0) - y * Cos(v0)) / determinant;
                double departure = (y * Cos(u0) - x * Sin(u0)) / determinant;
                double sweep = 2 * PI - angle0;
                double transition = Min(ratio, .82 * angle0);
                double factor = Span(sweep, transition, eased) / (2 * Cos(angle0 / 2));
                double footprint = Footprint(halfWidth, angle0);
                double room = Min(approach, departure);
                double deck = Deck(footprint, IdealDeck(footprint, angle0), room, room);
                // Before the second pick, or just after changing road type,
                // the panel may not yet know this angle-dependent limit.
                double exactRadius = clampToMinimum ? Max(radius, RadiusFloor(halfWidth, angle0, ratio, eased)) : radius;
                exactRadius = runs.Radius(exactRadius, sweep + transition, factor, deck);
                if (room > deck && factor * exactRadius >= footprint &&
                    runs.Fits(leadA + approach, leadB + departure, Min(factor * exactRadius, deck)) &&
                    leadA + leadB + approach + departure + (sweep + transition + 2 * factor) * exactRadius
                        <= NativeFit.MaxSegments * NativeFit.MaxLength)
                {
                    var direct = new Layout
                    {
                        Ratio = transition, Sweep = Sign(delta0) * sweep, Factor = factor,
                        LeadA = leadA, LeadB = leadB, RunA = approach, RunB = departure,
                        Clearance = clearance, Over = over, Rise = rise, CrossingAngle = angle0, DeckLimit = deck
                    };
                    if (Form(direct, exactRadius, out var tangent))
                    {
                        if (accept == null || accept(tangent)) { path = tangent; return true; }
                        ++tested;
                    }
                }
            }
            // Keep a bounded set of alternatives for validation against the
            // real network. A bad hover should never generate thousands of paths.
            const int capacity = 40;
            var candidates = new CrossingCandidate[capacity];
            int Collect(bool? hand, double inScale, double outScale, int first, bool fallback, int freeArm = 0, int size = capacity)
            {
                int count = first, limit = first + size;
                const double deg = PI / 180;
                double target = Max(halfWidth * 2 + 2, Min(Max(40, distance * .35), Max(50, radius)));
                double[] scales = { 1, 1.25, .8, 1.6, .6, 2.1, .45, .3, 2.75, .2 };
                for (int degrees = 35; degrees <= 155; degrees += 5)
                {
                    double angle = degrees * deg;
                    double sweep = 2 * PI - angle;
                    double transition = Min(ratio, .82 * angle);
                    double factor = Span(sweep, transition, eased) / (2 * Cos(angle / 2));
                    if (!(factor > 0)) continue;
                    // Parallel and opposed roads have no direct ray intersection.
                    // Apply the same geometric stop here as for direct approaches.
                    // This matters when a road was widened at its previous limit.
                    double floor = RadiusFloor(halfWidth, angle, ratio, eased);
                    if (radius < floor && !clampToMinimum) continue;
                    double actual = Max(radius, floor);
                    double coreLength = (sweep + transition + 2 * factor) * actual;
                    // Width of the other carriageway projected onto each run.
                    double footprint = Footprint(halfWidth, angle);
                    // A single span must cross both road edges with no junction inside.
                    // Skip unrepresentable approaches only when fitting native segments.
                    if (accept != null && 2 * footprint > NativeFit.MaxLength) continue;
                    double idealDeck = IdealDeck(footprint, angle);
                    for (int sign = 1; sign >= -1; sign -= 2)
                    {
                        if (hand.HasValue && hand.Value != (sign > 0)) continue;
                        double delta = sign * angle;
                        void Evaluate(double axis)
                        {
                            double u = axis + delta / 2, v = axis - delta / 2;
                            double alpha = Wrap(u - u0), beta = Wrap(v0 - v);
                            double p = Abs(alpha), q = Abs(beta);
                            double blend = .55;
                            double fa = inScale * Span(p, blend, eased), fb = outScale * Span(q, blend, eased);
                            double dx = fa * Cos(u0 + alpha / 2) + fb * Cos(v + beta / 2);
                            double dy = fa * Sin(u0 + alpha / 2) + fb * Sin(v + beta / 2);
                            // Solve the two positive distances outside C. The
                            // displacement of the entire loop C to C is zero.
                            double det = Sin(v - u);
                            double ca = Cos(u), sa = Sin(u), cb = Cos(v), sb = Sin(v);
                            double a0 = (x * sb - y * cb) / det, a1 = (dx * sb - dy * cb) / det;
                            double b0 = (y * ca - x * sa) / det, b1 = (dy * ca - dx * sa) / det;
                            // For a climb that cannot fit using matched approach radii, solve
                            // one independent approach at a time. With headings fixed, the
                            // distance to each deck is affine in the chosen radius.
                            double slopeA = 0, slopeB = 0;
                            if (freeArm != 0)
                            {
                                double arm = freeArm > 0 ? fa : fb;
                                double direction = freeArm > 0 ? u0 + alpha / 2 : v + beta / 2;
                                slopeA = arm * Sin(v - direction) / det;
                                slopeB = arm * Sin(direction - u) / det;
                            }
                            foreach (double scale in scales)
                            {
                                double r = target * scale;
                                double la = a0 - r * a1, lb = b0 - r * b1;
                                double inRadius = inScale * r, outRadius = outScale * r;
                                if (freeArm != 0)
                                {
                                    double deck = Min(fallback ? footprint + 2 : idealDeck, NativeFit.MaxLength * .5);
                                    double turnA = p + Min(p, blend), turnB = q + Min(q, blend);
                                    double da = (freeArm > 0 ? turnA : 0) - slopeA;
                                    double db = (freeArm < 0 ? turnB : 0) - slopeB;
                                    double needA = runs.First + deck - (leadA + inRadius * turnA + la);
                                    double needB = runs.Last + deck - (leadB + outRadius * turnB + lb);
                                    if (needA > 0 && da <= 0 || needB > 0 && db <= 0) continue;
                                    double extra = Max(needA > 0 ? needA / da : 0, needB > 0 ? needB / db : 0);
                                    if (fallback)
                                    {
                                        if (slopeA < 0) extra = Max(extra, (la - deck) / slopeA);
                                        if (slopeB < 0) extra = Max(extra, (lb - deck) / slopeB);
                                    }
                                    if (!(extra > 0)) continue;
                                    if (freeArm > 0) inRadius += extra; else outRadius += extra;
                                    la -= slopeA * extra;
                                    lb -= slopeB * extra;
                                }
                                if (!(la > 0 && lb > 0 && Min(inRadius, outRadius) > halfWidth)) continue;
                                double lengthA = leadA + inRadius * (p + Min(p, blend)) + la;
                                double lengthB = leadB + outRadius * (q + Min(q, blend)) + lb;
                                double length = lengthA + lengthB + coreLength;
                                if (length > NativeFit.MaxSegments * NativeFit.MaxLength) continue;
                                // Preserve the plan when the player swaps the two
                                // levels. Penalize steep grades in either order.
                                double deckLimit = Deck(footprint, idealDeck, Min(lengthA, lengthB), Min(la, lb));
                                double turnRadius = runs.Radius(actual, sweep + transition, factor, deckLimit);
                                length += (turnRadius - actual) * (sweep + transition + 2 * factor);
                                double deckHalf = Min(turnRadius * factor, deckLimit);
                                double shortest = Min(lengthA, lengthB) - deckHalf;
                                // Opposed approaches can extend equally past the
                                // picks without moving either junction. Move the
                                // crossing out to make room for the climb.
                                double extension = opposing && shortest < clearance * 10
                                    ? Max(28, clearance * 12 - shortest) : 0;
                                if (runs.Enabled)
                                {
                                    if (opposing)
                                        extension = Max(extension, Max(runs.First - lengthA, runs.Last - lengthB) + deckHalf);
                                    if (!runs.Fits(lengthA + extension, lengthB + extension, deckHalf)) continue;
                                }
                                shortest += extension;
                                if (shortest <= 0) continue;
                                length += 2 * extension;
                                if (length > NativeFit.MaxSegments * NativeFit.MaxLength) continue;
                                double peak = (clearance + Abs(b.Z - a.Z)) / (.75 * shortest);
                                double room = Min(turnRadius * factor, Min(la, lb));
                                double transitionA = p < 1e-10 ? 100 : inRadius * Min(p, blend);
                                double transitionB = q < 1e-10 ? 100 : outRadius * Min(q, blend);
                                double lead = Min(transitionA, transitionB);
                                double slope = Max(0, Min(peak, .24) - .12);
                                double backwards = Max(0, -Cos(axis - bearing));
                                double score = 420 * backwards + length * .25 + 40 * (p + q) + 1.05 * Abs(90 - degrees)
                                    + 34 * Abs(Log(scale)) + 9 * Pow(Max(0, 1 / scale - 1), 2)
                                    + (symmetric ? 1.5 : .28) * Abs(lengthA - lengthB) + 20 * Max(0, idealDeck - room)
                                    + (symmetric ? 175 : 65) * Abs(Wrap(alpha - beta))
                                    + 12 * Max(0, Max(14, halfWidth + 6) - lead)
                                    + 100 * Min(peak, 1) + 5400 * slope * slope;
                                // On the short approaches, keep penalising ever
                                // steeper climbs at the derivative of the quadratic.
                                if (fallback) score += 2 * 5400 * .12 * Max(0, peak - .24);
                                if (!LanePose.Finite(score) || (count == limit && score >= candidates[count - 1].Score)) continue;
                                var shape = new Layout
                                {
                                    Ratio = transition, Sweep = sign * sweep, Factor = factor,
                                    LeadA = leadA, LeadB = leadB, InTurn = alpha, OutTurn = beta, InRadius = inRadius,
                                    OutRadius = outRadius, RunA = la, RunB = lb, Clearance = clearance, Over = over,
                                    Rise = rise, CrossingAngle = angle, DeckLimit = deckLimit, ExtensionA = extension, ExtensionB = extension,
                                    ApproachRatio = blend
                                };
                                int pos = count;
                                while (pos > first && score < candidates[pos - 1].Score) pos--;
                                if (pos < count && Abs(candidates[pos].Score - score) < 1e-8 &&
                                    Abs(candidates[pos].Shape.InTurn - alpha) < 1e-8) continue;
                                if (count < limit) count++;
                                for (int i = count - 1; i > pos; i--) candidates[i] = candidates[i - 1];
                                candidates[pos] = new CrossingCandidate(shape, score, turnRadius);
                                if (p < 1e-10 && q < 1e-10) break;
                            }
                        }

                        // Include exact tangent solutions before sampling other
                        // headings, so a straight leg never needs a token curve.
                        Evaluate(u0 - delta / 2);
                        Evaluate(v0 + delta / 2);
                        // Equal exterior turns are symmetric around the
                        // bisector of the actual approach headings. The
                        // A-to-B chord is only a bisector for equal setbacks.
                        double bisector = u0 + Wrap(v0 - u0) * .5;
                        Evaluate(bisector);
                        Evaluate(bisector + PI);
                        Evaluate(bearing);
                        for (int off = 10; off <= 180; off += 10)
                        {
                            Evaluate(bearing + off * deg);
                            Evaluate(bearing - off * deg);
                        }
                    }
                }
                return count;
            }

            // The native fit belongs to the first accepted path. Never
            // pass another candidate to the callback after acceptance.
            ConnectPath Select(int count, int rejected, bool screen)
            {
                for (int i = 0; i < count; ++i)
                {
                    var item = candidates[i];
                    if (!Form(item.Shape, item.Radius, out var result, screen)) continue;
                    if (accept == null || accept(result)) return result;
                    if (++rejected == 8) break;
                }
                return null;
            }

            path = Select(Collect(right, 1, 1, 0, false), tested, false);
            if (path != null) return true;
            // For very close ends, the same hand can occupy the entire
            // shortlist even though every one of its approaches crosses a
            // second time. Reserve room for each permitted direction. Also
            // let either outside bend be gentler than its partner. All
            // alternatives use the same picks, main radius and deck order.
            candidates = new CrossingCandidate[capacity * (right.HasValue ? 3 : 6)];
            int total = 0;
            for (int sign = 1; sign >= -1; sign -= 2)
            {
                bool hand = sign > 0;
                if (right.HasValue && right.Value != hand) continue;
                total = Collect(hand, 1, 1, total, true);
                total = Collect(hand, 1, 3, total, true);
                total = Collect(hand, 3, 1, total, true);
            }
            Array.Sort(candidates, 0, total);
            path = Select(total, 0, true);
            if (path != null) return true;

            // At near-coincident ends, reserve space for strongly asymmetric
            // approaches. Use the same radius and picks. Either land the grade
            // before the ideal deck or reserve a full straight on each arm.
            const int reserve = 120;
            candidates = new CrossingCandidate[(4 * capacity + 2 * reserve) * (right.HasValue ? 1 : 2)];
            total = 0;
            for (int sign = 1; sign >= -1; sign -= 2)
            {
                bool hand = sign > 0;
                if (right.HasValue && right.Value != hand) continue;
                total = Collect(hand, 1, 5, total, true);
                total = Collect(hand, 5, 1, total, true);
                total = Collect(hand, 1, 1, total, false, 1);
                total = Collect(hand, 1, 1, total, false, -1);
                total = Collect(hand, 1, 1, total, true, 1, reserve);
                total = Collect(hand, 1, 1, total, true, -1, reserve);
            }
            Array.Sort(candidates, 0, total);
            path = Select(total, 0, true);
            return path != null;
        }
    }
}
