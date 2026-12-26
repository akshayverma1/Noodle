using System;
using System.Globalization;

namespace Noodle.Mod
{
    // The panel, the map handles and the test adapter share one input format.
    internal static class DesignValue
    {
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

        // Both carriageways have the same width. The pointer measures a
        // signed centre-to-centre distance, the panel an edge-to-edge gap.
        // Keep the last side on the centreline so projection noise cannot
        // flip the preview while the mouse is still.
        internal static (bool right, double gap) ParallelGap(double offset, double width, bool right, bool snap)
        {
            if (Math.Abs(offset) > .01) right = offset > 0;
            double gap = Math.Max(0, Math.Abs(offset) - width);
            return (right, snap ? Math.Round(gap * 2) * .5 : Math.Round(gap, 2));
        }

        internal static int Whole(double value, int low, int high) =>
            (int)Math.Max(low, Math.Min(high, Math.Round(value, MidpointRounding.AwayFromZero)));
    }
}
