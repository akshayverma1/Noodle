using System;
using System.Globalization;

namespace Noodle.Mod
{
    // The panel, the map handles and the test adapter share one input format.
    internal static class DesignValue
    {
        // Shared by the game options, the in-game panel and the standalone
        // session tests. A spiral button advances five points, but typing
        // and both sliders accept every whole percentage.
        internal const int MaxLanes = 32;
        internal const int ReachStep = 10, DefaultReach = 300;
        internal const double MinReach = .01;
        internal const int DefaultAngle = 6;
        internal const double MaxAngle = 89.99, AngleStep = .5;
        private static readonly double[] ElevationSteps = { 1.25, 2.5, 5, 10 };

        internal static bool EditStep(string command, string field, double current, out double value)
        {
            if (command == field + "+")
            {
                foreach (double preset in ElevationSteps)
                    if (preset > current) { value = preset; return true; }
                value = ElevationSteps[0];
                return true;
            }
            if (command == field + "-")
            {
                for (int i = ElevationSteps.Length - 1; i >= 0; --i)
                    if (ElevationSteps[i] < current) { value = ElevationSteps[i]; return true; }
                value = ElevationSteps[ElevationSteps.Length - 1];
                return true;
            }
            if (!Read(command, out var name, out value) || name != field || value < .001) return false;
            value = Math.Round(value, 3, MidpointRounding.AwayFromZero);
            return true;
        }
        internal const int MinTransition = 10, DefaultTransition = 26, MaxTransition = 45;
        internal const int MinSpiral = 10, DefaultSpiral = 39, MaxSpiral = 125;

        internal static bool Read(string command, out string name, out double value)
        {
            name = "";
            value = 0;
            if (command == null || !command.StartsWith("set-", StringComparison.Ordinal)) return false;
            int separator = command.IndexOf(':');
            if (separator <= 4) return false;
            name = command.Substring(4, separator - 4);
            string raw = command.Substring(separator + 1).Trim().Replace(',', '.').Replace('−', '-');
            return double.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value) && Math.Abs(value) <= float.MaxValue;
        }

        internal static double Step(double current, bool up, double interval)
        {
            // A derived grade of 2.13 moves to 2.5 or 2.0. A grade already on
            // the grid advances a whole step, even after binary round-off.
            double units = current / interval;
            double grid = Math.Round(units);
            if (Math.Abs(grid - units) < 1e-8) units = grid;
            return interval * (up ? Math.Floor(units) + 1 : Math.Ceiling(units) - 1);
        }

        internal static double StepReach(double current, bool up) =>
            current <= 0 ? (up ? 0 : DefaultReach) : Math.Max(MinReach, Step(current, up, ReachStep));

        internal static int Transition(double value) => Whole(value, MinTransition, MaxTransition);
        internal static int Spiral(double value) => Whole(value, MinSpiral, MaxSpiral);
        internal static int LaneChange(double value) => Whole(value, 1 - MaxLanes, MaxLanes - 1);

        // The settings panel and a session without saved preferences must
        // interpret typed values and off-grid button steps identically.
        internal static bool GeometryEdit(string command, double angle, int transition, int spiral,
            out string field, out double value)
        {
            if (!Read(command, out field, out value))
            {
                switch (command)
                {
                    case "angle+": case "angle-":
                        field = "angle"; value = Step(angle, command == "angle+", AngleStep); break;
                    case "transition+": case "transition-":
                        field = "transition"; value = Step(transition, command == "transition+", 1); break;
                    case "spiral+": case "spiral-":
                        field = "spiral"; value = Step(spiral, command == "spiral+", 5); break;
                    default: return false;
                }
            }
            switch (field)
            {
                case "angle": value = Math.Max(0, Math.Min(MaxAngle, value)); return true;
                case "transition": value = Transition(value); return true;
                case "spiral": value = Spiral(value); return true;
                default: return false;
            }
        }

        // Both carriageways have the same width. The pointer measures a
        // signed centre-to-centre distance, the panel an edge-to-edge gap.
        // Keep the last side on the centreline so projection noise cannot
        // flip the preview while the mouse is still.
        internal static (bool right, double gap) ParallelGap(double offset, double width, bool right, bool snap)
        {
            if (Math.Abs(offset) > .01) right = offset > 0;
            double gap = Math.Abs(offset) - width;
            double rounded = snap ? Math.Round(gap * 2) * .5 : Math.Round(gap, 2);
            return (right, Math.Max(-width, rounded));
        }

        internal static int Whole(double value, int low, int high) =>
            (int)Math.Max(low, Math.Min(high, Math.Round(value, MidpointRounding.AwayFromZero)));
    }
}
