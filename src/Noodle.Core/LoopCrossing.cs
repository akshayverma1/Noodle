using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    // Two stations at the same plan position, never a shared junction.
    // The lower approach is the reference for the editable grade or rise.
    public sealed class LoopCrossing
    {
        public double First { get; }
        public double Second { get; }
        public bool Over { get; }
        public bool Right { get; }
        public bool Repositioned => Alignment?.Shape.Moved == true;
        public double BendRadius(bool first)
        {
            if (Alignment == null) return 0;
            var layout = Alignment.Shape;
            if (Abs(first ? layout.InTurn : layout.OutTurn) < 1e-10) return 0;
            return first ? layout.InRadius : layout.OutRadius;
        }
        public bool BendEdited(bool first) => first ? Alignment?.Shape.AutoA != null : Alignment?.Shape.AutoB != null;
        public double BendMinimum => LoopSolver.RadiusFloor(Alignment?.width ?? 0);
        public double Clearance { get; }
        public double LowerGrade { get; }
        public double LowerRise { get; }
        public double CrossingAngle { get; }
        public double Radius { get; }
        public double DeckHalf { get; }
        public double FirstLevel { get; }
        public double SecondLevel { get; }
        internal readonly LoopSolver.Alignment Alignment;
        private readonly double start, end, length, contactA, contactB;
        private readonly VerticalCurve entry, turn, exit;
        internal double FlatStart { get; }
        internal double FlatEnd { get; }

        internal LoopCrossing(double z0, double z1, double length, double first, double second,
            bool over, bool right, double angle, double clearance, double grade, double? rise, double deckHalf, double radius, LoopSolver.Alignment alignment,
            double flatStart, double flatEnd, double contactA, double contactB)
        {
            Radius = radius;
            Alignment = alignment;
            First = first;
            Second = second;
            Over = over;
            Right = right;
            Clearance = clearance;
            CrossingAngle = angle;
            start = z0;
            end = z1;
            this.length = length;
            DeckHalf = deckHalf;
            double approach = first - DeckHalf, departure = length - second - DeckHalf;
            FlatStart = Min(flatStart, approach * .5);
            FlatEnd = Min(flatEnd, departure * .5);
            // Grade is the sustained slope between easements. Follow the
            // existing road through the mouth, ease to the chosen grade,
            // then ease to zero at the deck. Under runs from deck to B.
            this.contactA = contactA;
            this.contactB = contactB;
            double run = over ? approach - FlatStart : FlatEnd - departure;
            double lowerContact = over ? contactA : contactB;
            double transition = .01 * lowerContact * ((over ? FlatStart : -FlatEnd) + .125 * run);
            LowerRise = rise ?? (grade * run * .0075 + transition);
            LowerGrade = rise.HasValue ? (LowerRise - transition) / (.0075 * run) : grade;
            double low = (over ? z0 : z1) + LowerRise;
            FirstLevel = over ? low : low + clearance;
            SecondLevel = over ? low + clearance : low;
            entry = VerticalCurve.Between(z0 + .01 * FlatStart * contactA, FirstLevel, approach - FlatStart, contactA);
            turn = VerticalCurve.Between(FirstLevel, SecondLevel, second - first - 2 * deckHalf);
            exit = VerticalCurve.Between(SecondLevel, z1 - .01 * FlatEnd * contactB, departure - FlatEnd, 0, contactB);
        }

        internal IEnumerable<double> GradeChanges()
        {
            for (int i = 1; i < entry.Knots.Count - 1; ++i) yield return FlatStart + entry.Knots[i];
            for (int i = 1; i < turn.Knots.Count - 1; ++i) yield return First + DeckHalf + turn.Knots[i];
            for (int i = 1; i < exit.Knots.Count - 1; ++i) yield return Second + DeckHalf + exit.Knots[i];
        }

        internal double Height(double d)
        {
            if (d <= FlatStart) return start + .01 * Max(0, d) * contactA;
            if (d >= length - FlatEnd) return end - .01 * Max(0, length - d) * contactB;
            if (d < First - DeckHalf) return entry.Height(d - FlatStart);
            if (d <= First + DeckHalf) return FirstLevel;
            if (d < Second - DeckHalf) return turn.Height(d - First - DeckHalf);
            if (d <= Second + DeckHalf) return SecondLevel;
            return exit.Height(d - Second - DeckHalf);
        }

        internal double Grade(double d)
        {
            if (d <= FlatStart) return contactA;
            if (d >= length - FlatEnd) return contactB;
            if (d < First - DeckHalf) return entry.Grade(d - FlatStart);
            if (d <= First + DeckHalf) return 0;
            if (d < Second - DeckHalf) return turn.Grade(d - First - DeckHalf);
            if (d <= Second + DeckHalf) return 0;
            return exit.Grade(d - Second - DeckHalf);
        }

        // Check the exported cubics independently of the sampled design.
        // Each pass is one uninterrupted span. The first and last nodes
        // of adjacent segments are normal joins and cannot be a crossing.
        public static bool Measure(IReadOnlyList<CrossingCurve> roads, bool returningAbove, out double separation) =>
            Measure(roads, returningAbove, out separation, out _, out _);

        public static bool Measure(IReadOnlyList<CrossingCurve> roads, bool returningAbove, out double separation,
            out int upper, out int lower)
        {
            upper = lower = -1;
            separation = double.PositiveInfinity;
            int contacts = 0;
            if (roads == null) return false;
            for (int i = 0; i < roads.Count; ++i)
            for (int j = i + 2; j < roads.Count; ++j)
            {
                double gap = returningAbove ? roads[i].Below(roads[j]) : roads[j].Below(roads[i]);
                if (double.IsPositiveInfinity(gap)) continue;
                separation = Min(separation, gap);
                upper = returningAbove ? j : i;
                lower = returningAbove ? i : j;
                ++contacts;
            }
            return contacts == 1 && separation > 0;
        }

        internal LoopCrossing WithGrade(double lowerGrade, double endHeight) =>
            new LoopCrossing(start, endHeight, length, First, Second, Over, Right, CrossingAngle, Clearance, lowerGrade, null, DeckHalf, Radius, Alignment, FlatStart, FlatEnd, contactA, contactB);
    }
}
