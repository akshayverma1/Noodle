using System;
using System.Collections.Generic;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Place existing nodes at the vertical profile's key stations.
    /// Keep storage order, both endpoints and the number of nodes unchanged.</summary>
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
            IEnumerable<double> suggested = null)
        {
            int last = source.Count - 1;
            double length = source[last];
            var stops = new List<double> { 0, length };
            bool Add(double at, double clearance)
            {
                if (!(at > 0 && at < length)) return false;
                int i = stops.BinarySearch(at);
                if (i >= 0) return false;
                i = ~i;
                if (Min(at - stops[i - 1], stops[i] - at) <= clearance) return false;
                stops.Insert(i, at);
                return true;
            }
            foreach (double at in required) Add(at, 1e-6);
            if (stops.Count > source.Count) return null;
            // Extra nodes at the ends of parabolas make the vertical shape
            // exact on straight sections. Do not crowd out a deck boundary.
            if (suggested != null)
                foreach (double at in suggested)
                {
                    if (stops.Count >= source.Count) break;
                    Add(at, length / last * .20);
                }

            var result = new double[source.Count];
            int previous = 0;
            for (int s = 1; s < stops.Count; ++s)
            {
                int limit = source.Count - (stops.Count - s);
                int target = previous + 1;
                while (target < limit && Abs(source[target + 1] - stops[s]) < Abs(source[target] - stops[s]))
                    ++target;
                double scale = (stops[s] - stops[s - 1]) / (source[target] - source[previous]);
                for (int j = previous + 1; j < target; ++j)
                    result[j] = stops[s - 1] + (source[j] - source[previous]) * scale;
                result[target] = stops[s];
                previous = target;
            }
            return result;
        }

        public static double[] Fit(IReadOnlyList<double> source, SlopeProfile profile,
            IEnumerable<double> corners = null, IReadOnlyList<int> fixedNodes = null)
        {
            var required = corners == null ? new List<double>() : new List<double>(corners);
            double At(double x) => profile.FromEnd ? profile.Length - x : x;
            required.Add(At(profile.LevelStart));
            required.Add(At(profile.LevelEnd));
            double e = profile.Ease;
            var optional = new List<double>();
            if (e > 0)
            {
                optional.Add(At(profile.LevelStart - e));
                optional.Add(At(e));
                if (profile.Shape == SlopeShape.Crest)
                {
                    optional.Add(profile.LevelEnd + e);
                    optional.Add(profile.Length - e);
                }
            }
            if (fixedNodes == null || fixedNodes.Count == 0) return Place(source, required, optional);

            // A junction or a change of road type belongs to a particular
            // node, not just a distance. Fit each side independently so a
            // spare node beyond the junction cannot be pulled through it.
            var result = new double[source.Count];
            int first = 0;
            for (int i = 0; i <= fixedNodes.Count; ++i)
            {
                int last = i == fixedNodes.Count ? source.Count - 1 : fixedNodes[i];
                if (last <= first || last >= source.Count) throw new ArgumentException(nameof(fixedNodes));
                double offset = source[first];
                var local = new double[last - first + 1];
                for (int j = first; j <= last; ++j) local[j - first] = source[j] - offset;
                // Easing samples are suggestions. A fixed junction can
                // already carry the grade without another node alongside.
                var suggestions = optional.ConvertAll(x => x - offset);
                suggestions.RemoveAll(x => first > 0 && x <= JunctionReach ||
                    last < source.Count - 1 && local[last - first] - x <= JunctionReach);
                var fitted = Place(local, required.ConvertAll(x => x - offset), suggestions);
                if (fitted == null) return null;
                for (int j = first + 1; j < last; ++j) result[j] = offset + fitted[j - first];
                result[last] = source[last];
                first = last;
            }
            return result;
        }
    }
}
