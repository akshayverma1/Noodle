// Optional test after reloading a disposable Noodle route archive.
// This assembly has no reference to Noodle or its solver.
using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using Transform = Game.Objects.Transform;

namespace Noodle.Mod
{
    internal sealed class JunctionTraffic
    {
        private sealed class Drive
        {
            internal string Name;
            internal List<Entity> Chain;
            internal Entity Driver, Current;
            internal int Start, Target, Frames;
            internal JunctionTrace Trace;
            internal float3 Last;
            internal float Distance;
            internal bool Finished;
            internal int Previous = -2;
            internal TrafficTrail Trail;
            internal readonly List<(int step, Entity lane, float distance, Entity change)> Samples =
                new List<(int, Entity, float, Entity)>();
        }

        private readonly SystemBase system;
        private EntityManager Manager => system.EntityManager;
        private readonly List<Drive> drives = new List<Drive>();
        internal readonly RoadReview Review = new RoadReview();
        internal float3? RampCentre { get; private set; }
        internal JunctionTraffic(SystemBase system) { this.system = system; }

        private List<Entity> Lanes(Entity road, Entity sample = default, bool reverse = false)
            => TrafficTrail.Lanes(Manager, road, sample, reverse);

        // Recognize the archived scenarios by the route and lane counts.
        // Do not depend on the order of records, the camera or old entity IDs.
        internal void Consider(Entity first, Entity last, string pair, int twoWay, string scenario, List<Entity> corridor)
        {
            int start = Lanes(first).Count, end = Lanes(last).Count;
            string name;
            float Length(Entity entity)
            {
                var c = Manager.GetComponentData<Curve>(entity).m_Bezier;
                return math.distance(c.a.xz, c.d.xz);
            }
            bool ContinuesWith(Entity road, int count)
            {
                var edges = Manager.GetComponentData<Edge>(road);
                var connected = Manager.GetBuffer<ConnectedEdge>(edges.m_End, true);
                foreach (var port in connected)
                    if (port.m_Edge != road && Lanes(port.m_Edge).Count == count) return true;
                return false;
            }
            if (scenario.Length > 0)
            {
                // Each new ramp has its own route as well as separate
                // through checks. Drive the arm that enters or exits.
                if (scenario.EndsWith("-through", StringComparison.Ordinal) || scenario == "ring-seam") return;
                name = scenario;
                ++extra;
            }
            else if (pair.Length == 0)
            {
                // Verify both sides of each merge, including the reverse
                // carriageway of the two-way stem. A division has a different
                // length and the opposite stem orientation.
                var chain = RouteProbe.Chain(Manager, first, last);
                if (twoWay == 1 || twoWay == 2)
                {
                    bool inbound = twoWay == 2;
                    float stem = Length(inbound ? last : first);
                    if (math.abs(stem - 52) < .01f) name = "Parallel merge";
                    else if (math.abs(stem - 62) < .01f) name = "Angled merge";
                    else return;
                    name += inbound ? " in" : " out";
                }
                else if (twoWay == 0 && start == 2 && end == 2 && chain.Count == 15)
                {
                    var p = Manager.GetComponentData<Curve>(first).m_Bezier.a;
                    var q = Manager.GetComponentData<Curve>(last).m_Bezier.d;
                    if (math.abs(q.x - p.x - 320) > .01f) return;
                    name = math.abs(q.z - p.z) < .01f ? "Move together" : "Smoothed section";
                }
                else return;
                pair = "A1->B1";
            }
            else switch ($"{start}/{end} {pair}")
            {
                case "2/2 A1->B1" when math.abs(Length(first) - 83) < .01f && math.abs(Length(last) - 89) < .01f:
                    name = "Draw snapped"; break;
                // The default fork now has as many sections as some lane
                // drops. Distinguish the source and destination roads by
                // their surveyed spans, independent of node subdivision.
                case "3/1 A1->B1" when math.abs(Length(first) - 157) < .01f:
                case "3/1 A3->B1" when math.abs(Length(first) - 157) < .01f:
                    name = "Default exit"; break;
                case "3/3 A1->B3" when math.abs(Length(first) - 88) < .01f:
                case "3/3 A3->B1" when math.abs(Length(first) - 88) < .01f:
                    name = "Connecting ramp"; break;
                case "3/1 A1->B1" when math.abs(Length(first) - 92) < .01f:
                    name = "Connected lane end"; break;
                case "3/3 A1->B3" when ContinuesWith(first, 2): name = "Existing left exit"; break;
                case "3/3 A3->B1" when ContinuesWith(first, 2): name = "Existing right exit"; break;
                case "3/1 A1->B1" when math.abs(Length(first) - 100) < .01f && math.abs(Length(last) - 101) < .01f:
                    name = "Lane end to free road"; break;
                case "1/3 A1->B3": name = "Free road to lane start"; break;
                case "4/4 A1->B3": name = "Two ending lanes, outer"; break;
                case "4/4 A2->B4": name = "Two ending lanes, inner"; break;
                case "4/3 A1->B3" when ContinuesWith(first, 3): name = "Lane end to added lane"; break;
                case "1/5 A1->B5" when math.abs(Length(last) - 180) < .01f:
                    name = "Right on-ramp"; break;
                case "1/3 A1->B1" when math.abs(Length(last) - 80) < .01f:
                    name = "Left on-ramp"; break;
                case "1/1 A1->B1":
                    // These exercises have one long one-lane connector
                    // flanked by two one-lane straight approaches. Classify
                    // the layout using the actual directions after reload.
                    var a = Manager.GetComponentData<Curve>(first).m_Bezier;
                    var b = Manager.GetComponentData<Curve>(last).m_Bezier;
                    if (math.abs(Length(first) - 54) < .01f && math.abs(Length(last) - 86) < .01f)
                    {
                        name = "Loop straight entry"; break;
                    }
                    if (RouteProbe.Chain(Manager, first, last).Count < 25) return;
                    name = math.dot(a.d.xz - a.a.xz, b.d.xz - b.a.xz) < 0 ? "Loop over" : "Loop under";
                    break;
                case "3/4 A1->B4": name = "Right merge"; break;
                case "1/4 A1->B1": name = "Left merge"; break;
                case "4/5 A1->B4": name = "Two-lane merge, inner"; break;
                case "4/5 A2->B5": name = "Two-lane merge, outer"; break;
                case "5/1 A5->B1": name = "Right exit"; break;
                case "5/1 A1->B1": name = "Interior left exit"; break;
                case "5/2 A1->B1": name = "Two-lane exit, outer"; break;
                case "5/2 A2->B2": name = "Two-lane exit, inner"; break;
                default: return;
            }
            if (drives.Exists(x => x.Name == name)) throw new InvalidOperationException("Duplicate " + name);
            if (name == "Existing left exit")
                RampCentre = (Manager.GetComponentData<Curve>(first).m_Bezier.d +
                    Manager.GetComponentData<Curve>(last).m_Bezier.a) * .5f;
            if (name == "ramp-at-drop") Review.Drop = Manager.GetComponentData<Curve>(first).m_Bezier.d;
            if (name == "Right exit") Review.Exit = Manager.GetComponentData<Curve>(first).m_Bezier.d;
            if (name == "Loop straight entry")
            {
                float3 a = Manager.GetComponentData<Curve>(first).m_Bezier.d;
                a.z = Manager.GetComponentData<Curve>(last).m_Bezier.a.z;
                Review.Bridge = a;
            }
            var test = new Drive {
                Name = name, Start = pair[1] - '0', Target = pair[pair.Length - 1] - '0',
                Chain = corridor
            };
            bool exit = start == 5 || name == "Default exit" || scenario.Length > 0 && start > end;
            bool single = name.StartsWith("Existing ", StringComparison.Ordinal) || name == "Connecting ramp";
            test.Trace = new JunctionTrace(test.Start, test.Target, (test.Chain.Count + 1) / 2, exit, single ? 1 : test.Start);
            drives.Add(test);
        }

