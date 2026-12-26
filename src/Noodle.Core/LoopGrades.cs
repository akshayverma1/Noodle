using static System.Math;

namespace Noodle.Core
{
    public static partial class LoopSolver
    {
        // The grade on each level-to-level leg ramps up and down in the
        // outer quarters. Its integral is 3/4 of the same constant grade.
        // Leave room for the conversion to native cubic curves. The actual
        // polynomial extrema are checked again before Apply.
        private readonly struct GradeRuns
        {
            internal readonly double First, Last, Turn, Limit;
            internal double FitLimit => Enabled ? Limit * .998 : double.PositiveInfinity;
            internal bool Enabled => Turn > 0;

            internal GradeRuns(double limit, double a, double b, bool over, double clearance,
                double flatA, double flatB)
            {
                Limit = limit;
                double scale = 1 / (.0075 * limit * .98);
                First = over ? 0 : flatA + Abs(b + clearance - a) * scale;
                Last = over ? flatB + Abs(a + clearance - b) * scale : 0;
                Turn = clearance * scale;
            }

            // The level deck consumes min(radius * factor, deckLimit) at
            // each end of the middle leg. Invert both linear branches.
            internal double Radius(double requested, double sweep, double factor, double deckLimit)
            {
                if (!Enabled) return requested;
                double minimum = Min(Turn / sweep, (Turn + 2 * deckLimit) / (sweep + 2 * factor));
                return Max(requested, Ceiling(minimum * 100) / 100);
            }

            internal bool Fits(double lengthA, double lengthB, double deck) =>
                !Enabled || (lengthA >= First + deck - 1e-7 && lengthB >= Last + deck - 1e-7);
        }
    }
}
