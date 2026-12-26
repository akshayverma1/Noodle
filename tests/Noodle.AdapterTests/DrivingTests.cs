using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Noodle.Mod;

namespace Noodle.AdapterTests
{
    internal static class DrivingTests
    {
        private static (int trips, int changes) Replay(string file, float exitAt, params string[] required)
        {
            int changes = 0;
            var trips = new HashSet<string>(StringComparer.Ordinal);
            string path = Path.Combine(AppContext.BaseDirectory, "Data", file);
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                var parts = line.Split('|');
                int start = int.Parse(parts[1]), target = int.Parse(parts[2]);
                bool exit = parts[3] == "exit";
                int edges = parts.Length == 7 ? int.Parse(parts[5]) : exit ? 3 : parts[0] == "Left merge" ? 6 : 7;
                int connector = parts.Length == 7 ? int.Parse(parts[6]) : 0;
                var trace = new JunctionTrace(start, target, edges, exit, connector);
                foreach (var row in parts[4].Split(','))
                {
                    var s = row.Trim().Split(' ');
                    if (s.Length != 4 && s.Length != 5) throw new InvalidDataException("Bad observation " + row);
                    int road = int.Parse(s[0]), lane = int.Parse(s[1]), count = int.Parse(s[2]);
                    trace.Observe(road, lane, count, float.Parse(s[3], CultureInfo.InvariantCulture));
                    // The fifth value is the game's observed target lane at
                    // this instant, including changes that cross a node.
                    if (s.Length == 5) trace.Changing(road, lane, int.Parse(s[4]), count);
                }
                if (!trace.Complete) throw new Exception("Incomplete driving sample " + parts[0]);
                if (parts[0] == "Two-lane exit, inner" && (trace.AtMetres != exitAt || trace.Changes != 1))
                    throw new Exception("Lane change after the exit was confused with a turn");
                changes += trace.Changes;
                if (!trips.Add(parts[0])) throw new InvalidDataException("Duplicate trip " + parts[0]);
            }
            foreach (string name in required)
                if (!trips.Contains(name)) throw new InvalidDataException("Missing trip " + name);
            return (trips.Count, changes);
        }

        internal static void Run()
        {
            Program.Check(Replay("DrivenLanes.txt", 112.3f) == (19, 1), "19 earlier driving samples");
            Program.Check(Replay("DrivenLanes-0.6.txt", 115.9f) == (30, 1),
                "30 reloaded trips including on-ramps, merges, edited curves and a straight-entry loop");
            Program.Check(Replay("DrivenLanes-0.7.txt", 115.9f) == (40, 1),
                "40 saved trips including lane gains, level ramp mouths, a sliding loop and a closed drawing");
            Program.Check(Replay("DrivenLanes-0.8.txt", 115.9f, "bend-cut-exit", "bend-cut-entry",
                "bend-node-exit", "bend-node-entry", "spiral-source", "spiral-copy") == (46, 1),
                "46 saved trips including four tangents, a fitted bend and its opposite-direction copy");
            bool Rejects(Action wrong)
            {
                try { wrong(); }
                catch (InvalidOperationException) { return true; }
                return false;
            }
            Program.Check(Rejects(() =>
            {
                var exit = new JunctionTrace(2, 2, 3, true);
                exit.Observe(1, 2, 5, 0);
                exit.Observe(2, 1, 2, 112);
                exit.Observe(2, 2, 2, 152);
                exit.Observe(3, 2, 2, 177);
            }), "Wrong first exit lane fails even when the car corrects it later");
            Program.Check(Rejects(() =>
            {
                var merge = new JunctionTrace(1, 4, 3, false);
                merge.Observe(1, 1, 3, 0);
                merge.Observe(2, 1, 1, 85);
                merge.Observe(3, 3, 4, 272);
            }), "Wrong merge into the prior outer lane fails");
            Program.Check(Rejects(() =>
            {
                var merge = new JunctionTrace(1, 4, 3, false);
                merge.Observe(1, 1, 3, 0);
                merge.Observe(3, 4, 4, 270);
            }), "Skipping an intervening road fails");
            Program.Check(Rejects(() =>
            {
                var turn = new JunctionTrace(3, 1, 4, false, 1);
                turn.Observe(1, 3, 3, 0);
                turn.Observe(2, 2, 2, 81);
            }), "A third-lane exit has to enter the selected connector lane");
            Program.Check(Rejects(() =>
            {
                var draw = new JunctionTrace(1, 1, 8, false, 1);
                for (int i = 1; i <= 7; ++i) draw.Observe(i, 1, 2, 40 * i);
                draw.Observe(8, 2, 2, 350);
            }), "A lane swap at the far snapped Draw end fails");
            Program.Check(Rejects(() =>
            {
                var loop = new JunctionTrace(1, 1, 26, false, 1);
                for (int i = 1; i < 7; ++i) loop.Observe(i, 1, 1, 31 * i);
                loop.Observe(22, 1, 1, 215);
            }), "A shortcut between the two loop decks fails");

            JunctionTrace AfterExit()
            {
                var trip = new JunctionTrace(2, 2, 5, true);
                trip.Observe(1, 2, 5, 0);
                trip.Observe(2, 2, 2, 115.8f);
                trip.Observe(3, 2, 2, 128.8f);
                return trip;
            }
            var crossing = AfterExit();
            crossing.Changing(3, 2, 1, 2);
            crossing.Observe(4, 1, 2, 151.5f);
            crossing.Observe(5, 1, 2, 178.2f);
            Program.Check(crossing.Complete && crossing.Changes == 1 && crossing.Arrival == 2,
                "A measured lane change can finish across the next node after a correct exit");
            Program.Check(Rejects(() => AfterExit().Observe(4, 1, 2, 151.5f)),
                "A lateral jump with no observed lane change still fails");
            Program.Check(Rejects(() =>
            {
                var exit = new JunctionTrace(2, 2, 3, true);
                exit.Observe(1, 2, 5, 0);
                exit.Changing(1, 2, 1, 5);
                exit.Observe(2, 1, 2, 112);
            }), "Lane change evidence never excuses a wrong initial exit");
            Program.Check(Rejects(() =>
            {
                var trip = AfterExit();
                trip.Changing(3, 2, 1, 2);
                trip.Observe(4, 2, 2, 151.5f);
                trip.Observe(5, 1, 2, 178.2f);
            }), "An earlier lane change cannot excuse a later lane jump");
        }
    }
}