        private int extra;
        internal void Start()
        {
            bool crossingBatch = drives.Exists(x => x.Name.StartsWith("Loop", StringComparison.Ordinal));
            bool drawBatch = drives.Exists(x => x.Name == "Draw snapped" || x.Name == "Connected lane end");
            bool designs = drives.Exists(x => x.Name == "Loop straight entry" || x.Name == "Right on-ramp");
            int added = drives.FindAll(x => x.Name == "Default exit" || x.Name == "Connecting ramp").Count;
            int prior = drives.Count - added;
            string[] spirals = { "bend-cut-exit", "bend-cut-entry", "bend-node-exit", "bend-node-entry",
                "spiral-source", "spiral-copy" };
            int fitted = Array.FindAll(spirals, id => drives.Exists(d => d.Name == id)).Length;
            if (fitted != 0 && fitted != spirals.Length)
                throw new InvalidOperationException($"Incomplete tangent and spiral coverage ({fitted}/{spirals.Length}).");
            if ((designs ? drives.Count != 30 + extra || extra != 0 && extra != 10 + fitted || added != 2 :
                 crossingBatch ? prior != (drawBatch ? 19 : 17) : prior != 6 && prior != 8) ||
                !drives.Exists(x => x.Name == "Right merge") || !drives.Exists(x => x.Name == "Left merge"))
                throw new InvalidOperationException($"The archive lacks the expected merge and split examples ({drives.Count}).");
            for (int i = 0; i < drives.Count; ++i)
            {
                var d = drives[i];
                var path = new List<PathElement>();
                var first = d.Chain[0];
                var last = d.Chain[d.Chain.Count - 1];
                if (!PathProbe.Check(system.World, first, last, out var why, path, both: d.Name == "ring",
                    corridor: d.Chain) || path.Count < 3)
                    throw new InvalidOperationException("No driving route for " + d.Name + " " + why);
                bool reverse = Manager.GetComponentData<Edge>(first).m_End != d.Chain[1];
                var firstLane = Lanes(first, reverse: reverse)[d.Start - 1];
                var origin = Manager.GetComponentData<Curve>(firstLane).m_Bezier;
                d.Driver = TrafficCar.Spawn(system, path, last, origin, i, out d.Last);
                d.Trail = new TrafficTrail(d.Last);
                CheckMod.Log.Info($"{d.Name} started on A{d.Start}, checking B{d.Target}, {path.Count} elements");
            }
            system.World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 1;
        }

