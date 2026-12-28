using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    public enum SlopeShape { Between, Crest, End }

    /// <summary>Vertical edit along surveyed horizontal stations. Curve direction
    /// follows the picks. Reversing a stored edge never flips the slope.</summary>
    public sealed class SlopeProfile
    {
        public const double DefaultEase = 20;
        public SlopeShape Shape { get; }
        public bool FromEnd { get; }
        public double Length { get; }
        // Length in metres from the held end to the sustained grade.
        public double Ease { get; }
        public double MaxEase { get; }
        public double Rise { get; }
        public double Grade { get; }
        // The graph always reads A to B, even when the input is a
        // positive rise measured from a fixed B towards a free A.
        public double OutboundGrade => FromEnd ? -Grade : Grade;
        public double ReturnGrade { get; }
        public int Peak { get; }
        public int PlateauEnd { get; }
        // Both distances are measured from the held end. For an open end
        // the remainder after LevelStart stays at the same height.
        public double LevelStart => climb.Length;
        public double LevelEnd => leave;
        public bool Limited { get; }
        public double Start => Height(0);
        public double End => Height(Length);
        private readonly VerticalCurve climb, descent;
        private readonly double leave;

        // Distances describe the requested profile. The fitted network
        // can reuse, move or insert nodes at the resulting stations.
        public SlopeProfile(IReadOnlyList<double> distances, double a, double b, double entry, double exit,
            SlopeShape shape = SlopeShape.Between, double? ease = null, bool byHeight = true, double value = 0,
            bool fromEnd = false, int peak = 0, int plateauEnd = 0, double? limit = null,
            IReadOnlyList<double> junctions = null, double? easeIn = null, double? easeOut = null)
        {
            if (distances == null || distances.Count < 2 || distances[0] != 0) throw new ArgumentException(nameof(distances));
            for (int i = 1; i < distances.Count; ++i)
                if (!(distances[i] > distances[i - 1]) || !LanePose.Finite(distances[i]))
                    throw new ArgumentException(nameof(distances));
            Length = distances[distances.Count - 1];
            Shape = shape;
            FromEnd = shape == SlopeShape.End && fromEnd;
            if (FromEnd)
            {
                (a, b) = (b, a);
                (entry, exit) = (-exit, -entry);
            }
            bool crest = shape == SlopeShape.Crest;
            if (crest && distances.Count < 3) throw new ArgumentException("Pick a node on either side of a crest.");
            if (crest)
            {
                Peak = Max(1, Min(distances.Count - 2, peak));
                PlateauEnd = Max(Peak, Min(distances.Count - 2, plateauEnd));
            }
            double run = crest ? distances[Peak] : Length;
            leave = crest ? distances[PlateauEnd] : Length;
            double deck = leave - run;
            bool cap = limit.HasValue && shape != SlopeShape.Between && !byHeight && value != 0;
            double approachEnd = crest || cap ? 0 : exit;
            double Shortest(double distance) => crest ? Min(distance, Length - deck - distance) : distance;
            // Each percentage is relative to its own approach, excluding any
            // level run. The original metre argument still sets both lengths.
            double into = Max(0, Min(100, easeIn ?? DefaultEase));
            double away = Max(0, Min(100 - into, easeOut ?? DefaultEase));
            (double start, double end) Easing(double distance)
            {
                if (!ease.HasValue) return (distance * (into / 100), distance * (away / 100));
                double e = Max(0, Min(.5 * Shortest(distance), ease.Value));
                return (e, e);
            }
            double RiseAt(double distance)
            {
                var e = Easing(distance);
                return VerticalCurve.RiseForGrade(value, distance, entry, approachEnd, e.start, e.end);
            }
            if (cap)
            {
                if (!(limit.Value > 0) || !LanePose.Finite(limit.Value)) throw new ArgumentException(nameof(limit));
                // Percentage easing scales with distance, so the rise is
                // linear. An absolute length can meet the half-run limit.
                double available = crest ? Length - deck : 2 * run;
                double pivot = available / 2;
                double edge = ease.HasValue ? Min(pivot, 2 * Max(0, ease.Value)) : pivot;
                double start = 0, h = 0;
                foreach (double next in ease.HasValue ? new[] { edge, pivot, available - edge, run } : new[] { run })
                {
                    double end = Min(run, next);
                    if (end <= start) continue;
                    double change = RiseAt(end) * Sign(value);
                    if (change >= limit.Value && change > h)
                    {
                        run = Min(end, start + (end - start) * (limit.Value - h) / (change - h));
                        if (crest) leave = run + deck;
                        Limited = true;
                        break;
                    }
                    start = end;
                    h = change;
                }
            }
            if (junctions != null && (crest || Limited))
            {
                // Shift both boundaries together so the flat length stays exact.
                run = SlopeStations.AlignLevel(run, crest ? deck : 0, Length, FromEnd, junctions);
                if (crest) leave = run + deck;
            }
            MaxEase = .5 * Shortest(run);
            var approach = Easing(run);
            Ease = approach.start;
            Rise = shape == SlopeShape.Between ? b - a : byHeight ? value : Limited ? Sign(value) * limit.Value :
                RiseAt(run);
            climb = VerticalCurve.Between(a, a + Rise, run, entry, approachEnd, approach.start, approach.end,
                out double sustained);
            Grade = shape != SlopeShape.Between && !byHeight ? value : sustained;
            ReturnGrade = OutboundGrade;
            if (crest)
            {
                // Mirror the approach. Ease out always meets the crest or dip.
                double length = Length - leave;
                var back = ease.HasValue ? approach : Easing(length);
                descent = VerticalCurve.Between(a + Rise, b, length, 0, exit, back.end, back.start,
                    out double returning);
                ReturnGrade = returning;
            }
        }

        // Use the actual changes of grade. Zero-length or already straight
        // transitions must not introduce extra nodes.
        internal IEnumerable<double> EasingPoints()
        {
            for (int i = climb.Knots.Count - 2; i > 0; --i)
                yield return FromEnd ? Length - climb.Knots[i] : climb.Knots[i];
            if (descent != null)
                for (int i = 1; i + 1 < descent.Knots.Count; ++i)
                    yield return leave + descent.Knots[i];
        }

        public double Height(double distance)
        {
            double at = FromEnd ? Length - distance : distance;
            if (at <= climb.Length || descent == null) return climb.Height(at);
            return at < leave ? climb.End : descent.Height(at - leave);
        }

        // A zero ease is a deliberate straight grade. The crest or dip
        // can then have two distinct tangents on its two incident edges.
        public double GradeAt(double distance, bool departing = true)
        {
            if (FromEnd)
            {
                double at = Length - distance;
                return at > climb.Length || at == climb.Length && !departing && leave > at ? 0 : -climb.Grade(at);
            }
            if (distance < climb.Length || distance == climb.Length && (!departing || leave == Length && distance == Length))
                return climb.Grade(distance);
            if (descent == null || distance < leave || distance == leave && !departing) return 0;
            return descent.Grade(distance - leave);
        }
    }
}
