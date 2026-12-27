using System;
using System.Collections.Generic;
using Unity.Entities;

namespace Noodle.Mod
{
    // A single shortest-path tree serves both the grey targets and the
    // hovered route. Length is in metres so subdividing a street doesn't
    // make the other side of a block preferable.
    internal sealed class SectionSearch
    {
        internal readonly struct Step
        {
            internal readonly Entity Parent, Edge;
            internal readonly double Distance;
            internal readonly int Depth;
            internal Step(Entity parent, Entity edge, double metres, int depth)
            { Parent = parent; Edge = edge; Distance = metres; Depth = depth; }
        }

        private readonly Dictionary<Entity, Step> paths = new Dictionary<Entity, Step>();
        private readonly SortedSet<(double cost, int id, Entity node)> open =
            new SortedSet<(double, int, Entity)>(Comparer<(double cost, int id, Entity node)>.Create((a, b) =>
                a.cost != b.cost ? a.cost.CompareTo(b.cost) : a.id.CompareTo(b.id)));
        internal IEnumerable<KeyValuePair<Entity, Step>> Paths => paths;

        internal SectionSearch(Entity start)
        {
            paths.Add(start, default);
            open.Add((0, start.Index, start));
        }

        internal bool TryGet(Entity node, out Step step) => paths.TryGetValue(node, out step);

        internal bool Next(out Entity node)
        {
            if (open.Count == 0) { node = Entity.Null; return false; }
            var entry = open.Min;
            open.Remove(entry);
            node = entry.node;
            return true;
        }

        internal void Visit(Entity parent, Entity edge, Entity node, double length)
        {
            if (node == Entity.Null || !(length > 0) || double.IsInfinity(length)) return;
            var previous = paths[parent];
            double metres = previous.Distance + length;
            if (paths.TryGetValue(node, out var old))
            {
                if (old.Distance <= metres) return;
                open.Remove((old.Distance, node.Index, node));
            }
            paths[node] = new Step(parent, edge, metres, previous.Depth + 1);
            open.Add((metres, node.Index, node));
        }
    }
}