        private bool failed;
        internal bool Sample()
        {
            bool done = true;
            foreach (var drive in drives)
            {
                if (drive.Finished) continue;
                try { Track(drive); }
                catch (Exception ex)
                {
                    drive.Finished = failed = true;
                    CheckMod.Log.Warn(drive.Name + " driving check failed: " + ex);
                }
                done &= drive.Finished;
            }
            if (!done) return false;
            system.World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0;
            if (failed) throw new InvalidOperationException("A simulated car missed its expected path.");
            CheckMod.Log.Info($"PASS junction traffic for {drives.Count} cars on the reloaded map");
            return true;
        }

        private void Track(Drive d)
        {
            var em = Manager;
            if (!em.HasComponent<Game.Vehicles.CarCurrentLane>(d.Driver) || em.HasComponent<Deleted>(d.Driver))
                throw new InvalidOperationException($"Left the map after {d.Distance:F1} m");
            var current = em.GetComponentData<Game.Vehicles.CarCurrentLane>(d.Driver);
            var lane = current.m_Lane;
            float3 pt = em.GetComponentData<Transform>(d.Driver).m_Position;
            float delta = math.distance(pt, d.Last);
            if (!(delta < 25)) throw new InvalidOperationException($"Car jumped by {delta} m");
            d.Distance += delta;
            d.Last = pt;
            ++d.Frames;
            d.Trail.Record(em, d.Driver, lane, pt);
            if (!em.HasComponent<Owner>(lane)) return;
            var road = em.GetComponentData<Owner>(lane).m_Owner;
            if (!em.HasComponent<Edge>(road)) return;
            int step = d.Chain.IndexOf(road);
            if (step < 0 || step % 2 != 0) throw new InvalidOperationException("Left the expected road chain");
            if (lane != d.Current)
            {
                if (step == d.Previous + 4 && d.Previous >= 0)
                {
                    // Navigation advances in groups of simulation ticks. A
                    // short physical lane may be consumed with the following
                    // junction, with no intervening CurrentLane sample.
                    d.Samples.Add((step - 2, Entity.Null, d.Distance, Entity.Null));
                }
                d.Samples.Add((step, lane, d.Distance, Entity.Null));
                d.Current = lane;
                d.Previous = step;
            }
            var changing = current.m_ChangeLane;
            if (current.m_ChangeProgress > 0 && changing != Entity.Null &&
                em.HasComponent<Owner>(changing) && em.GetComponentData<Owner>(changing).m_Owner == road &&
                em.HasComponent<EdgeLane>(changing))
            {
                int i = d.Samples.Count - 1;
                var sample = d.Samples[i];
                d.Samples[i] = (step, lane, sample.distance, changing);
            }
            if (step == d.Chain.Count - 1) VerifyTrip(d);
        }

        private bool Reverse(Drive d, int step)
        {
            var ends = Manager.GetComponentData<Edge>(d.Chain[step]);
            return step == 0 ? ends.m_End != d.Chain[1] : ends.m_Start != d.Chain[step - 1];
        }

        private Entity MeasuredLane(Drive d, int step, out float at)
        {
            var found = d.Trail.MeasuredLane(Manager, d.Chain, step, Reverse(d, step), out at);
            CheckMod.Log.Info($"{d.Name} verified edge {step / 2 + 1} by vehicle position and navigation at {at:F1} m");
            return found;
        }

        private void VerifyTrip(Drive d)
        {
            if (d.Frames < 12 || d.Distance < 20) throw new InvalidOperationException("Trip too short");
            foreach (var sample in d.Samples)
            {
                int step = sample.step;
                int edge = step / 2 + 1;
                float at = sample.distance;
                Entity lane = sample.lane != Entity.Null ? sample.lane : MeasuredLane(d, step, out at);
                var lanes = Lanes(d.Chain[step], lane, Reverse(d, step));
                int n = lanes.IndexOf(lane) + 1;
                CheckMod.Log.Info($"{d.Name} edge {edge}, lane {n}/{lanes.Count}, {at:F1} m");
                d.Trace.Observe(edge, n, lanes.Count, at);
                if (sample.change == Entity.Null) continue;
                int target = lanes.IndexOf(sample.change) + 1;
                if (target <= 0) continue;
                CheckMod.Log.Info($"{d.Name} changing lane {n} to {target} on edge {edge}");
                d.Trace.Changing(edge, n, target, lanes.Count);
            }
            if (!d.Trace.Complete) throw new InvalidOperationException("Incomplete trip");
            CheckMod.Log.Info($"PASS {d.Name} car A{d.Start}->B{d.Trace.Arrival} at {d.Trace.AtMetres:F1} m, " +
                $"{(d.Previous / 2) + 1} edges in order, {d.Distance:F1} m, {d.Frames} frames, {d.Trace.Changes} lane changes");
            d.Finished = true;
        }
    }
}
