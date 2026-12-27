using System;
using System.Collections.Generic;

namespace Noodle.Core
{
    /// <summary>Plan coordinates x right, y down. Height z up. Positive curvature turns right.</summary>
    public readonly struct LanePose
    {
        public readonly double X, Y, Z, Tx, Ty, Curvature, CurvatureRate;

        public LanePose(double x, double y, double z, double tx, double ty, double curvature = 0,
            double curvatureRate = 0)
        {
            X = x;
            Y = y;
            Z = z;
            Tx = tx;
            Ty = ty;
            Curvature = curvature;
            CurvatureRate = curvatureRate;
        }

        internal bool IsValid => Finite(X) && Finite(Y) && Finite(Z) && Finite(Curvature)
            && Finite(CurvatureRate) && Finite(Tx) && Finite(Ty) && Tx * Tx + Ty * Ty > 1e-16;

        internal static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);

        // The inner edge folds when half the road width reaches the turn radius.
        public bool FoldsInsideEdge(double width) => Math.Abs(Curvature) * width * .5 >= 1;

        internal double DistanceTo(LanePose p)
        {
            double dx = X - p.X, dy = Y - p.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

    /// <summary>Signed endpoint curvatures in 1/m and analytical arc length in metres.</summary>
    public readonly struct Clothoid
    {
        public readonly double Start, End, Length;
        public readonly double StartRate, EndRate;
        public readonly bool Eased;
        internal readonly int First, Last;

        internal Clothoid(double start, double end, double length, int first, int last,
            bool eased = false, double startRate = 0, double endRate = 0)
        {
            Start = start;
            End = end;
            Length = length;
            First = first;
            Last = last;
            Eased = eased;
            StartRate = startRate;
            EndRate = endRate;
        }

        public double CurvatureAt(double t) => !Eased ? Start + (End - Start) * t :
            Start + (End - Start) * t * t * (3 - 2 * t) +
            Length * t * (1 - t) * (StartRate * (1 - t) - EndRate * t);
        public double RateAt(double t) => !Eased ? (End - Start) / Length :
            6 * t * (1 - t) * (End - Start) / Length +
            StartRate * (1 - t) * (1 - 3 * t) + EndRate * t * (3 * t - 2);
    }

    public sealed partial class ConnectPath
    {
        private readonly double[] stations;
        private readonly double z0, z1;
        private readonly bool[] sampled;
        internal bool IsCorner { get; }
        private readonly NativeSegment[] surveyCurves;
        private readonly int[] lastSamples;
        private bool measured => surveyCurves != null;
        public IReadOnlyList<double> CornerStations { get; private set; } = Array.Empty<double>();
        public VerticalCurve Vertical { get; }
        public double LevelAt { get; }
        public double LevelBlend { get; }
        internal const double BlendStart = .42, BlendEnd = .58;
        internal double StationAt(int index) => stations[index];
        public double EndStation(int piece) => StationAt(Pieces[piece].Last);

        public bool FoldsInsideEdge(double width)
        {
            for (int i = 0; i < Points.Count; ++i)
                if (Points[i].FoldsInsideEdge(width)) return true;
            return false;
        }

        public static bool TryFromBeziers(IReadOnlyList<LanePose[]> curves, out ConnectPath path) =>
            ReadBeziers(curves, false, out path);

        // The Slope tool surveys existing roads or tracks. Two connected
        // edges may meet at a corner. A height edit must leave that angle
        // intact, while new alignments still require continuous tangents.
        public static bool TrySurvey(IReadOnlyList<LanePose[]> curves, out ConnectPath path) =>
            ReadBeziers(curves, true, out path);

        // Network nodes can join laterally offset mouths. Only callers
        // that have checked the actual shared node may allow these seams.
        public static bool TrySurveyConnected(IReadOnlyList<LanePose[]> curves, out ConnectPath path) =>
            ReadBeziers(curves, true, out path, true);

        private static bool ReadBeziers(IReadOnlyList<LanePose[]> curves, bool survey, out ConnectPath path,
            bool connected = false)
        {
            path = null;
            var points = new List<LanePose>();
            var measuredCurves = new NativeSegment[curves.Count];
            var ends = new int[curves.Count];
            var corners = new List<int>();
            int index = 0;
            foreach (var controls in curves)
            {
                if (controls == null || controls.Length != 4) return false;
                var segment = new NativeSegment(controls);
                double steps = Math.Max(16, Math.Ceiling((controls[0].DistanceTo(controls[1]) +
                    controls[1].DistanceTo(controls[2]) + controls[2].DistanceTo(controls[3])) / .5));
                if (!(steps < ConnectSolver.MaxSamples - points.Count)) return false;
                for (int j = 0; j <= steps; ++j)
                {
                    var p = segment.At(j / steps);
                    if (!p.IsValid) return false;
                    if (points.Count > 0)
                    {
                        var prev = connected && j == 1 ? segment.At(0) : points[points.Count - 1];
                        if (j == 0)
                        {
                            if ((!connected && prev.DistanceTo(p) > .01) || Math.Abs(prev.Z - p.Z) > .01 ||
                                !survey && prev.Tx * p.Tx + prev.Ty * p.Ty < .99999) return false;
                            if (prev.Tx * p.Tx + prev.Ty * p.Ty < .99999) corners.Add(points.Count - 1);
                            continue;
                        }
                        if (prev.DistanceTo(p) < 1e-6) return false;
                    }
                    points.Add(p);
                }
                measuredCurves[index] = segment;
                ends[index++] = points.Count - 1;
            }
            if (points.Count < 2) return false;
            path = new ConnectPath(points, new List<Clothoid>(), points[0].Z, points[points.Count - 1].Z,
                measuredCurves[0].GradeAt(0), surveyCurves: measuredCurves, lastSamples: ends);
            if (corners.Count > 0) path.CornerStations = corners.ConvertAll(path.StationAt).AsReadOnly();
            return true;
        }

        // Include every sampled vertex and chord midpoint in the fit check.
        // This also visits short transitions between the native nodes.
        internal IEnumerable<double> FitStations(double start, double end)
        {
            int index = Array.BinarySearch(stations, start);
            index = index >= 0 ? index + 1 : ~index;
            yield return start;
            while (start < end)
            {
                double next = Math.Min(end, stations[index++]);
                // A split can land on an existing sample to within rounding.
                if (next - start < 1e-8) continue;
                if (end - next < 1e-8) next = end;
                int count = 2 * (int)Math.Ceiling((next - start) / .5);
                for (int i = 1; i < count; i++)
                    yield return start + (next - start) * i / count;
                yield return next;
                start = next;
            }
        }

        public IReadOnlyList<LanePose> Points { get; }
        public IReadOnlyList<Clothoid> Pieces { get; }
        public bool IsLoop { get; }
        public LoopCrossing Crossing { get; }
        public bool Eased { get; }
        public double Length { get; }
        public double EntryGrade { get; }
        // Optional subdivision target for an automatically graded alignment.
        // Independent of the final limit on the actual network.
        internal double FitGradeLimit { get; }
        public double ExitGrade => Vertical != null ? Vertical.Grade(Length) : Crossing != null ? Crossing.Grade(Length) :
            measured ? GradeAt(Length) : LevelAt > 0 ? 0 : 200 * (z1 - z0) / Length - EntryGrade;

        internal ConnectPath(List<LanePose> plan, List<Clothoid> pieces, double z0, double z1, double grade,
            bool isLoop = false, double levelAt = 0, LoopCrossing crossing = null,
            VerticalCurve vertical = null, NativeSegment[] surveyCurves = null, int[] lastSamples = null,
            double fitGradeLimit = double.PositiveInfinity, bool corner = false, CornerBend bend = null)
        {
            IsLoop = isLoop;
            this.bend = bend;
            IsCorner = corner;
            FitGradeLimit = fitGradeLimit;
            this.z0 = z0;
            this.z1 = z1;
            this.surveyCurves = surveyCurves;
            this.lastSamples = lastSamples;
            Crossing = crossing;
            Vertical = vertical;
            EntryGrade = vertical?.Grade(0) ?? crossing?.Grade(0) ?? grade;
            // Match geometry.js by measuring station along the sampled plan.
            stations = new double[plan.Count];
            int currentCurve = 0;
            for (int i = 1; i < plan.Count; i++)
            {
                // Count distance along the pavement only. Crossing from
                // one mouth to the other adds no artificial running length.
                var previous = measured && lastSamples[currentCurve] == i - 1
                    ? surveyCurves[++currentCurve].At(0) : plan[i - 1];
                stations[i] = stations[i - 1] + previous.DistanceTo(plan[i]);
            }

            Length = stations[stations.Length - 1];
            LevelAt = levelAt;
            LevelBlend = Math.Min(18, Math.Min(levelAt * .12, (Length - levelAt) * .65));
            sampled = new bool[plan.Count];
            for (int i = 0; i < sampled.Length; ++i) sampled[i] = true;
            Points = plan.AsReadOnly();
            Pieces = pieces.AsReadOnly();
            if (measured) return;
            if (bend != null)
            {
                Eased = bend.Eased;
                for (int i = 0; i < plan.Count; ++i)
                {
                    var p = plan[i];
                    plan[i] = new LanePose(p.X, p.Y, Height(stations[i]), p.Tx, p.Ty, p.Curvature, p.CurvatureRate);
                    sampled[i] = false;
                }
                return;
            }
            foreach (var piece in pieces)
            {
                Eased |= piece.Eased;
                double start = stations[piece.First], span = stations[piece.Last] - start;
                for (int i = piece.First; i <= piece.Last; i++)
                {
                    var p = plan[i];
                    sampled[i] = false;
                    double t = (stations[i] - start) / span;
                    plan[i] = new LanePose(p.X, p.Y, Height(stations[i]), p.Tx, p.Ty,
                        piece.CurvatureAt(t), piece.RateAt(t));
                }
            }
            for (int i = 0; i < plan.Count; ++i)
            {
                if (!sampled[i]) continue;
                var p = plan[i];
                plan[i] = new LanePose(p.X, p.Y, Height(stations[i]), p.Tx, p.Ty, SampleCurvature(stations[i]));
            }
        }

        private void Direction(double d, out double x, out double y)
        {
            int i = Array.BinarySearch(stations, d);
            if (i >= 0) { x = Points[i].Tx; y = Points[i].Ty; return; }
            i = Math.Min(stations.Length - 1, Math.Max(1, ~i));
            var a = Points[i - 1]; var b = Points[i];
            double u = (d - stations[i - 1]) / (stations[i] - stations[i - 1]);
            x = a.Tx + u * (b.Tx - a.Tx); y = a.Ty + u * (b.Ty - a.Ty);
        }

        private double SampleCurvature(double d)
        {
            double step = Math.Min(1.9, Length / 5);
            double centre = Math.Max(step, Math.Min(Length - step, d));
            Direction(centre - step, out double ax, out double ay);
            Direction(centre + step, out double bx, out double by);
            return Math.Atan2(ax * by - ay * bx, ax * bx + ay * by) / (2 * step);
        }

        // The central 16% linearly blends entry and exit grade. Elevation is
        // quadratic there and linear elsewhere (see crest in model.js).
        private static double Crest(double t)
        {
            const double halfBlend = (BlendEnd - BlendStart) / 2;
            double u = Math.Abs(t - .5);
            return u > halfBlend ? .5 - u : .5 - halfBlend / 2 - u * u / (2 * halfBlend);
        }

        private double Height(double d)
        {
            if (Vertical != null) return Vertical.Height(d);
            if (Crossing != null) return Crossing.Height(d);
            if (LevelAt > 0)
            {
                double tail = LevelAt + LevelBlend - d;
                double run = d <= LevelAt - LevelBlend ? d : d >= LevelAt + LevelBlend ? LevelAt :
                    LevelAt - tail * tail / (4 * LevelBlend);
                return z0 + run * EntryGrade / 100;
            }
            double delta = z1 - z0;
            return z0 + delta * d / Length + (Length * EntryGrade / 100 - delta) * Crest(d / Length);
        }

        // Reuse the solved plan when the editor holds a height instead of a
        // percentage. Rebuild the sampled heights as well as the profile.
        public ConnectPath WithGrade(double grade, double? endHeight = null)
        {
            if (measured || !LanePose.Finite(grade) || !LanePose.Finite(endHeight ?? z1))
                throw new ArgumentException("A design profile requires finite heights and grade.");
            return new ConnectPath(new List<LanePose>(Points), new List<Clothoid>(Pieces),
                z0, endHeight ?? z1, grade, IsLoop, LevelAt, crossing: Crossing?.WithGrade(grade, endHeight ?? z1),
                corner: IsCorner, bend: bend);
        }

        public ConnectPath WithVertical(VerticalCurve vertical)
        {
            if (vertical == null || Math.Abs(vertical.Length - Length) > 1e-6 || measured || Crossing != null)
                throw new ArgumentException("A vertical curve must span the whole plan.");
            return new ConnectPath(new List<LanePose>(Points), new List<Clothoid>(Pieces),
                vertical.Start, vertical.End, vertical.Grade(0), IsLoop, vertical: vertical, corner: IsCorner, bend: bend);
        }

        public double GradeForMidpoint(double zMid) =>
            100 * ((zMid - (z0 + z1) * .5) / Crest(.5) + z1 - z0) / Length;

        public double GradeAt(double d)
        {
            if (Vertical != null) return Vertical.Grade(d);
            if (Crossing != null) return Crossing.Grade(Math.Max(0, Math.Min(Length, d)));
            if (measured)
            {
                // Recover Bezier t from the dense station table. The native tangent
                // gives the actual grade, including at the ends of a vertical curve.
                if (d <= 0) return EntryGrade;
                if (d >= Length) return surveyCurves[surveyCurves.Length - 1].GradeAt(1);
                int i = Array.BinarySearch(stations, d);
                i = i < 0 ? ~i : i;
                int curve = Array.BinarySearch(lastSamples, i);
                if (curve < 0) curve = ~curve;
                int start = curve == 0 ? 0 : lastSamples[curve - 1];
                double fraction = (d - stations[i - 1]) / (stations[i] - stations[i - 1]);
                return surveyCurves[curve].GradeAt((i - 1 - start + fraction) / (lastSamples[curve] - start));
            }
            if (LevelAt > 0) return EntryGrade * Math.Max(0, Math.Min(1, (LevelAt + LevelBlend - d) / (2 * LevelBlend)));
            double u = (d / Length - BlendStart) / (BlendEnd - BlendStart);
            return EntryGrade + (ExitGrade - EntryGrade) * Math.Max(0, Math.Min(1, u));
        }

        /// <summary>Uniform graph samples plus the actual grade extrema.
        /// Distances are measured from the start, in metres.</summary>
        public (double[] Distances, double[] Grades) SampleGrades(int intervals)
        {
            if (intervals <= 0 || intervals >= ConnectSolver.MaxSamples)
                throw new ArgumentOutOfRangeException(nameof(intervals));
            var distances = new List<double>(intervals + 14);
            var grades = new List<double>(intervals + 14);
            for (int i = 0; i <= intervals; ++i)
            {
                double d = i == intervals ? Length : Length * i / intervals;
                distances.Add(d);
                grades.Add(GradeAt(d));
            }

            void Insert(double d, double grade, bool outgoing = false)
            {
                d = Math.Max(0, Math.Min(Length, d));
                int index = distances.BinarySearch(d);
                if (index >= 0 && Math.Abs(grades[index] - grade) < 1e-9) return;
                // A survey can have two different grades at a shared node.
                // GradeAt returns the arriving one, so place the departure last.
                if (index < 0) index = ~index;
                else if (outgoing) ++index;
                distances.Insert(index, d);
                grades.Insert(index, grade);
            }
            void Knot(double d) => Insert(d, GradeAt(d));

            // A loop has separate approach, turn and departure profiles.
            // Slopes change linearly between the knots and level decks.
            if (Crossing != null)
            {
                foreach (double d in Crossing.GradeChanges()) Knot(d);
                Knot(Crossing.FlatStart);
                Knot(Crossing.First - Crossing.DeckHalf);
                Knot(Crossing.First + Crossing.DeckHalf);
                Knot(Crossing.Second - Crossing.DeckHalf);
                Knot(Crossing.Second + Crossing.DeckHalf);
                Knot(Length - Crossing.FlatEnd);
            }
            else if (Vertical != null && !Vertical.TerrainProfile)
            {
                foreach (double d in Vertical.Knots) Knot(d);
            }
            else if (Vertical != null || measured)
            {
                // Keep the graph bounded even on a long terrain trace or
                // a run of many measured cubics. Only add the two peaks.
                double low = grades[0], high = low, lowAt = 0, highAt = 0;
                bool lowOutgoing = false, highOutgoing = false;
                void Peak(double d, double grade, bool outgoing = false)
                {
                    if (!LanePose.Finite(grade)) return;
                    if (grade < low) { low = grade; lowAt = d; lowOutgoing = outgoing; }
                    if (grade > high) { high = grade; highAt = d; highOutgoing = outgoing; }
                }
                if (measured)
                {
                    int start = 0;
                    for (int i = 0; i < surveyCurves.Length; ++i)
                    {
                        var c = surveyCurves[i];
                        var (min, max) = GradeExtrema.Range(c.A, c.B, c.C, c.D);
                        // Invert the same parameter table used in GradeAt.
                        int end = lastSamples[i];
                        double Distance(double t)
                        {
                            double u = start + t * (end - start);
                            int j = Math.Min((int)u, end - 1);
                            return stations[j] + (u - j) * (stations[j + 1] - stations[j]);
                        }
                        Peak(Distance(min.Parameter), min.Grade, min.Parameter == 0);
                        Peak(Distance(max.Parameter), max.Grade, max.Parameter == 0);
                        start = end;
                    }
                }
                else foreach (double d in Vertical.Knots) Peak(d, Vertical.Grade(d));
                Insert(lowAt, low, lowOutgoing);
                Insert(highAt, high, highOutgoing);
            }
            // For the basic crest and the level run the extreme grades
            // are already at the endpoints.
            return (distances.ToArray(), grades.ToArray());
        }

        /// <summary>Sample at a horizontal distance in metres, clamped to the path.</summary>
        public LanePose At(double d)
        {
            if (double.IsNaN(d)) throw new ArgumentOutOfRangeException(nameof(d));
            if (d <= 0) return Points[0];
            if (d >= Length) return Points[Points.Count - 1];

            int i = Array.BinarySearch(stations, d);
            if (i >= 0) return Points[i];
            i = ~i;
            var a = Points[i - 1];
            if (measured)
            {
                int join = Array.BinarySearch(lastSamples, i - 1);
                if (join >= 0) a = surveyCurves[join + 1].At(0);
            }
            var b = Points[i];
            double t = (d - stations[i - 1]) / (stations[i] - stations[i - 1]);
            double tx = a.Tx + (b.Tx - a.Tx) * t;
            double ty = a.Ty + (b.Ty - a.Ty) * t;
            double norm = Math.Sqrt(tx * tx + ty * ty);
            double k = a.Curvature + (b.Curvature - a.Curvature) * t, rate = a.CurvatureRate;
            if (!measured && (sampled[i] || sampled[i - 1])) k = SampleCurvature(d);
            else if (bend != null)
            {
                rate += t * (b.CurvatureRate - rate);
                if (Eased)
                {
                    var span = new Clothoid(a.Curvature, b.Curvature, stations[i] - stations[i - 1],
                        i - 1, i, true, a.CurvatureRate, b.CurvatureRate);
                    k = span.CurvatureAt(t);
                    rate = span.RateAt(t);
                }
            }
            else if (Eased)
            {
                for (int n = 0; n < Pieces.Count; n++)
                {
                    var piece = Pieces[n];
                    if (piece.Last < i) continue;
                    double u = (d - stations[piece.First]) / (stations[piece.Last] - stations[piece.First]);
                    k = piece.CurvatureAt(u);
                    rate = piece.RateAt(u);
                    break;
                }
            }
            if ((IsCorner || bend != null || Crossing != null) && (a.Curvature != 0 || b.Curvature != 0))
            {
                // Interpolate both point and tangent on the same Hermite
                // curve. A chord through spiral samples can put a short
                // section on the wrong side of its own tangent.
                double chord = stations[i] - stations[i - 1];
                double turn2 = (a.Tx - b.Tx) * (a.Tx - b.Tx) + (a.Ty - b.Ty) * (a.Ty - b.Ty);
                double arc = chord * (1 + turn2 / 24);
                double h = t * t * (3 - 2 * t);
                double left = arc * t * (1 - t) * (1 - t), right = -arc * t * t * (1 - t);
                double dh = 6 * t * (1 - t), dl = arc * (1 - t) * (1 - 3 * t), dr = arc * t * (3 * t - 2);
                tx = (b.X - a.X) * dh + a.Tx * dl + b.Tx * dr;
                ty = (b.Y - a.Y) * dh + a.Ty * dl + b.Ty * dr;
                norm = Math.Sqrt(tx * tx + ty * ty);
                return new LanePose(a.X + (b.X - a.X) * h + a.Tx * left + b.Tx * right,
                    a.Y + (b.Y - a.Y) * h + a.Ty * left + b.Ty * right, Height(d), tx / norm, ty / norm, k, rate);
            }
            return new LanePose(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, measured ? a.Z + (b.Z - a.Z) * t : Height(d),
                tx / norm, ty / norm, k, rate);
        }
    }
}
