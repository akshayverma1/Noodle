using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Place nodes along the surveyed route, preserving junctions and section order.</summary>
    public static class SlopeStations
    {
        // One zoning cell is a preference for automatic placement only.
        internal const double JunctionReach = 8;

        internal static double AlignLevel(double start, double deck, double length, bool reverse,
            IReadOnlyList<double> junctions)
        {
            double best = start, nearest = JunctionReach;
            void Consider(double candidate)
            {
                double delta = Abs(candidate - start);
                if (delta > nearest || candidate <= 0 || candidate + deck >= length) return;
                nearest = delta;
                best = candidate;
            }
            foreach (double station in junctions)
            {
                double at = reverse ? length - station : station;
                Consider(at);
                if (deck > 0) Consider(at - deck);
            }
            return best;
        }

        public static double[] Place(IReadOnlyList<double> source, IEnumerable<double> required,
            IEnumerable<double> suggested = null) => Place(source, required, suggested, false);

        private static double[] Place(IReadOnlyList<double> source, IEnumerable<double> required,
            IEnumerable<double> suggested, bool insert)
        {
            int last = source.Count - 1;
            double length = source[last];
            var stops = new List<double> { 0, length };
            // Reserve enough sections for each gap. An optional easing point
            // must not force Parallel to split an overlong section later.
            int Pieces(double gap) => (int)Ceiling(gap / NativeFit.MaxLength);
            int needed = Pieces(length);
            void Add(double at, double clearance, bool optional = false)
            {
                if (!(at > 0 && at < length)) return;
                int i = stops.BinarySearch(at);
                if (i >= 0) return;
                i = ~i;
                double left = at - stops[i - 1], right = stops[i] - at;
                if (Min(left, right) <= clearance) return;
                int total = needed + Pieces(left) + Pieces(right) - Pieces(stops[i] - stops[i - 1]);
                if (optional && total > last && total > needed) return;
                needed = total;
                stops.Insert(i, at);
            }
            foreach (double at in required) Add(at, 1e-6);
            if (stops.Count > source.Count) return insert ? stops.ToArray() : null;
            // Extra nodes at the ends of parabolas make the vertical shape
            // exact on straight sections. Do not crowd out a deck boundary.
            if (suggested != null)
                foreach (double at in suggested)
                {
                    if (stops.Count >= source.Count) break;
                    Add(at, length / last * .20, optional: true);
                }

            var result = new double[source.Count];
            int previous = 0;
            bool fits = needed <= last;
            for (int s = 1; s < stops.Count; ++s)
            {
                double gap = stops[s] - stops[s - 1];
                int pieces = fits ? Pieces(gap) : 1;
                needed -= pieces;
                int limit = fits ? last - needed : source.Count - (stops.Count - s);
                int target = previous + pieces;
                while (target < limit && Abs(source[target + 1] - stops[s]) < Abs(source[target] - stops[s]))
                    ++target;
                double scale = gap / (source[target] - source[previous]);
                bool even = false;
                for (int j = previous + 1; fits && j <= target; ++j)
                    if ((source[j] - source[j - 1]) * scale > NativeFit.MaxLength) { even = true; break; }
                for (int j = previous + 1; j < target; ++j)
                    result[j] = stops[s - 1] + (even ? gap * (j - previous) / (target - previous) :
                        (source[j] - source[previous]) * scale);
                result[target] = stops[s];
                previous = target;
            }
            return result;
        }

        public static (double Start, double End) SnapLevel(IReadOnlyList<double> source, double start, double end)
        {
            int last = source.Count - 2;
            if (last < 1) throw new ArgumentException("No node between the ends.");
            int Nearest(double d, int from, int to)
            {
                int best = from;
                for (int i = from + 1; i <= to; ++i)
                    if (Abs(d - source[i]) < Abs(d - source[best])) best = i;
                return best;
            }
            // Keep both handles distinct when a level run can fit.
            bool deck = end > start && last > 1;
            int a = Nearest(start, 1, deck ? last - 1 : last);
            int b = deck ? Nearest(end, a + 1, last) : a;
            return (source[a], source[b]);
        }

        public static double[] Fit(IReadOnlyList<double> source, SlopeProfile profile,
            IEnumerable<double> corners = null, IReadOnlyList<int> fixedNodes = null) =>
            Layout(source, profile, corners, fixedNodes, false, out _);

        // The returned indices identify the original nodes even when one
        // side of a junction needs more nodes than it started with.
        public static double[] Change(IReadOnlyList<double> source, SlopeProfile profile,
            IReadOnlyList<int> fixedNodes, out int[] indices, IEnumerable<double> extra = null) =>
            Layout(source, profile, extra, fixedNodes, true, out indices);

        public static IEnumerable<double> EasingPoints(SlopeProfile profile) => profile.EasingPoints();

        private static double[] Layout(IReadOnlyList<double> source, SlopeProfile profile,
            IEnumerable<double> corners, IReadOnlyList<int> fixedNodes, bool insert, out int[] indices)
        {
            var required = corners == null ? new List<double>() : new List<double>(corners);
            double At(double x) => profile.FromEnd ? profile.Length - x : x;
            required.Add(At(profile.LevelStart));
            required.Add(At(profile.LevelEnd));
            var optional = new List<double>(EasingPoints(profile));
            indices = null;
            if (!insert && (fixedNodes == null || fixedNodes.Count == 0)) return Place(source, required, optional);

            // A junction or a change of road type belongs to a particular
            // node, not just a distance. Fit each side independently so a
            // spare node beyond the junction cannot be pulled through it.
            var result = new List<double>(source.Count) { 0 };
            indices = new int[source.Count];
            int count = fixedNodes?.Count ?? 0;
            int first = 0;
            for (int i = 0; i <= count; ++i)
            {
                int last = i == count ? source.Count - 1 : fixedNodes[i];
                if (last <= first || last >= source.Count) throw new ArgumentException(nameof(fixedNodes));
                double offset = source[first];
                var local = new double[last - first + 1];
                for (int j = first; j <= last; ++j) local[j - first] = source[j] - offset;
                // Easing samples are suggestions. A fixed junction can
                // already carry the grade without another node alongside.
                var suggestions = optional.ConvertAll(x => x - offset);
                suggestions.RemoveAll(x => first > 0 && x <= JunctionReach ||
                    last < source.Count - 1 && local[last - first] - x <= JunctionReach);
                var fitted = Place(local, required.ConvertAll(x => x - offset), suggestions, insert);
                if (fitted == null) return null;
                // Assign old nodes to the nearest stops in order. Unclaimed
                // stops split the corresponding sections in the original run.
                int next = 1;
                for (int j = first + 1; j < last; ++j)
                {
                    int limit = fitted.Length - 1 - (last - j);
                    while (next < limit && Abs(fitted[next + 1] - local[j-first]) < Abs(fitted[next] - local[j-first]))
                        ++next;
                    indices[j] = result.Count - 1 + next++;
                }
                for (int j = 1; j < fitted.Length - 1; ++j) result.Add(offset + fitted[j]);
                indices[last] = result.Count;
                result.Add(source[last]);
                first = last;
            }
            return result.ToArray();
        }
    }
}
