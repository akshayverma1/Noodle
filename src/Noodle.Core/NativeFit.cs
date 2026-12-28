using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>A control point in the same metre coordinates as LanePose.</summary>
    public readonly struct NativePoint
    {
        public readonly double X, Y, Z;

        public NativePoint(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal NativePoint(LanePose p, double handle, double grade)
        {
            X = p.X + handle * p.Tx;
            Y = p.Y + handle * p.Ty;
            Z = p.Z + handle * grade / 100;
        }
    }

    /// <summary>Cubic Bézier with start and end stations on the reference path.</summary>
    public readonly struct NativeSegment
    {
        public readonly NativePoint A, B, C, D;
        public readonly double Start, End;

        internal NativeSegment(ConnectPath path, double start, double end, bool blendRun)
        {
            if (path == null || !(start >= 0 && end > start && end <= path.Length))
                throw new ArgumentOutOfRangeException(nameof(end));
            Start = start;
            End = end;
            var a = path.At(start, departing: true);
            var b = path.At(end);
            double length = end - start;
            double u, v;
            if (!blendRun) Handles(a, b, length, out u, out v, path.IsCorner);
            else
            {
                // The first cut can be beyond the tangent-to-spiral join.
                // Matching both curvatures exactly can put a handle outside
                // its safe range. Extend the straight handle to its bound,
                // then solve the other curvature equation within bounds.
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double cross = a.Tx * b.Ty - a.Ty * b.Tx;
                double run = length * .5;
                double Handle(double offset, double curvature) =>
                    Max(.22 * length, Min(run, Sqrt(Max(0, (offset - cross * run) / (1.5 * curvature)))));
                if (a.Curvature == 0)
                {
                    u = run;
                    v = Handle(dx * b.Ty - dy * b.Tx, b.Curvature);
                }
                else
                {
                    u = Handle(a.Tx * dy - a.Ty * dx, a.Curvature);
                    v = run;
                }
            }
            A = new NativePoint(a, 0, 0);
            B = new NativePoint(a, u, path.GradeAt(start));
            C = new NativePoint(b, -v, path.GradeAt(end));
            D = new NativePoint(b, 0, 0);
        }

        internal NativeSegment(LanePose[] controls)
        {
            Start = 0;
            End = 1;
            A = new NativePoint(controls[0], 0, 0);
            B = new NativePoint(controls[1], 0, 0);
            C = new NativePoint(controls[2], 0, 0);
            D = new NativePoint(controls[3], 0, 0);
        }

        internal NativeSegment(LanePose a, LanePose b, double length, double entryGrade, double exitGrade)
        {
            Start = 0;
            End = length;
            Handles(a, b, length, out double u, out double v);
            A = new NativePoint(a, 0, 0);
            B = new NativePoint(a, u, entryGrade);
            C = new NativePoint(b, -v, exitGrade);
            D = new NativePoint(b, 0, 0);
        }

        private NativeSegment(NativeSegment source, NativePoint b, NativePoint c)
        {
            Start = source.Start;
            End = source.End;
            A = source.A;
            B = b;
            C = c;
            D = source.D;
        }

        // Endpoint tangents fix both handle directions. Bézier endpoint curvatures
        // supply two quadratic equations for the remaining lengths u and v.
        private static void Handles(LanePose a, LanePose b, double length, out double u, out double v,
            bool corner = false)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double cross = a.Tx * b.Ty - a.Ty * b.Tx;
            double from = a.Tx * dy - a.Ty * dx, to = dx * b.Ty - dy * b.Tx;
            // A short tangent may share a native cubic with the start of a
            // spiral. Its zero-curvature equation is linear. Solve it exactly
            // so the opposite handle cannot swing behind the tangent line.
            if (corner && Abs(cross) > 1e-10 && (a.Curvature == 0) != (b.Curvature == 0))
            {
                if (a.Curvature == 0)
                {
                    v = from / cross;
                    u = (to - 1.5 * b.Curvature * v * v) / cross;
                }
                else
                {
                    u = to / cross;
                    v = (from - 1.5 * a.Curvature * u * u) / cross;
                }
                if (Min(u, v) > 0 && Max(u, v) < length) return;
            }
            u = v = length / 3;
            double bestU = u, bestV = v, least = double.PositiveInfinity;
            for (int i = 0; i <= 8; i++)
            {
                double m = 3 * a.Curvature * u, n = 3 * b.Curvature * v;
                double f = .5 * m * u + cross * v - from;
                double g = .5 * n * v + cross * u - to;
                // Close to a circular arc the equations can be nearly
                // dependent. Keep the iterate with the best end curvatures.
                if (corner)
                {
                    double error = Max(Abs(f) / (u * u), Abs(g) / (v * v));
                    if (error < least) { least = error; bestU = u; bestV = v; }
                }
                double det = m * n - cross * cross;
                if (i == 8 || Abs(f) + Abs(g) < 1e-10 || Abs(det) < 1e-12) break;
                double nextU = u - (n * f - cross * g) / det;
                double nextV = v - (m * g - cross * f) / det;
                // Avoid distant solutions on near-circular or very short spans.
                // Eased entrances approach a handle ratio of 0.46. Rejecting
                // the first Newton step there forces several tiny junctions.
                if (Min(nextU, nextV) < .22 * length || Max(nextU, nextV) > .50 * length) break;
                u = nextU;
                v = nextV;
            }
            if (corner) { u = bestU; v = bestV; }
        }

        // A Bézier parameter is nonlinear in distance, even on a circular arc.
        internal double Project(LanePose reference, double d)
        {
            double t = (d - Start) / (End - Start);
            for (int j = 0; j < 4 && d > Start && d < End; j++)
            {
                var p = At(t, out double speed);
                double step = ((reference.X - p.X) * p.Tx + (reference.Y - p.Y) * p.Ty) / speed;
                t = Max(0, Min(1, t + step));
                if (Abs(step) < 1e-10) break;
            }
            return t;
        }

        // Retry a failed merge with different handle lengths. Both tangents
        // and grades stay fixed. The caller checks the entire new span.
        internal bool TryRefine(ConnectPath path, out NativeSegment refined)
        {
            refined = default;
            var a = path.At(Start, departing: true);
            var b = path.At(End);
            double length = End - Start;
            double low = .22 * length, high = .5 * length;
            double cross = a.Tx * b.Ty - a.Ty * b.Tx;
            double k1 = Abs(a.Curvature - At(0).Curvature), k2 = Abs(b.Curvature - At(1).Curvature);
            double u, v;
            if (Max(k1, k2) > NativeFit.CurvatureTolerance && Abs(cross) > 1e-8)
            {
                // The curvature solve can diverge near an arc. Fix one
                // handle at its bound and solve the other equation exactly.
                double dx = b.X - a.X, dy = b.Y - a.Y;
                if (k1 > k2)
                {
                    u = low;
                    v = (a.Tx * dy - a.Ty * dx - 1.5 * a.Curvature * u * u) / cross;
                }
                else
                {
                    v = low;
                    u = (dx * b.Ty - dy * b.Tx - 1.5 * b.Curvature * v * v) / cross;
                }
            }
            else
            {
                // One damped least-squares step on lateral displacement.
                // Damping limits changes when the two handles act in line.
                double aa = .01, ab = 0, bb = .01, ar = 0, br = 0;
                for (int j = 1; j <= 5; j++)
                {
                    double d = Start + length * j / 6;
                    var target = path.At(d);
                    double t = Project(target, d);
                    var p = At(t);
                    double s = 1 - t;
                    double du = 3 * t * s * s * (p.Tx * a.Ty - p.Ty * a.Tx);
                    double dv = 3 * t * t * s * (p.Ty * b.Tx - p.Tx * b.Ty);
                    double r = (target.Y - p.Y) * p.Tx - (target.X - p.X) * p.Ty;
                    // A single linear correction is useful only for near misses.
                    if (Abs(r) > 4 * NativeFit.PositionTolerance || Abs(target.Z - p.Z) > 2 * NativeFit.HeightTolerance)
                        return false;
                    aa += du * du;
                    ab += du * dv;
                    bb += dv * dv;
                    ar += du * r;
                    br += dv * r;
                }
                if (Abs(ar) + Abs(br) < 1e-10) return false;
                double det = aa * bb - ab * ab;
                u = (B.X - A.X) * a.Tx + (B.Y - A.Y) * a.Ty + (ar * bb - br * ab) / det;
                v = (D.X - C.X) * b.Tx + (D.Y - C.Y) * b.Ty + (br * aa - ar * ab) / det;
            }
            if (!(Min(u, v) >= low && Max(u, v) <= high)) return false;
            refined = new NativeSegment(this, new NativePoint(a, u, path.GradeAt(Start)),
                new NativePoint(b, -v, path.GradeAt(End)));
            return true;
        }

        internal double GradeAt(double t)
        {
            double s = 1 - t;
            double x = s * s * (B.X - A.X) + 2 * s * t * (C.X - B.X) + t * t * (D.X - C.X);
            double y = s * s * (B.Y - A.Y) + 2 * s * t * (C.Y - B.Y) + t * t * (D.Y - C.Y);
            double z = s * s * (B.Z - A.Z) + 2 * s * t * (C.Z - B.Z) + t * t * (D.Z - C.Z);
            return 100 * z / Sqrt(x * x + y * y);
        }

        /// <summary>Evaluate at Bézier parameter t in [0,1].</summary>
        public LanePose At(double t) => At(t, out _);

        internal LanePose At(double t, out double speed)
        {
            double s = 1 - t;
            double a = s * s * s, b = 3 * s * s * t, c = 3 * s * t * t, d = t * t * t;
            double x = a * A.X + b * B.X + c * C.X + d * D.X;
            double y = a * A.Y + b * B.Y + c * C.Y + d * D.Y;
            double z = a * A.Z + b * B.Z + c * C.Z + d * D.Z;
            double x0 = B.X - A.X, x1 = C.X - B.X, x2 = D.X - C.X;
            double y0 = B.Y - A.Y, y1 = C.Y - B.Y, y2 = D.Y - C.Y;
            double vx = 3 * (s * s * x0 + 2 * s * t * x1 + t * t * x2);
            double vy = 3 * (s * s * y0 + 2 * s * t * y1 + t * t * y2);
            double ax = 6 * (s * (x1 - x0) + t * (x2 - x1));
            double ay = 6 * (s * (y1 - y0) + t * (y2 - y1));
            speed = Sqrt(vx * vx + vy * vy);
            return new LanePose(x, y, z, vx / speed, vy / speed, (vx * ay - vy * ax) / (speed * speed * speed));
        }
    }

    /// <summary>Cubic approximation and measured deviations before game-side rounding or regeneration.</summary>
    public sealed class NativeFit
    {
        private const double MinLength = 20, MinLoopJoin = 15;
        public const double MinimumSpan = 3;
        public const double MaxLength = 96;
        public const int MaxSegments = 128;
        // Metres, radians and percentage points. Shared by new paths and
        // simplification of existing sections. Loops use tighter clearances.
        public const double PositionTolerance = .05, HeightTolerance = .10, HeadingTolerance = .5 * PI / 180;
        public const double GradeTolerance = .25;
        public const double CurvatureTolerance = .0004;
        internal const double JoinTolerance = .25 * PI / 180;
        // Integral of absolute curvature error along one span. A small
        // change of turning rate inside a curve is less visible than a
        // mismatch at a join. Heading is checked independently throughout.
        private const double TurnTolerance = 2 * PI / 180;
        internal static double TurnBudget(double endError) =>
            endError <= CurvatureTolerance ? TurnTolerance : JoinTolerance;
        internal static bool AcceptCurvature(double peak, double integrated, double endError) =>
            peak <= CurvatureTolerance || integrated <= TurnBudget(endError);
        public IReadOnlyList<NativeSegment> Segments { get; }
        public double MaxPositionError { get; private set; } // plan metres
        public double MaxHeightError { get; private set; } // metres
        public double MaxHeadingError { get; private set; } // radians
        public double MaxCurvatureError { get; private set; } // inverse metres

        private readonly List<NativeSegment> segments = new List<NativeSegment>();

        private readonly double minimumSpan;
        private readonly bool usePeaks;
        private bool retryAtPeaks;

        private NativeFit(double minimumSpan, bool usePeaks)
        {
            this.minimumSpan = minimumSpan;
            this.usePeaks = usePeaks;
            Segments = segments.AsReadOnly();
        }

        public static double PreferredSpan(double width) => Min(MinLength, Max(5, width * .625));

        // Retry with shorter spans while preserving junctions and their clearance.
        // Only the caller can decide whether an unrestricted fit is safe.
        public static bool TryFitWithFallback(ConnectPath path, out NativeFit fit, double preferredSpan,
            Func<LanePose, bool> allowNode = null, IReadOnlyList<double> requiredNodes = null) =>
            FitRoute(path, out fit, preferredSpan, allowNode, requiredNodes, false);

        private static bool FitRoute(ConnectPath path, out NativeFit fit, double preferredSpan,
            Func<LanePose, bool> allowNode, IReadOnlyList<double> requiredNodes, bool drawing, bool fallback = true)
        {
            if (!FitAtSpacing(path, out fit, preferredSpan, allowNode, requiredNodes) &&
                (!fallback || !FitAtSpacing(path, out fit, MinimumSpan, allowNode, requiredNodes))) return false;
            fit = fit.Reduce(path, requiredNodes, drawing, allowNode);
            return true;
        }

        // Draw pins the player's intersections on every pass. Clearance and
        // node spacing are preferences. Cities and Anarchy decide what fits.
        public static bool TryFitDrawing(ConnectPath path, out NativeFit fit, double preferredSpan,
            Func<LanePose, bool> clear = null, IReadOnlyList<double> junctions = null)
        {
            if (clear != null && FitRoute(path, out fit, preferredSpan, clear, junctions, true)) return true;
            if (FitRoute(path, out fit, preferredSpan, null, junctions, true)) return true;
            return path != null && path.Length > 0 && path.Length <= MaxLength * MaxSegments &&
                TryPartition(path, .5, .05, null, out fit, junctions);
        }

        public static bool TryFit(ConnectPath path, out NativeFit fit, double minimumSpan = MinLength,
            Func<LanePose, bool> allowNode = null, IReadOnlyList<double> requiredNodes = null) =>
            FitRoute(path, out fit, minimumSpan, allowNode, requiredNodes, false, false);

        private static bool FitAtSpacing(ConnectPath path, out NativeFit fit, double minimumSpan,
            Func<LanePose, bool> allowNode, IReadOnlyList<double> requiredNodes)
        {
            fit = null;
            if (path == null || !(path.Length >= minimumSpan && path.Length <= MaxLength * MaxSegments) ||
                !(minimumSpan >= MinimumSpan && minimumSpan <= MinLength)) return false;
            // A fixed-radius spiral or its tangent can be shorter than 20 m.
            // Retry only at loop piece boundaries, keeping the same error limits.
            return TryPartition(path, MinLength, minimumSpan, allowNode, out fit, requiredNodes)
                || path.IsLoop && TryPartition(path, MinLoopJoin, minimumSpan, allowNode, out fit, requiredNodes)
                || minimumSpan < MinLength && TryPartition(path, minimumSpan, minimumSpan, allowNode, out fit, requiredNodes);
        }

        // At the geometric limit a clothoid can be shorter than a normal
        // section. Use a finer partition only when the standard fit fails,
        // retaining the same position, height and heading error limits.
        public static bool TryTightLoop(ConnectPath path, out NativeFit fit)
        {
            fit = null;
            if (path?.Crossing == null || path.Length > MaxLength * MaxSegments) return false;
            return TryPartition(path, 1.5, 1.5, null, out fit) ||
                   TryPartition(path, .5, .5, null, out fit) || TryPartition(path, .06, .06, null, out fit);
        }

        // The first free node on a ramp needs to clear the through road.
        // End the level part there so the vertical and horizontal partitions
        // can use the same node. Keep room for a middle piece and, for a
        // height edit, keep the midpoint outside either flat run.
        public static double Landing(ConnectPath path, double requested, bool fromEnd,
            Func<LanePose, bool> clear)
        {
            double preferred = Min(requested, path.Length * .25);
            if (preferred <= 0 || clear == null) return preferred;
            bool Free(double d) => clear(path.At(fromEnd ? path.Length - d : d));
            if (Free(preferred)) return preferred;
            double limit = Min(MaxLength, (path.Length - MinimumSpan) * .5);
            double lo = preferred;
            while (lo < limit)
            {
                double hi = Min(lo + 1, limit);
                if (!Free(hi)) { lo = hi; continue; }
                while (hi - lo > .001)
                {
                    double mid = (lo + hi) * .5;
                    if (Free(mid)) hi = mid;
                    else lo = mid;
                }
                return hi;
            }
            // The original footprint is conservative for lane drops. Let
            // the normal preview judge the actual replacement edge.
            return preferred;
        }

        // A native game node can snap to an existing end that the same plan
        // is relocating. Shift only the internal partition, never the design.
        private static bool FindCut(ConnectPath path, Func<LanePose, bool> allow, double low, double high, ref double d)
        {
            var c = path.Crossing;
            bool Accept(double station) =>
                (c == null || (Abs(station - c.First) >= c.DeckHalf - .001 &&
                               Abs(station - c.Second) >= c.DeckHalf - .001)) &&
                (allow == null || allow(path.At(station)));
            if (Accept(d)) return true;
            for (int step = 1; step <= 20; ++step)
            {
                if (d + step <= high && Accept(d + step)) { d += step; return true; }
                if (d - step >= low && Accept(d - step)) { d -= step; return true; }
            }
            return false;
        }

        private static bool TryPartition(ConnectPath path, double minPiece, double minimumSpan,
            Func<LanePose, bool> allow, out NativeFit fit, IReadOnlyList<double> requiredNodes = null)
        {
            fit = null;
            // Reserve junctions first. An optional partition (including the
            // normal 96 m split) must never create a short stub beside one.
            var cuts = new List<double> { 0 };
            if (requiredNodes != null)
            {
                foreach (double at in requiredNodes)
                {
                    if (!(at >= cuts[cuts.Count - 1] + minimumSpan && at <= path.Length - minimumSpan) ||
                        cuts.Count >= MaxSegments || path.Crossing != null) return false;
                    cuts.Add(at);
                }
            }
            cuts.Add(path.Length);
            void Cut(double d, double minimum)
            {
                int i = cuts.BinarySearch(d);
                if (i >= 0) return;
                i = ~i;
                if (d - cuts[i - 1] >= minimum && cuts[i] - d >= minimum &&
                    FindCut(path, allow, cuts[i - 1] + minimum, cuts[i] - minimum, ref d)) cuts.Insert(i, d);
            }

            // Give each pass one continuous span across the other road.
            // Keep nodes (including potential bridge supports) out of the
            // overlap even if a long straight needs further subdivision.
            if (path.Crossing != null)
            {
                var c = path.Crossing;
                void Deck(double d)
                {
                    Cut(d - c.DeckHalf, minimumSpan);
                    Cut(d + c.DeckHalf, minimumSpan);
                }
                Deck(c.First);
                Deck(c.Second);
            }
            // Keep the first span tangent to the existing road through the junction.
            // Other vertical knots can share a span with a spiral boundary.
            double flatStart = path.Vertical?.FlatStart ?? path.Crossing?.FlatStart ?? 0;
            double flatEnd = path.Vertical?.FlatEnd ?? path.Crossing?.FlatEnd ?? 0;
            bool FixedCut(double at)
            {
                if (path.Crossing != null) { Cut(at, minimumSpan); return true; }
                // Moving a fixed cut could start a slope too soon or bend
                // a straight section, even on a very short approach.
                int i = cuts.BinarySearch(at);
                if (i >= 0) return true;
                if (allow != null && !allow(path.At(at))) return false;
                cuts.Insert(~i, at);
                return true;
            }
            if (flatStart > 0 && !FixedCut(flatStart) ||
                flatEnd > 0 && !FixedCut(path.Length - flatEnd)) return false;
            foreach (double at in path.DrawJoins())
                if (!FixedCut(at)) return false;
            foreach (double station in path.TransitionEnds()) Cut(station, minPiece);
            // The point at which curvature starts changing can lie within
            // centimetres of the vertical transition. Prioritize that spiral
            // boundary, then approximate the height over the shared interval.
            if (path.Crossing != null)
                foreach (double change in path.Crossing.GradeChanges()) Cut(change, minPiece);
            if (path.Vertical != null && !path.Vertical.TerrainProfile)
            {
                // The entry and exit grades of a crest can be identical.
                // Only split at the ends of actual parabolas, leaving a
                // constant grade to share the normal length-based cuts.
                var profile = path.Vertical;
                var knots = profile.Knots;
                for (int i = 1; i < knots.Count - 1; i++)
                {
                    double grade = profile.Grade(knots[i]);
                    if (Abs(grade - profile.Grade(knots[i - 1])) > 1e-8 ||
                        Abs(grade - profile.Grade(knots[i + 1])) > 1e-8)
                        Cut(knots[i], minPiece);
                }
            }
            if (path.Vertical == null && path.Crossing == null && Abs(path.EntryGrade - path.ExitGrade) > 1e-8)
            {
                // These vertical cuts are optional. On the final corner fit
                // leave room to subdivide both sides of a short spiral.
                double room = path.IsCorner && minPiece == MinimumSpan ? 2 * minPiece : minPiece;
                Cut(path.Length * ConnectPath.BlendStart, room);
                Cut(path.Length * ConnectPath.BlendEnd, room);
            }

            // If bisecting a bend took several cuts, try one more pass
            // biased towards the largest curvature errors. Both passes
            // keep the same junctions, grade changes and landing checks.
            bool Fit(NativeFit candidate)
            {
                for (int i = 1; i < cuts.Count; i++)
                {
                    double a = cuts[i - 1], b = cuts[i];
                    // Subtracting two stations can make a full-length deck a
                    // fraction of a micron longer. Splitting it would insert a
                    // junction in the crossing, where no such cut is allowed.
                    int n = Max(1, (int)Ceiling((b - a - 1e-7) / MaxLength));
                    double start = a;
                    for (int j = 1; j <= n; j++)
                    {
                        double end = j == n ? b : a + (b - a) * j / n;
                        if (j != n && !FindCut(path, allow, start + minPiece, b - (n - j) * minPiece, ref end)) return false;
                        if (!candidate.Append(path, start, end, minPiece, allow)) return false;
                        start = end;
                    }
                }
                // FindCut can shift a knot past a landing. Keep the grade
                // tangent through the whole junction in either layout.
                bool Tangent(NativeSegment part, double grade) =>
                    Abs(part.GradeAt(0) - grade) < 1e-5 && Abs(part.GradeAt(1) - grade) < 1e-5 &&
                    Abs(part.D.Z - part.A.Z - .01 * (part.End - part.Start) * grade) < 1e-5;
                return (flatStart < MinimumSpan || Tangent(candidate.segments[0], path.EntryGrade)) &&
                    (flatEnd < MinimumSpan || Tangent(candidate.segments[candidate.segments.Count - 1], path.ExitGrade));
            }
            var balanced = new NativeFit(minimumSpan, false);
            if (Fit(balanced)) fit = balanced;
            if (balanced.retryAtPeaks)
            {
                var shifted = new NativeFit(minimumSpan, true);
                if (Fit(shifted) && (fit == null || shifted.segments.Count < fit.segments.Count)) fit = shifted;
            }
            return fit != null;
        }

        // A spiral boundary can be useful to the first fit without needing
        // its own game node. Recheck longer spans against the original
        // design and keep the shortest layout that still follows it.
        private NativeFit Reduce(ConnectPath path, IReadOnlyList<double> required, bool drawing, Func<LanePose, bool> allow)
        {
            int count = segments.Count;
            if (count < 2 || path.IsLoop || path.Crossing != null || path.Vertical == null) return this;
            var distance = new double[count + 1];
            for (int i = 0; i < count; ++i) distance[i + 1] = segments[i].End;
            var pinned = new HashSet<double>();
            if (required != null) pinned.UnionWith(required);
            if (drawing) pinned.UnionWith(path.TransitionEnds());
            else pinned.UnionWith(path.DrawJoins());
            var profile = path.Vertical;
            if (profile.FlatStart > 0) pinned.Add(profile.FlatStart);
            if (profile.FlatEnd > 0) pinned.Add(path.Length - profile.FlatEnd);
            bool Keep(int i) => pinned.Contains(distance[i]);
            bool Fits(int i, int end) =>
                Append(path, distance[i], distance[end], double.PositiveInfinity, null, joining: true);
            var next = SpanReduction.Choose(distance, Keep, Fits);
            var stops = new List<double>(count + 1) { 0 };
            for (int i = 0; i < count; i = next[i]) stops.Add(distance[next[i]]);
            // A useful join can lie between two of the original cuts.
            // Refit short groups without moving either end of the group.
            // Keep the search local so its cost stays bounded while dragging.
            for (int i = 0; i + 3 < stops.Count; ++i)
            {
                int end = i + 1;
                while (end < i + 4 && end + 1 < stops.Count && !pinned.Contains(stops[end])) ++end;
                if (end < i + 3) continue;
                for (int parts = 2; parts < end - i; ++parts)
                    if (Redistribute(path, stops, i, end, parts, allow)) break;
            }
            // A long S-bend can need changes on both sides of the inflection
            // at once. Keep junctions and the ends of the level runs fixed.
            if (stops.Count < 6 && stops.Count == count + 1) return this;
            var chosen = new List<NativeSegment>(stops.Count - 1);
            for (int i = 1; i < stops.Count; ++i)
                chosen.Add(new NativeSegment(path, stops[i - 1], stops[i], false));
            for (int last = stops.Count - 1; last >= 5;)
            {
                int first = last - 1;
                while (first > 0 && !pinned.Contains(stops[first])) --first;
                if (last - first >= 5 && stops[last] - stops[first] <= (last - first - 1) * MaxLength)
                    RefitRun(path, stops, first, last, allow, chosen);
                last = first;
            }
            if (chosen.Count == count) return this;
            var result = new NativeFit(minimumSpan, false);
            foreach (var part in chosen)
                if (!result.Append(path, part)) return this;
            return result;
        }

        private void RefitRun(ConnectPath path, List<double> stops, int first, int last, Func<LanePose, bool> allow,
            List<NativeSegment> chosen)
        {
            var candidates = new List<double> { stops[first] };
            void TryCut(double at)
            {
                if (at >= stops[first] + minimumSpan && at <= stops[last] - minimumSpan &&
                    (allow == null || allow(path.At(at)))) candidates.Add(at);
            }
            for (int i = first; i < last; ++i)
            {
                double step = (stops[i + 1] - stops[i]) / 3;
                TryCut(stops[i] + step);
                TryCut(stops[i + 1] - step);
                candidates.Add(stops[i + 1]);
            }
            double middle = (stops[first] + stops[last]) * .5;
            TryCut(middle);
            TryCut(middle - MaxLength * .5);
            TryCut(middle + MaxLength * .5);
            candidates.Sort();
            var d = candidates.ToArray();
            // Keep the very controls that passed the join and grade checks.
            // Recreating them from the stations would lose the refinement.
            var trials = new NativeSegment[d.Length - 1];
            bool Fits(int i, int j)
            {
                if (d[j] - d[i] < minimumSpan || d[j] - d[i] > MaxLength + 1e-6) return false;
                var trial = new NativeSegment(path, d[i], d[j], false);
                if (!Append(path, trial, joining: true))
                {
                    if (!trial.TryRefine(path, out var refined) || !Append(path, refined, joining: true)) return false;
                    trial = refined;
                }
                trials[i] = trial;
                return true;
            }
            var next = SpanReduction.Choose(d, null, Fits, existing: false);
            if (next == null) return;
            int n = 0;
            for (int i = 0; i < next.Length; i = next[i]) ++n;
            if (n >= last - first) return;
            for (int i = 0; i < next.Length; i = next[i]) chosen[first++] = trials[i];
            chosen.RemoveRange(first, last - first);
        }

        // Try evenly spaced cuts first, then shift them towards or away
        // from the ends. Test every span against the original path. For
        // two parts there is just one cut, for three the pair is mirrored.
        private static readonly double[] CutAdjustments = { 0, -1d/32, 1d/32, -1d/16, 1d/16, -1d/8, 1d/8 };

        private bool Redistribute(ConnectPath path, List<double> stops, int first, int last, int parts,
            Func<LanePose, bool> allow)
        {
            double start = stops[first], end = stops[last], step = (end - start) / parts;
            if (step > MaxLength || step < minimumSpan) return false;
            bool Free(double d) => allow == null || allow(path.At(d));
            bool Fits(double a, double b) => b - a >= minimumSpan && b - a <= MaxLength &&
                Append(path, a, b, double.PositiveInfinity, null, joining: true);
            foreach (double adjustment in CutAdjustments)
            {
                double offset = step * (1 + adjustment);
                double a = start + offset, b = parts == 2 ? a : end - offset;
                if (!Free(a) || !Fits(start, a) || parts == 3 && (!Free(b) || !Fits(a, b)) || !Fits(b, end))
                    continue;
                stops[first + 1] = a;
                if (parts == 3) stops[first + 2] = b;
                stops.RemoveRange(first + parts, last - first - parts);
                return true;
            }
            return false;
        }

        private bool Append(ConnectPath path, double start, double end, double minPiece, Func<LanePose, bool> allow,
            bool blendRun = false, bool joining = false) =>
            Append(path, new NativeSegment(path, start, end, blendRun), minPiece, allow, blendRun, joining);

        private bool Append(ConnectPath path, NativeSegment segment,
            double minPiece = double.PositiveInfinity, Func<LanePose, bool> allow = null,
            bool blendRun = false, bool joining = false)
        {
            if (!joining && segments.Count >= MaxSegments) return false;
            double start = segment.Start, end = segment.End;
            double plan = 0, height = 0, heading = 0, curvature = 0;
            double turnError = 0, endError = 0, lastDeviation = 0, lastStation = start;
            double peak = (start + end) / 2;
            // Most overlong trial joins miss the middle of the bend. Reject
            // those cheaply, then check every sample of the surviving fits.
            if (joining)
            {
                var middle = path.At(peak);
                var trial = segment.At(segment.Project(middle, peak));
                if (middle.DistanceTo(trial) > PositionTolerance || Abs(middle.Z - trial.Z) > HeightTolerance ||
                    middle.Tx * trial.Tx + middle.Ty * trial.Ty < Cos(HeadingTolerance)) return false;
            }
            double previous = -1;
            foreach (double d in path.FitStations(start, end))
            {
                var reference = path.At(d, departing: d == start);
                double t = segment.Project(reference, d);
                // A single cubic can double back on a long, tight arc.
                // Subdivide it like any other failed approximation. Never
                // accept a section whose samples are out of travel order.
                if (!(t > previous))
                {
                    plan = double.PositiveInfinity;
                    break;
                }
                previous = t;
                var q = segment.At(t);
                if (joining && !path.Vertical.TerrainProfile && Abs(path.GradeAt(d) - segment.GradeAt(t)) > GradeTolerance)
                    return false;
                plan = Max(plan, reference.DistanceTo(q));
                height = Max(height, Abs(reference.Z - q.Z));
                heading = Max(heading, Abs(Atan2(reference.Tx * q.Ty - reference.Ty * q.Tx,
                    reference.Tx * q.Tx + reference.Ty * q.Ty)));
                double deviation = Abs(reference.Curvature - q.Curvature);
                if (d == start || d == end) endError = Max(endError, deviation);
                turnError += (d - lastStation) * .5 * (lastDeviation + deviation);
                lastDeviation = deviation;
                lastStation = d;
                if (deviation > curvature) peak = d;
                curvature = Max(curvature, deviation);
                if (joining && (plan > PositionTolerance || height > HeightTolerance ||
                    heading > HeadingTolerance || !AcceptCurvature(curvature, turnError, endError))) return false;
            }
            // A small height error can hide a grade spike at the boundary
            // between an easing curve and a constant slope. If this is an
            // automatic fit, split only the affected cubic at the same radius.
            bool steep = LanePose.Finite(path.FitGradeLimit) &&
                GradeExtrema.Measure(segment.A, segment.B, segment.C, segment.D).Magnitude > path.FitGradeLimit;
            // Keep the tighter fit on loops, where the two decks must clear
            // each other. Elsewhere use the same budget to decide when to
            // split and when to accept, including on rolling terrain.
            bool fits = plan <= PositionTolerance && height <= HeightTolerance &&
                heading <= (path.Vertical == null ? JoinTolerance : HeadingTolerance);
            bool split = path.IsLoop ? plan > .012 || height > .02 || heading > .08 * PI / 180 : !fits;
            // On a short bend a local curvature peak can represent very
            // little turn. Bound its total angular effect along the cubic.
            if (path.Vertical == null || path.IsLoop) turnError = double.PositiveInfinity;
            bool smallTurn = turnError <= TurnBudget(endError);
            if (end - start >= 2 * minPiece && (steep || split || !smallTurn && curvature > .0002))
            {
                double mid = (start + end) / 2;
                bool shiftable = !path.IsLoop && curvature > .0002 && end - start >= 3 * minPiece;
                if (shiftable && usePeaks)
                {
                    // Stay within the middle third to avoid very short
                    // sections when the peak lies near the end of a bend.
                    double third = (end - start) / 3;
                    mid = Max(start + third, Min(end - third, peak));
                }
                // A tight spiral can have room for three spans. Cutting
                // exactly in half would leave two unsplittable halves.
                if (path.IsCorner && minPiece == MinimumSpan &&
                    end - start >= 3 * minPiece && end - start < 4 * minPiece)
                    mid = start + (end - start) / 3;
                // An exit can need a long first span to clear a wide road.
                // Let the shorter neighbor use the requested minimum before
                // accepting a coarser approximation of the entire transition.
                if (FindCut(path, allow, start + minPiece, end - minPiece, ref mid) ||
                    allow != null && minimumSpan < minPiece &&
                    FindCut(path, allow, start + minimumSpan, end - minimumSpan, ref mid))
                {
                    int before = segments.Count;
                    bool built = Append(path, start, mid, minPiece, allow) && Append(path, mid, end, minPiece, allow);
                    if (shiftable && (!built || segments.Count - before > 2)) retryAtPeaks = true;
                    return built;
                }
            }
            if (steep) return false;
            // On a very short spiral, bound the integrated direction error.
            // A peak difference in inverse metres alone is misleading when
            // the entire transition may fit within a few centimetres.
            bool tight = minimumSpan < MinimumSpan && path.IsLoop && curvature * (end - start) <= .15 * PI / 180;
            if (path.IsLoop) fits = plan <= .03 && height <= .04 && heading <= .15 * PI / 180;
            if (!(fits && (AcceptCurvature(curvature, turnError, endError) || tight)))
            {
                // Retry only a constrained loop end, with the same error
                // budget, positions, unit tangents and endpoint grades.
                if (blendRun || allow == null || !path.IsLoop) return false;
                bool entry = start == 0 && path.At(start).Curvature == 0 && path.At(end).Curvature != 0;
                bool exit = end == path.Length && path.At(end).Curvature == 0 && path.At(start).Curvature != 0;
                return (entry || exit) && Append(path, start, end, minPiece, allow, true);
            }
            if (joining) return true;
            MaxPositionError = Max(MaxPositionError, plan);
            MaxHeightError = Max(MaxHeightError, height);
            MaxHeadingError = Max(MaxHeadingError, heading);
            MaxCurvatureError = Max(MaxCurvatureError, curvature);
            segments.Add(segment);
            return true;
        }
    }
}
