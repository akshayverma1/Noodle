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
            var a = path.At(start);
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
        public IReadOnlyList<NativeSegment> Segments { get; }
        public double MaxPositionError { get; private set; } // plan metres
        public double MaxHeightError { get; private set; } // metres
        public double MaxHeadingError { get; private set; } // radians
        public double MaxCurvatureError { get; private set; } // inverse metres

        private readonly List<NativeSegment> segments = new List<NativeSegment>();

        private readonly double minimumSpan;

        private NativeFit(double minimumSpan)
        {
            this.minimumSpan = minimumSpan;
            Segments = segments.AsReadOnly();
        }

        public static double PreferredSpan(double width) => Min(MinLength, Max(5, width * .625));

        // Retry with shorter spans while preserving junctions and their clearance.
        // Only the caller can decide whether an unrestricted fit is safe.
        public static bool TryFitWithFallback(ConnectPath path, out NativeFit fit, double preferredSpan,
            Func<LanePose, bool> allowNode = null, IReadOnlyList<double> requiredNodes = null) =>
            TryFit(path, out fit, preferredSpan, allowNode, requiredNodes) ||
            TryFit(path, out fit, MinimumSpan, allowNode, requiredNodes);

        // Draw pins the player's intersections on every pass. Clearance and
        // node spacing are preferences. Cities and Anarchy decide what fits.
        public static bool TryFitDrawing(ConnectPath path, out NativeFit fit, double preferredSpan,
            Func<LanePose, bool> clear = null, IReadOnlyList<double> junctions = null)
        {
            if (clear != null && TryFitWithFallback(path, out fit, preferredSpan, clear, junctions)) return true;
            if (TryFitWithFallback(path, out fit, preferredSpan, requiredNodes: junctions)) return true;
            return path != null && path.Length > 0 && path.Length <= MaxLength * MaxSegments &&
                TryPartition(path, .5, .05, null, out fit, junctions);
        }

        public static bool TryFit(ConnectPath path, out NativeFit fit, double minimumSpan = MinLength,
            Func<LanePose, bool> allowNode = null, IReadOnlyList<double> requiredNodes = null)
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
            if (flatStart > 0) Cut(flatStart, minimumSpan);
            if (flatEnd > 0) Cut(path.Length - flatEnd, minimumSpan);
            foreach (double station in path.TransitionEnds()) Cut(station, minPiece);
            // The point at which curvature starts changing can lie within
            // centimetres of the vertical transition. Prioritize that spiral
            // boundary, then approximate the height over the shared interval.
            if (path.Crossing != null)
                foreach (double change in path.Crossing.GradeChanges()) Cut(change, minPiece);
            if (path.Vertical != null && !path.Vertical.TerrainProfile)
                foreach (double change in path.Vertical.Knots) Cut(change, minPiece);
            if (path.Vertical == null && path.Crossing == null && Abs(path.EntryGrade - path.ExitGrade) > 1e-8)
            {
                // These vertical cuts are optional. On the final corner fit
                // leave room to subdivide both sides of a short spiral.
                double room = path.IsCorner && minPiece == MinimumSpan ? 2 * minPiece : minPiece;
                Cut(path.Length * ConnectPath.BlendStart, room);
                Cut(path.Length * ConnectPath.BlendEnd, room);
            }

            var candidate = new NativeFit(minimumSpan);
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
            // FindCut may have shifted a knot past the landing to keep
            // clear of another road. Prefer the unrestricted partition
            // before putting a grade change inside the shared junction.
            bool Tangent(NativeSegment part, double grade) =>
                Abs(part.GradeAt(0) - grade) < 1e-5 && Abs(part.GradeAt(1) - grade) < 1e-5 &&
                Abs(part.D.Z - part.A.Z - .01 * (part.End - part.Start) * grade) < 1e-5;
            if (flatStart >= MinimumSpan && !Tangent(candidate.segments[0], path.EntryGrade) ||
                flatEnd >= MinimumSpan && !Tangent(candidate.segments[candidate.segments.Count - 1], path.ExitGrade)) return false;
            fit = candidate;
            return true;
        }

        private bool Append(ConnectPath path, double start, double end, double minPiece, Func<LanePose, bool> allow,
            bool blendRun = false)
        {
            if (segments.Count >= MaxSegments) return false;
            var segment = new NativeSegment(path, start, end, blendRun);
            double plan = 0, height = 0, heading = 0, curvature = 0;
            double previous = -1;
            foreach (double d in path.FitStations(start, end))
            {
                var reference = path.At(d);
                // Project each reference station onto the cubic in plan. Bézier
                // parameter is nonlinear in distance even on a constant-radius arc.
                double t = (d - start) / (end - start);
                for (int j = 0; j < 4 && d > start && d < end; j++)
                {
                    var p = segment.At(t, out double speed);
                    double step = ((reference.X - p.X) * p.Tx + (reference.Y - p.Y) * p.Ty) / speed;
                    t = Max(0, Min(1, t + step));
                    if (Abs(step) < 1e-10) break;
                }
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
                plan = Max(plan, reference.DistanceTo(q));
                height = Max(height, Abs(reference.Z - q.Z));
                heading = Max(heading, Abs(Atan2(reference.Tx * q.Ty - reference.Ty * q.Tx,
                    reference.Tx * q.Tx + reference.Ty * q.Ty)));
                curvature = Max(curvature, Abs(reference.Curvature - q.Curvature));
            }
            // A small height error can hide a grade spike at the boundary
            // between an easing curve and a constant slope. If this is an
            // automatic fit, split only the affected cubic at the same radius.
            bool steep = LanePose.Finite(path.FitGradeLimit) &&
                GradeExtrema.Measure(segment.A, segment.B, segment.C, segment.D).Magnitude > path.FitGradeLimit;
            if (end - start >= 2 * minPiece &&
                (steep || plan > .012 || height > .02 || heading > .08 * PI / 180 || curvature > .0002))
            {
                double mid = (start + end) / 2;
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
                    return Append(path, start, mid, minPiece, allow) && Append(path, mid, end, minPiece, allow);
            }
            if (steep) return false;
            // On a very short spiral, bound the integrated direction error.
            // A peak difference in inverse metres alone is misleading when
            // the entire transition may fit within a few centimetres.
            bool tight = minimumSpan < MinimumSpan && path.IsLoop && curvature * (end - start) <= .15 * PI / 180;
            if (!(plan <= .03 && height <= .04 && heading <= .15 * PI / 180 && (curvature <= .0004 || tight)))
            {
                // Retry only a constrained loop end, with the same error
                // budget, positions, unit tangents and endpoint grades.
                if (blendRun || allow == null || !path.IsLoop) return false;
                bool entry = start == 0 && path.At(start).Curvature == 0 && path.At(end).Curvature != 0;
                bool exit = end == path.Length && path.At(end).Curvature == 0 && path.At(start).Curvature != 0;
                return (entry || exit) && Append(path, start, end, minPiece, allow, true);
            }
            MaxPositionError = Max(MaxPositionError, plan);
            MaxHeightError = Max(MaxHeightError, height);
            MaxHeadingError = Max(MaxHeadingError, heading);
            MaxCurvatureError = Max(MaxCurvatureError, curvature);
            segments.Add(segment);
            return true;
        }
    }
}
