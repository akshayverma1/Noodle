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
        internal readonly double? Departure;

        internal Clothoid(double start, double end, double length, int first, int last,
            bool eased = false, double startRate = 0, double endRate = 0, double? departure = null)
        {
            Start = start;
            End = end;
            Length = length;
            First = first;
            Last = last;
            Eased = eased;
            StartRate = startRate;
            EndRate = endRate;
            Departure = departure;
        }

        public double CurvatureAt(double t) => !Eased ? Start + (End - Start) * t :
            Start + (End - Start) * t * t * (3 - 2 * t) +
            Length * t * (1 - t) * (StartRate * (1 - t) - EndRate * t);
        public double RateAt(double t) => !Eased ? (End - Start) / Length :
            6 * t * (1 - t) * (End - Start) / Length +
            StartRate * (1 - t) * (1 - 3 * t) + EndRate * t * (3 * t - 2);

        // Each solver chooses the subdivisions. Advance from the previous
        // endpoint, keeping the unwrapped heading for the next piece.
        internal double AppendSamples(List<LanePose> plan, double origin)
        {
            double x = plan[First].X, y = plan[First].Y, heading = origin;
            int count = Last - First;
            for (int j = 1; j <= count; ++j)
            {
                double t = (double)j / count;
                ConnectSolver.Integrate(origin, Start, End, Length, (double)(j - 1) / count, t,
                    ref x, ref y, Eased, StartRate, EndRate);
                heading = origin + ConnectSolver.TurnAt(t, Start, End, Length, Eased, StartRate, EndRate);
                plan.Add(new LanePose(x, y, 0, Math.Cos(heading), Math.Sin(heading)));
            }
            return heading;
        }
    }

    public sealed partial class ConnectPath
    {
        private readonly double[] stations;
        private readonly double z0, z1;
        internal bool IsCorner { get; }
        private readonly NativeSegment[] surveyCurves;
        private readonly int[] lastSamples;
        private readonly Dictionary<int, LanePose> departures;
        internal IEnumerable<double> DrawJoins()
        {
            if (departures != null)
                foreach (int index in departures.Keys) yield return stations[index];
        }
        private bool measured => surveyCurves != null;
        public IReadOnlyList<double> CornerStations { get; private set; } = Array.Empty<double>();
        public VerticalCurve Vertical { get; }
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

        // At a lane change the incoming and outgoing centrelines can have
        // different positions at the same station. Start on the outgoing one.
        public (double Start, double End, LanePose First) SurveySection(int index) =>
            (index == 0 ? 0 : stations[lastSamples[index - 1]], stations[lastSamples[index]], surveyCurves[index].At(0));

        // A display profile for existing, topologically connected geometry.
        // The two physical mouths at a single node can be offset on all
        // three axes. Never insert an artificial grade between those mouths.
        // A missing graph does not invalidate the native edit.
        public static ConnectPath ExistingProfile(IReadOnlyList<LanePose[]> curves) =>
            ReadBeziers(curves, true, out var path, true, profileOnly: true) ? path : null;

        private static bool ReadBeziers(IReadOnlyList<LanePose[]> curves, bool survey, out ConnectPath path,
            bool connected = false, bool profileOnly = false)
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
                if (profileOnly) steps = Math.Min(steps, (ConnectSolver.MaxSamples - 2) / curves.Count);
                if (steps < 1) return false;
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
                            if ((!connected && prev.DistanceTo(p) > .01) || (!profileOnly && Math.Abs(prev.Z - p.Z) > .01) ||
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
                if (end - next < 1e-8) next = end;
                else if (next - start < 1e-8) continue;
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
            measured ? GradeAt(Length) : 200 * (z1 - z0) / Length - EntryGrade;

        internal ConnectPath(List<LanePose> plan, List<Clothoid> pieces, double z0, double? z1, double grade,
            bool isLoop = false, LoopCrossing crossing = null,
            VerticalCurve vertical = null, NativeSegment[] surveyCurves = null, int[] lastSamples = null,
            double fitGradeLimit = double.PositiveInfinity, bool corner = false, CornerBend bend = null, int grip = -1)
        {
            IsLoop = isLoop;
            this.grip = grip;
            this.bend = bend;
            IsCorner = corner;
            FitGradeLimit = fitGradeLimit;
            this.z0 = z0;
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
            // A free end follows the requested grade over the measured length.
            this.z1 = z1 ?? z0 + grade * Length / 100;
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
                }
                return;
            }
            // Designed roads have a curvature law for every span. Surveys
            // and displaced corners already supplied their own samples above.
            List<double> corners = null;
            foreach (var piece in pieces)
            {
                Eased |= piece.Eased;
                double start = stations[piece.First], span = stations[piece.Last] - start;
                int first = piece.First;
                if (piece.Departure.HasValue)
                {
                    // A straight can meet a curve with a different curvature
                    // or another straight at a corner. Keep both sides at the
                    // same station and height without duplicating a sample.
                    var p = plan[first];
                    double tx = Math.Cos(piece.Departure.Value), ty = Math.Sin(piece.Departure.Value);
                    if (tx * p.Tx + ty * p.Ty < .99999) (corners ??= new List<double>()).Add(start);
                    departures ??= new Dictionary<int, LanePose>();
                    departures.Add(first, new LanePose(p.X, p.Y, p.Z, tx, ty, piece.Start, piece.RateAt(0)));
                    ++first;
                }
                for (int i = first; i <= piece.Last; i++)
                {
                    var p = plan[i];
                    double t = (stations[i] - start) / span;
                    plan[i] = new LanePose(p.X, p.Y, Height(stations[i]), p.Tx, p.Ty,
                        piece.CurvatureAt(t), piece.RateAt(t));
                }
            }
            if (corners != null) CornerStations = corners.AsReadOnly();
        }

        // The central 16% linearly blends entry and exit grade. Elevation is
        // quadratic there and linear elsewhere (see crest in model.js).
        private static double Crest(double t)
        {
            const double halfBlend = (BlendEnd - BlendStart) / 2;
            double u = Math.Abs(t - .5);
            return u > halfBlend ? .5 - u : .5 - halfBlend / 2 - u * u / (2 * halfBlend);
        }

        internal double Height(double d)
        {
            if (Vertical != null) return Vertical.Height(d);
            if (Crossing != null) return Crossing.Height(d);
            double delta = z1 - z0;
            return z0 + delta * d / Length + (Length * EntryGrade / 100 - delta) * Crest(d / Length);
        }

        public ConnectPath WithVertical(VerticalCurve vertical)
        {
            if (vertical == null || Math.Abs(vertical.Length - Length) > 1e-6 || measured || Crossing != null)
                throw new ArgumentException("A vertical curve must span the whole plan.");
            return new ConnectPath(new List<LanePose>(Points), new List<Clothoid>(Pieces),
                vertical.Start, vertical.End, vertical.Grade(0), IsLoop, vertical: vertical, corner: IsCorner, bend: bend, grip: grip);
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
            // The basic crest already has its extreme grades at the endpoints.
            return (distances.ToArray(), grades.ToArray());
        }

        /// <summary>Sample at a horizontal distance in metres, clamped to the path.</summary>
        public LanePose At(double d) => At(d, false);

        internal LanePose At(double d, bool departing)
        {
            if (double.IsNaN(d)) throw new ArgumentOutOfRangeException(nameof(d));
            if (d <= 0) return Points[0];
            if (d >= Length) return Points[Points.Count - 1];

            int i = Array.BinarySearch(stations, d);
            if (i >= 0) return departing && departures != null && departures.TryGetValue(i, out var outgoing)
                ? outgoing : Points[i];
            i = ~i;
            var a = departures != null && departures.TryGetValue(i - 1, out var next) ? next : Points[i - 1];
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
            if (bend != null)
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
            if ((IsCorner || bend != null || Crossing != null || Vertical?.TerrainProfile == true) &&
                (a.Curvature != 0 || b.Curvature != 0))
            {
                // Terrain can force short spans too. Interpolate position and
                // tangent together so a cut between samples stays on the curve.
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
