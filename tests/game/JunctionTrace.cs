using System;

namespace Noodle.Mod
{
    // An exit takes the first branch immediately after A. A ramp merges
    // into B on its last edge. The AI may change lanes on any one edge.
    internal sealed class JunctionTrace
    {
        private readonly int first, target, edges, receiving, connector;
        private int previous, number, changingTo;
        internal int Arrival { get; private set; }
        internal float AtMetres { get; private set; }
        internal int Changes { get; private set; }
        internal bool Complete => previous == edges && Arrival == target;

        internal JunctionTrace(int first, int target, int edges, bool exit, int connectorLane = 0)
        {
            if (first < 1 || target < 1 || edges < 2) throw new ArgumentOutOfRangeException();
            this.first = first;
            this.target = target;
            this.edges = edges;
            receiving = exit ? 2 : edges;
            connector = connectorLane > 0 ? connectorLane : first;
        }

        // The simulation can start a lateral move on one section and
        // finish it after the node. Only a measured change between adjacent
        // lanes on the last section qualifies. The entry check still wins.
        internal void Changing(int edge, int from, int to, int count)
        {
            if (edge == previous && from == number && Math.Abs(from - to) == 1 &&
                to > 0 && to <= count) changingTo = to;
        }

        internal void Observe(int edge, int lane, int count, float distance)
        {
            if (edge < 1 || edge < previous || edge > previous + 1 || edge > edges)
                throw new InvalidOperationException($"Off route at edge {edge} after {previous}");
            if (lane < 1 || lane > count) throw new InvalidOperationException("Missing physical lane");
            if (edge == previous)
            {
                if (number != lane) ++Changes;
            }
            else
            {
                if (edge == 1 && lane != first)
                    throw new InvalidOperationException($"Started in lane {lane}, expected {first}");
                if (edge == receiving)
                {
                    if (lane != target)
                        throw new InvalidOperationException($"Entered lane {lane} at {distance:F1} m, expected {target}");
                    Arrival = lane;
                    AtMetres = distance;
                }
                else if (edge == 2 && lane != connector)
                    throw new InvalidOperationException($"Entered connector lane {lane}, expected {connector}");
                else if (edge > 2 && lane != number)
                {
                    if (lane != changingTo)
                        throw new InvalidOperationException($"Lane {number} continued into lane {lane}");
                    ++Changes;
                }
            }
            changingTo = 0;
            previous = edge;
            number = lane;
        }
    }
}
