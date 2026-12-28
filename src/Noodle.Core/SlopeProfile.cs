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
        public SlopeShape Shape { get; }
        public bool FromEnd { get; }
        public double Length { get; }
        public double Ease { get; }
        public double MaxEase { get; }
        public double Rise { get; }
        public double Grade { get; }
        // The graph always reads A to B, even when the input is a
        // positive rise measured from a fixed B towards a free A.
        public double OutboundGrade => FromEnd ? -Grade : Grade;
        public double ReturnGrade => descent == null ? OutboundGrade : descent.Grade(.5 * descent.Length);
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

        // Set an exact grade OR an exact height. The crest control is on
        // an existing node so it survives relocation and save/reload.
        public SlopeProfile(IReadOnlyList<double> distances, double a, double b, double entry, double exit,
            SlopeShape shape = SlopeShape.Between, double? ease = null, bool byHeight = true, double value = 0,
            bool fromEnd = false, int peak = 0, int plateauEnd = 0, double? limit = null,
            IReadOnlyList<double> junctions = null)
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
            double Easing(double distance) => Max(0, Min(.5 * Shortest(distance), ease ?? .25 * Shortest(distance)));
            if (cap)
            {
                if (!(limit.Value > 0) || !LanePose.Finite(limit.Value)) throw new ArgumentException(nameof(limit));
                // The area under the grade diagram is the rise. As the
                // approach gets longer, that area is piecewise linear in
                // its length. Interpolate on the first interval that reaches
                // the limit, including the change to/from automatic easing.
                double available = crest ? Length - deck : 2 * run;
                double pivot = available / 2;
                double edge = ease.HasValue ? Min(pivot, 2 * Max(0, ease.Value)) : pivot;
                double start = 0, h = 0;
                foreach (double next in new[] { edge, pivot, available - edge, run })
                {
                    double end = Min(run, next);
                    if (end <= start) continue;
                    double change = VerticalCurve.RiseForGrade(value, end, entry, 0, Easing(end)) * Sign(value);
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
            Ease = Easing(run);
            Rise = shape == SlopeShape.Between ? b - a : byHeight ? value : Limited ? Sign(value) * limit.Value :
                VerticalCurve.RiseForGrade(value, run, entry, approachEnd, Ease);
            climb = VerticalCurve.Between(a, a + Rise, run, entry, approachEnd, Ease);
            Grade = shape != SlopeShape.Between && !byHeight ? value : climb.Grade(.5 * run);
            if (crest) descent = VerticalCurve.Between(a + Rise, b, Length - leave, 0, exit, Ease);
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
