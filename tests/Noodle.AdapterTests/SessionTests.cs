using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Noodle.Core;
using Noodle.Mod;
using Unity.Entities;
using Unity.Mathematics;
using Piece = Noodle.Mod.HighwayLanes.Piece;
using GeometryFlags = Game.Net.GeometryFlags;
using General = Game.Prefabs.CompositionFlags.General;
using static Noodle.AdapterTests.Program;

namespace Noodle.AdapterTests
{
    internal static class SessionTests
    {
        // Mock only the installed game's directed lane cubics, in Unity coordinates.
        // The 4.1 m spacing belongs to the two fixtures and is absent from the adapter.
        private static HighwayLanes Highway(int id, float x, float z, float3 hit, bool reverse = false)
        {
            var entity = new Entity { Index = id, Version = 1 };
            var pieces = new Piece[3];
            for (int i = 0; i < pieces.Length; ++i)
            {
                var a = new float3(x, 0, z + (1 - i) * 4.1f);
                var d = a + new float3(350, 0, 0);
                var curve = new Bezier4x3(a, math.lerp(a, d, 1f / 3), math.lerp(a, d, 2f / 3), d);
                pieces[i] = reverse ? new Piece(MathUtils.Invert(curve), new float2(1, 0))
                                    : new Piece(curve, new float2(0, 1));
            }
            if (!HighwayLanes.TryFromCurves(entity, hit, true, true, pieces, out var road, out string error))
                throw new InvalidOperationException(error);
            return road;
        }

        // From the 38,000-case sweep. The natural crossing of the
        // straight tangents is very near one of the two chosen points.
        // Curved approaches cannot slide. Fixed must never move either pick.
        private static void CheckProjection(ConnectPath loop)
        {
            var stations = new double[loop.Points.Count];
            for (int i = 1; i < stations.Length; ++i)
            {
                var p = loop.Points[i - 1];
                var q = loop.Points[i];
                stations[i] = stations[i - 1] + math.length(new double2(p.X - q.X, p.Y - q.Y));
            }
            var over = loop.At(loop.Crossing.Second);
            double OnDeck(double station) => MeasureRoad.Project(loop.Points, stations, over.X, over.Y, station - .22);
            Check(Math.Abs(OnDeck(loop.Crossing.First) - loop.Crossing.First) < .0001 &&
                  Math.Abs(OnDeck(loop.Crossing.Second) - loop.Crossing.Second) < .0001,
                  "Plan projection follows each deck separately at exactly coincident XY");
            float3 Point(NativePoint p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
            var cubics = new System.Collections.Generic.List<Bezier4x3>();
            Check(NativeFit.TryFit(loop, out var fit, 3), "Fit the measured grade-limited crossing");
            foreach (var part in fit.Segments)
                cubics.Add(new Bezier4x3(Point(part.A), Point(part.B), Point(part.C), Point(part.D)));
            MeasureRoad.Measure(loop, cubics);
            var damaged = cubics[0];
            damaged.b.y += .3f;
            cubics[0] = damaged;
            bool failed = false;
            try { MeasureRoad.Measure(loop, cubics); }
            catch (InvalidOperationException ex) { failed = ex.Message.Contains("Centreline outside tolerance"); }
            Check(failed, "Continuous projection still detects real height errors");
        }

        private static void NearbyLoops(HighwayLanes a, HighwayLanes b)
        {
            int[] ids = { 275, 2162, 3901, 8162, 8264, 9880, 11329, 12258, 13024,
                          19867, 23127, 23839, 28398, 28546, 28919, 29351, 35636, 37123 };
            var layouts = Noodle.Testing.LoopLayouts.Generate(38000);
            double largest = 0;
            int fixedFits = 0;
            foreach (int id in ids)
            foreach (string level in new[] { "8.75", "12" })
            {
                var (p, q, half, eased, over, ratio) = layouts[id];
                var s = new ConnectSession(fitAtContacts: true);
                s.Pick(a);
                s.Pick(b);
                s.Edit("loop");
                s.Edit(eased ? "g3" : "g2");
                s.Edit(over ? "over" : "under");
                s.Edit("set-spiral:" + (int)Math.Round(100 * ratio));
                s.Edit("set-clearance:" + level);
                double roomA = p.Curvature == 0 ? 60 : 0;
                double roomB = q.Curvature == 0 ? 60 : 0;
                bool Place()
                {
                    ConnectPath chosen = null;
                    bool Accept(ConnectPath path)
                    {
                        if (!NativeFit.TryFit(path, out _, 3) && !NativeFit.TryTightLoop(path, out _)) return false;
                        chosen = path;
                        return true;
                    }
                    s.FitLoop(p, q, roomA, roomB, halfWidth: half, accept: Accept);
                    if (s.A != a || s.B != b || s.ShiftA > roomA || s.ShiftB > roomB ||
                        s.ShiftA < 0 || s.ShiftB < 0 || !s.Slide && (s.ShiftA != 0 || s.ShiftB != 0))
                        throw new InvalidOperationException($"Loop {id} lost a pick or exceeded its available straight.");
                    return chosen?.Crossing != null && ReferenceEquals(chosen, s.Path) &&
                        Near(chosen.Crossing.SecondLevel - chosen.Crossing.FirstLevel, (over ? 1 : -1) * s.Clearance);
                }
                if (Place()) ++fixedFits;
                s.Edit("slide");
                if (!Place()) throw new InvalidOperationException($"No sliding fit for layout {id} at {level} m.");
                largest = Math.Max(largest, Math.Max(s.ShiftA, s.ShiftB));
                double shiftA = s.ShiftA, shiftB = s.ShiftB;
                s.Edit("set-radius:0");
                if (!Place() || s.Radius != s.MinimumRadius || s.ShiftA != shiftA || s.ShiftB != shiftB)
                    throw new InvalidOperationException($"Resizing moved a join or lost layout {id} at {level} m.");
            }
            Check(largest > 0, $"{ids.Length * 2} close loops fit with slide and at the radius stop, " +
                $"{fixedFits} also fit with fixed ends, largest shift {largest:F2} m");
        }

        private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-5;

        private static bool Matches(LanePose a, LanePose b) =>
            Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Z, b.Z)
            && Near(a.Tx, b.Tx) && Near(a.Ty, b.Ty) && Near(a.Curvature, b.Curvature);

        private static bool Joins(ConnectSession s)
        {
            if (s.Path == null || s.Error.Length != 0) return false;
            var pieces = s.Path.Pieces;
            for (int i = 1; i < pieces.Count; ++i)
                if (!Near(pieces[i - 1].End, pieces[i].Start)) return false;
            return Matches(s.Path.At(0), s.A.Pose(s.LaneA))
                && Matches(s.Path.At(s.Path.Length), s.B.Pose(s.LaneB));
        }

        private static void CheckFavourites()
        {
            var catalog = new HighwayCatalog();
            var entries = (List<HighwayCatalog.Entry>)catalog.Entries;
            var ramp = new HighwayCatalog.Entry { Index = 1, Highway = true, Lanes = 1, PrefabName = "ramp" };
            var rail = new HighwayCatalog.Entry { Index = 2, Track = Game.Net.TrackTypes.Train, Back = 1,
                PrefabName = "single", Offsets = new[] { 0f } };
            var custom = new HighwayCatalog.Entry { Index = 3, Custom = true, PrefabName = "city|road#1" };
            entries.AddRange(new[] { ramp, rail, custom });
            var initial = catalog.Favourites(null);
            Check(!initial[0] && initial[1] && initial[2] && !initial[3], "Stock ramp and single two-way track are favourites");
            string saved = catalog.ToggleFavourite(catalog.ToggleFavourite("", 1), 3);
            entries.Reverse();
            ramp.Index = 3;
            custom.Index = 1;
            custom.Name = "A translated name";
            var reloaded = catalog.Favourites(saved);
            Check(reloaded[1] && reloaded[2] && !reloaded[3], "Starring and unstarring survive a catalogue rebuild");
            Check(catalog.ToggleFavourite(catalog.ToggleFavourite(saved, 3), 1) == "",
                "Restoring defaults removes both overrides");
        }

        private static void CheckBalance()
        {
            CheckFavourites();
            var a = Highway(1, -350, 0, new float3(-120, 0, 4));
            var b = Highway(2, 200, 80, new float3(300, 0, 76));
            var end = Highway(2, 200, 80, new float3(200, 0, 76));
            var clearance = new ConnectSession();
            clearance.Edit("loop");
            clearance.MatchDeck(4, 7);
            Check(Near(clearance.MinClearance, .01) && Near(clearance.Clearance, 8.75),
                "Stock highway uses first 1.25 m grid level that yields a bridge");
            clearance.MatchDeck(5, 7);
            Check(Near(clearance.Clearance, 10), "Custom bridge suggestion follows its road definition");
            clearance.MatchDeck(3, 7.1);
            Check(Near(clearance.Clearance, 7.5), "Use the envelope to suggest a low-profile deck");
            clearance.Edit("set-clearance:11.25");
            clearance.MatchDeck(4, 7);
            Check(Near(clearance.Clearance, 11.25), "Manual clearance survives a road change");
            var s = new ConnectSession();
            Check(!s.CanBalance(1), "Balance needs a starting road");
            s.Pick(a);
            s.Pick(b);
            Check(!s.CanBalance(0) && s.CanBalance(1) && s.CanBalance(2) && s.CanBalance(3) && !s.CanBalance(30),
                "Balance widens each end within the lane limit");
            Check(a.Along && b.Along && !end.Along && s.ChangeA == 0 && s.ChangeB == 0,
                "Wait for both road variants before changing the lane count");
            s.SuggestBalance(1, true, true);
            Check(s.AutomaticBalance && s.ChangeA == 1 && s.ChangeB == 1, "Balance both ends by default");
            s.SuggestBalance(1, true, false);
            Check(s.ChangeA == 1 && s.ChangeB == 0, "An unavailable receiving road keeps its existing lanes");
            s.Balance(0);
            s.SuggestBalance(1, true, true);
            Check(s.ChangeA == 0 && s.ChangeB == 0, "Respect Keep after a later change to the connector");
            s.Balance(1);
            Check(s.ChangeA == 1 && s.ChangeB == 1 && s.BalanceCount == 1, "Single-lane balance");
            s.Edit("set-afterA:4");
            s.Edit("set-afterB:5");
            s.Balance(1);
            Check(s.AfterA == 4 && s.AfterB == 5, "Keep compatible through road choices");
            s.Balance(2);
            Check(s.ChangeA == 2 && s.ChangeB == 2 && s.AfterA == 0 && s.AfterB == 0,
                "Changing connector width updates both lane groups");
            Check(s.StepBack() && s.ChangeA == 2 && s.ChangeB == 0 && s.BalanceCount == 2,
                "Undoing B keeps the exit choice");
            Check(s.CanBalance(2), "Balance at A remains valid while reselecting B");
            var candidate = s.Candidate(b);
            Check(candidate.ChangeB == 2 && s.ChangeB == 0, "Hover balances only the proposed merge");
            s.Pick(end);
            Check(s.ChangeB == 0 && s.ChangeA == 2, "A free end has no downstream road to change");
            s.Reposition(b, false);
            Check(s.ChangeB == 2 && s.ChangeA == 2, "Dragging back onto B restores its lane gain");
            s.Edit("set-changeB:0");
            Check(s.BalanceCount == 0 && s.ChangeB == 0 && s.ChangeA == 2, "Keep at B leaves A alone");
            s.Edit("set-changeA:1");
            s.Edit("set-changeB:-1");
            Check(s.ChangeA == 1 && s.ChangeB == -1 && s.BalanceCount == 0, "Independent lane choices");
            s.ResizeLaneChanges(2);
            Check(s.ChangeA == 2 && s.ChangeB == -2 && HighwayLanes.ChangeApproach(true, s.ChangeA) &&
                HighwayLanes.ChangeApproach(false, s.ChangeB), "Add before A and remove before B use both lanes");
            s.Edit("set-changeA:0");
            s.Edit("set-changeA:-2");
            s.Edit("set-changeB:2");
            Check(!HighwayLanes.ChangeApproach(true, s.ChangeA) && !HighwayLanes.ChangeApproach(false, s.ChangeB) &&
                s.ChangeA == -2 && s.ChangeB == 2, "Manual remove after A and add after B remain available");
            s.Balance(2);
            s.Balance(0);
            Check(s.ChangeA == 0 && s.ChangeB == 0 && s.BalanceCount == 0, "Balance off restores both roads");
            s.Balance(1);
            s.Balance(3);
            Check(s.ChangeA == 3 && s.ChangeB == 3 && s.BalanceCount == 3, "A three-lane exit preserves the through lanes");
            s.Balance(30);
            Check(s.ChangeA == 0 && s.ChangeB == 0 && s.BalanceCount == 0, "Do not exceed the lane limit");
            s.Balance(1);
            s.Edit("set-transition:41");
            s.Edit("set-spiral:80");
            s.Edit("defaults");
            Check(s.ChangeA == 0 && s.ChangeB == 0 && s.BalanceCount == 0 && s.Transition == 26 && s.Spiral == 39,
                "Reset clears automatic lane changes and restores transition defaults");
            Console.WriteLine("Lane balance, manual overrides, road changes, Back and end drags passed.");
        }

        private static void CheckTrafficSide()
        {
            foreach (bool authoredLeft in new[] { false, true })
            foreach (bool cityLeft in new[] { false, true })
            foreach (bool mirror in new[] { false, true })
            foreach (bool flip in new[] { false, true })
            {
                GeometryFlags flags = authoredLeft ? GeometryFlags.IsLefthanded : 0;
                if (mirror) flags |= GeometryFlags.InvertCompositionHandedness;
                if (flip) flags |= GeometryFlags.FlipCompositionHandedness;
                var actual = HighwaySection.TrafficSide(flags, cityLeft).m_General;
                if (((actual & General.Invert) != 0) != (mirror && authoredLeft != cityLeft) ||
                    ((actual & General.Flip) != 0) != (flip && authoredLeft != cityLeft))
                    throw new Exception("Wrong composition for city traffic side and authored prefab");
            }
            Check(true, "16 road composition cases for either traffic side, mirrored pieces and flipped lanes");
        }

        private sealed class LaneSection
        {
            public bool Invert { get; set; }
            public string GroupPrefabName { get; set; }
            public string SectionPrefabName { get; set; }
            public Dictionary<string, string> GroupOptions { get; set; } = new Dictionary<string, string>();
        }

        private static void CheckRoadBuilder()
        {
            LaneSection Lane(bool reverse) => new LaneSection { SectionPrefabName = "drive", Invert = reverse };
            bool Driving(object section) => ((LaneSection)section).SectionPrefabName == "drive";
            var median = new LaneSection();
            var shoulder = new LaneSection();
            var road = new List<LaneSection> { shoulder, Lane(true), Lane(true), median, Lane(false), Lane(false), shoulder };
            road[4].GroupOptions["width"] = "4m";
            Check(RoadBuilderLayout.Resize(road, Driving, 2, 2, 4) && road.Count == 9 &&
                road[3] == median && road[8] == shoulder && road[5].GroupOptions["width"] == "4m" &&
                road[4] != road[5] && road[4].GroupOptions != road[5].GroupOptions,
                "Road Builder 2+2 to 4+2 copies independent driving lanes and preserves median and shoulders");
            Check(RoadBuilderLayout.Resize(road, Driving, 2, 4, 1) && road.Count == 8 &&
                road[1].Invert && road[2] == median && road[7] == shoulder,
                "Reverse-side removal preserves all four opposing lanes");
            Check(!RoadBuilderLayout.Resize(road, Driving, 2, 2, 3) && road.Count == 8,
                "Unrecognized source layout stays intact");

            LaneSection Car(bool reverse, string option = "") => new LaneSection
            {
                GroupPrefabName = "RoadBuilder.LaneGroups.CarGroupPrefab", Invert = reverse,
                GroupOptions = { ["Lane Width"] = "4m", ["Transport Option"] = option }
            };
            var left = Car(true, "Transport");
            var right = Car(false, "Transport");
            shoulder.GroupPrefabName = "RoadBuilder.LaneGroups.ShoulderGroupPrefab";
            var highway = new List<LaneSection> { shoulder, left, Car(true), median, Car(false), right, shoulder };
            Check(RoadBuilderLayout.Resize(highway, Driving, 2, 2, 4) && highway.Count == 9 &&
                highway[1] == left && highway[3] == median && highway[7] == right && highway[8] == shoulder &&
                highway[5].GroupOptions["Transport Option"] == "" && highway[6].GroupOptions["Lane Width"] == "4m",
                "Road Builder grouped highway creates 4+2 without counting transport options as extra lanes");
            Check(RoadBuilderLayout.Resize(highway, Driving, 2, 4, 3) && highway[1] == left &&
                highway[2].Invert && highway[3].Invert && highway[3].GroupOptions["Transport Option"] == "" &&
                highway[4] == median && highway[8] == right,
                "Changing the reverse side duplicates an inner lane and keeps the outer lane");
            Check(RoadBuilderLayout.Resize(highway, Driving, 4, 3, 1) && highway[4] == median &&
                highway[5] == right && highway[6] == shoulder, "Narrowing keeps the transport option at the shoulder");
            var custom = new HighwayCatalog.Entry { Lanes = 4, Back = 2, Custom = true, RoadBuilder = true };
            Check(HighwayCatalog.AutomaticVariant(new[] { custom }, new HighwayCatalog.Entry(), 4, 2) == custom,
                "Reuse registered Road Builder streets");
            var host = new HighwayCatalog.Entry { Lanes = 2, Back = 2, Highway = true };
            custom.Highway = true;
            var opposite = HighwayCatalog.AutomaticVariant(new[] { custom }, host, 2, 4);
            Check(HighwayCatalog.AutomaticVariant(new[] { custom }, host, 4, 2) == custom &&
                opposite?.Reverse == true && opposite.Lanes == 2 && opposite.Back == 4,
                "Reuse one Road Builder 4+2 highway in either direction");
            Check(RoadBuilderLayout.Discarded(new { Deleted = true }) &&
                !RoadBuilderLayout.Discarded(new { Deleted = false }) && !RoadBuilderLayout.Discarded(new object()),
                "A discarded Road Builder prefab is no longer an available layout");
            var oneWay = new List<LaneSection> { shoulder, Car(false), Car(false), Car(false), right, shoulder };
            var sameDirection = new List<LaneSection>(oneWay);
            Check(RoadBuilderLayout.Resize(sameDirection, Driving, 4, 0, 8) && sameDirection.Count == 10 &&
                sameDirection[0] == shoulder && sameDirection[8] == right && sameDirection[9] == shoulder &&
                sameDirection.GetRange(1, 8).TrueForAll(l => !l.Invert),
                "Merge two four-lane one-way highways into eight lanes in the same direction");
            Check(RoadBuilderLayout.Resize(oneWay, Driving, 4, 4, 4, addReturn: true) && oneWay.Count == 10 &&
                oneWay.GetRange(1, 4).TrueForAll(l => l.Invert) && oneWay.GetRange(5, 4).TrueForAll(l => !l.Invert) &&
                oneWay[1].GroupOptions["Transport Option"] == "Transport" && oneWay[1].GroupOptions != right.GroupOptions &&
                oneWay[8] == right && oneWay[0] == shoulder && oneWay[9] == shoulder,
                "Merge opposing four-lane highways into 4+4 with mirrored outside lanes and one pair of shoulders");
            var inverse = new List<LaneSection> { shoulder, left, Car(true), Car(true), Car(true), shoulder };
            Check(RoadBuilderLayout.Resize(inverse, Driving, 4, 2, 4, addReturn: true) && inverse.Count == 8 &&
                inverse[1] == left && inverse[4].Invert && !inverse[5].Invert && !inverse[6].Invert &&
                inverse[5].GroupOptions["Transport Option"] == "" && inverse[6].GroupOptions["Transport Option"] == "Transport",
                "Merge a reverse-authored one-way source into 4+2");
        }

        private static void CheckStreetVariants()
        {
            HighwayCatalog.Entry Model(string id, int forward, int back, float width) =>
                new HighwayCatalog.Entry { Lanes = forward, Back = back, Width = width,
                    RegularStreet = HighwayCatalog.IsRegularStreet(id), Name = "Translated title" };
            var main = Model("Small Road", 1, 1, 16);
            var parking = Model("Small Road Oneway - Single Sided Parking Angled", 1, 0, 16);
            var gate = Model("HarborGateRoad02", 2, 1, 24);
            var one = Model("Small Road Oneway - 1 lane", 1, 0, 16);
            var regular = Model("Small Road Asymmetric", 2, 1, 16);
            var options = new[] { gate, parking, Model("Alley Oneway", 1, 0, 8), one, regular };
            Check(HighwayCatalog.AutomaticVariant(options, main, 2, 1) == regular &&
                HighwayCatalog.AutomaticVariant(options, main, 1, 0) == one,
                "Regular street and ramp beat the gate and parking road");
            Check(HighwayCatalog.AutomaticVariant(new[] { gate, one, parking }, main, 2, 1) == null,
                "Without a regular asymmetric road the lane balancer must keep the two-lane road");
            Check(!HighwayCatalog.IsRegularStreet("QuayMedium01") && !HighwayCatalog.IsRegularStreet("Pedestrian Street") &&
                HighwayCatalog.IsRegularStreet("Medium Road Asymmetric - 1+3 lanes") &&
                HighwayCatalog.IsRegularStreet("Large Road Divided") && gate.Facing(2, 1) == gate,
                "Special roads remain available for explicit choices only");

            // A locked-down catalogue can lack the normal highway defaults.
            // Port gates have the same width and lane count as a small street.
            var roads = new HighwayCatalog();
            var entries = (List<HighwayCatalog.Entry>)roads.Entries;
            void Add(HighwayCatalog.Entry entry)
            {
                entry.Index = entries.Count + 1;
                entry.Prefab = new Entity { Index = entry.Index };
                entries.Add(entry);
            }
            var twoLaneGate = Model("HarborGateRoad01", 1, 1, 16);
            Add(twoLaneGate);
            Add(Model("HarborRoad02", 1, 1, 24));
            Add(Model("HarborQuay01", 1, 1, 24));
            Add(Model("HarborGateRoadOneway02", 2, 0, 16));
            Check(roads.DrawType(default, default) == null &&
                HighwayCatalog.AutomaticVariant(entries, regular, 1, 1) == null &&
                HighwayCatalog.AutomaticVariant(entries, regular, 2, 0) == null,
                "Auto never defaults to a port road when ordinary matches are missing");
            Add(main);
            Add(regular);
            Check(roads.DrawType(default, default) == main && roads.DrawType(default, main.Prefab) == main &&
                roads.Variant(regular.Prefab, 1, 1) == main, "Auto skips an equally sized port gate listed first");
            Check(roads.DrawType(twoLaneGate.Prefab, main.Prefab) == twoLaneGate &&
                roads.DrawType(default, twoLaneGate.Prefab) == twoLaneGate &&
                roads.Variant(main.Prefab, 1, 1, twoLaneGate.Index) == twoLaneGate &&
                roads.Variant(twoLaneGate.Prefab, 1, 1) == twoLaneGate, "Manual and original port roads remain usable");
        }

        private static void CheckArrows()
        {
            var single = new HighwayCatalog.Entry { Lanes = 1, Reverse = true };
            var forward = new PreviewArrows(single);
            var backward = new PreviewArrows(single, true);
            Check(!forward.Both && !forward.Reverse && !backward.Both && backward.Reverse &&
                forward.Scale == 1 && new PreviewArrows(null).Scale == 0,
                "One-way chevrons follow travel, independently of prefab storage");
            foreach (int hand in new[] { 1, -1 })
            {
                var road = new HighwayCatalog.Entry
                {
                    Lanes = 3, Back = 2,
                    ForwardOffsets = new float[] { 0, 4 * hand, 8 * hand },
                    BackwardOffsets = new float[] { 4 * hand, 8 * hand }
                };
                foreach (bool flip in new[] { false, true })
                foreach (bool reverse in new[] { false, true })
                {
                    var pair = new PreviewArrows(road.Oriented(flip), reverse);
                    Check(pair.Both && pair.Stagger == 0 &&
                        pair.Outward == hand * (flip != reverse ? 6 : 4) &&
                        pair.Return == -hand * (flip != reverse ? 4 : 6),
                        $"Both carriageways on asymmetric road, hand {hand}, flipped {flip}, reversed {reverse}");
                }
            }
            var track = new HighwayCatalog.Entry { Lanes = 1, Back = 1,
                ForwardOffsets = new[] { 0f }, BackwardOffsets = new[] { 0f } };
            var shared = new PreviewArrows(track);
            Check(shared.Both && shared.Outward == shared.Return && shared.Stagger > 2 * shared.Scale,
                "Opposing arrows on a shared track never touch");
            track.ForwardOffsets[0] = track.BackwardOffsets[0] = 2;
            var pairOfTracks = new PreviewArrows(track);
            Check(pairOfTracks.Both && pairOfTracks.Stagger == 0 &&
                pairOfTracks.Outward - pairOfTracks.Return > 4.4f * pairOfTracks.Scale,
                "One arrow per direction on double track");
        }

        private static void CheckConnectorChoices()
        {
            HighwayCatalog.Entry Road(int id, bool highway, int lanes, int back = 0) =>
                new HighwayCatalog.Entry { Index = id, Highway = highway, Lanes = lanes, Back = back };
            var three = Road(1, true, 3);
            var two = Road(2, true, 2);
            var ramp = Road(3, true, 1);
            var custom = Road(4, true, 3);
            var street = Road(5, false, 2, 1);
            var avenue = Road(6, false, 2, 2);
            var oneWay = Road(7, false, 4);
            var open = Highway(1, -350, 0, default);
            var along = Highway(2, 200, 80, new float3(300, 0, 76));
            Check(HighwayCatalog.Match(three, three, along, along) == three &&
                HighwayCatalog.Match(three, null, along, null) == three &&
                HighwayCatalog.Match(two, three, along, along) == two &&
                HighwayCatalog.Match(three, two, along, along) == two &&
                HighwayCatalog.Match(custom, three, along, along) == custom, "Auto matches the narrower highway, tie goes to A");
            Check(HighwayCatalog.Match(street, avenue, along, along) == street &&
                HighwayCatalog.Match(avenue, street, along, along) == street &&
                HighwayCatalog.Match(oneWay, street, open, along) == oneWay &&
                HighwayCatalog.Match(street, oneWay, along, open) == oneWay,
                "Auto counts both directions on streets and respects a one-way open end");
            Check(HighwayCatalog.Match(avenue, oneWay, along, open) == oneWay &&
                HighwayCatalog.Match(oneWay, avenue, open, along) == oneWay &&
                HighwayCatalog.Match(avenue, oneWay, along, along) == avenue,
                "A one-way open end takes priority over a lane-count tie in either order");
            // The catalog stores the busier direction first, even when the
            // player picked the single lane of the narrower 1+2 street.
            HighwayLanes StreetPick(int id, bool wide)
            {
                int x = id * 300;
                var lanes = new System.Collections.Generic.List<Piece> {
                    LaneTests.Line(x, x + 200, -2),
                    LaneTests.Line(x + 200, x, 2, 1, 0), LaneTests.Line(x + 200, x, 6, 1, 0)
                };
                if (wide) lanes.Add(LaneTests.Line(x, x + 200, -6));
                var hit = new float3(x + 100, 0, -2);
                if (!HighwayLanes.TryFromCurves(new Entity { Index = id }, hit, true, true, lanes, out var pick, out var error))
                    throw new InvalidOperationException(error);
                return pick;
            }
            var catalog = new HighwayCatalog();
            CheckStreetVariants();
            CheckRoadBuilder();
            {
                var roads = new HighwayCatalog();
                var four = Road(1, true, 4);
                four.Prefab = new Entity { Index = 201 };
                var pair = Road(2, true, 2);
                pair.Prefab = new Entity { Index = 202 };
                var both = Road(3, true, 2, 2);
                both.Prefab = new Entity { Index = 203 };
                ((System.Collections.Generic.List<HighwayCatalog.Entry>)roads.Entries).AddRange(new[] { four, pair, both });
                roads.Standard[1] = 2;
                var parts = new Piece[4];
                for (int i = 0; i < 4; i++) parts[i] = LaneTests.Line(0, 200, 4 * i);
                if (!HighwayLanes.TryFromCurves(new Entity { Index = 51 }, new float3(80, 0, 12),
                    true, true, parts, out var wide, out var issue)) throw new InvalidOperationException(issue);
                var branch = new ConnectSession();
                branch.Pick(wide);
                branch.Pick(StreetPick(1, true));
                Check(roads.AutoConnector(branch, four, both) == pair, "Four lanes to two each way uses a two-lane connector");
                branch.SuggestBalance(2, true, false);
                Check(branch.ChangeA == 2 && branch.ChangeB == 0, "Keep B when the 4 + 2 road is missing");
                branch.Balance(0);
                branch.Balance(2);
                branch.SuggestBalance(2, true, false);
                Check(branch.ChangeA == 2 && branch.ChangeB == 0, "Toggling Balance preserves the partial layout");
                branch.Balance(1);
                branch.SuggestBalance(1, true, true);
                Check(branch.ChangeA == 1 && branch.ChangeB == 1 && branch.A.Count == 4 &&
                    branch.B.Count == 2, "One-lane S bend adds lanes before the exit and after the merge");
                branch.Edit("curve");
                branch.Edit("reverseA");
                Check(branch.CanFlipCurve(true, pair) && branch.ReversedA && !branch.ReversedB &&
                    Near(branch.CurveTurn(true, .15), Math.PI - .15) && branch.A == wide,
                    "Flip A turns a one-way exit without swapping points or traffic");
                var curve = new ConnectSession();
                curve.Pick(StreetPick(1, true));
                curve.Pick(StreetPick(2, true));
                curve.Edit("curve");
                curve.SuggestBalance(1, true, true);
                var lane = curve.LaneA;
                curve.Edit("reverseA");
                Check(curve.CanFlipCurve(true, ramp) && curve.CanFlipCurve(false, ramp) &&
                    curve.LaneA == lane && Near(curve.CurveTurn(true, .1), Math.PI - .1) &&
                    Near(curve.CurveTurn(false, -.1), -.1), "One-way curve flips A alone while keeping its lane");
                curve.Edit("reverseB");
                Check(Near(curve.CurveTurn(false, -.1), -Math.PI + .1), "Flip B independently");

                // Parallel traffic, picks directly across from one another.
                // Neither original lane points at the other. The fork mouths
                // determine whether the actual curve fits.
                foreach (var command in new[] { "reverseA", "reverseB" })
                {
                    var across = new ConnectSession();
                    across.Edit("curve");
                    across.Pick(Highway(71, 0, 0, new float3(150, 0, 4)));
                    across.Pick(Highway(72, 0, 160, new float3(150, 0, 156)));
                    across.Edit(command);
                    Check(across.CanAlign && across.Error == "" && !across.Loop &&
                        across.ReversedA == (command == "reverseA") && across.ReversedB == (command == "reverseB"),
                        "Allow the final curve fit independently of traffic direction at " + command);
                }
            }
            foreach (int sign in new[] { -1, 1 })
            {
                // The wider pavement has an extra metre of shoulder on
                // each side. A width-only offset would miss by a metre.
                var five = new HighwayCatalog.Entry { Width = 26, Back = 2, Lanes = 3,
                    ForwardOffsets = sign < 0 ? new float[] { -8, -4, 0 } : new float[] { 0, 4, 8 },
                    BackwardOffsets = sign < 0 ? new float[] { -8, -4 } : new float[] { 4, 8 } };
                var four = new HighwayCatalog.Entry { Width = 20, Back = 1, Lanes = 3,
                    ForwardOffsets = Array.ConvertAll(five.ForwardOffsets, x => x - sign * 2),
                    BackwardOffsets = new float[] { sign * 6 } };
                foreach (bool reverse in new[] { true, false })
                {
                    int side = reverse ? -sign : sign;
                    var shift = four.ShiftFrom(five, five.Width, reverse, reverse, side < 0);
                    Check(shift == 2 * side && five.ShiftFrom(four, four.Width, reverse, reverse, side < 0) == -shift,
                        "Asymmetric lane gain and loss preserve the median independently of shoulder width");
                }
            }
            foreach (bool wideFirst in new[] { true, false })
            {
                var pair = new ConnectSession();
                pair.Pick(StreetPick(1, wideFirst));
                pair.Pick(StreetPick(2, !wideFirst));
                var connector = catalog.Connector(pair, wideFirst ? avenue : street, wideFirst ? street : avenue);
                Check(connector.Index == street.Index && connector.Lanes == 1 && connector.Back == 2 &&
                    connector.Reverse && street.Lanes == 2 && !street.Reverse,
                    "Auto preserves the single forward lane of an asymmetric street at " + (wideFirst ? "B" : "A"));
            }
            var s = new ConnectSession();
            s.ChooseConnector(ramp, null, null);
            Check(s.ConnectorChoice(null, null) == ramp.Index && s.ConnectorChoice(three, two) == ramp.Index &&
                s.ConnectorChoice(avenue, street) == 0, "A choice before A follows only its road family");
            s.ChooseConnector(avenue, street, street);
            s.Reset();
            Check(s.ConnectorChoice(three, three) == ramp.Index && s.ConnectorChoice(street, avenue) == avenue.Index &&
                s.ConnectorChoice(two, street) == 0, "Highway and street choices are independent across drafts");
            s.ChooseConnector(three, avenue, street);
            Check(s.ConnectorChoice(avenue, street) == three.Index, "Explicit cross-family connector is available for this draft");
            s.Reset();
            Check(s.ConnectorChoice(three, three) == ramp.Index && s.ConnectorChoice(avenue, null) == avenue.Index,
                "Cross-family drafts do not overwrite saved choices");
            var shared = Road(15, false, 1, 1);
            var railway = Road(16, false, 1, 1);
            var oneWayTrack = Road(17, false, 1);
            var tram = Road(18, false, 1, 1);
            shared.Track = railway.Track = oneWayTrack.Track = Game.Net.TrackTypes.Train;
            tram.Track = Game.Net.TrackTypes.Tram;
            Check(s.ConnectorChoice(railway, shared) == 0, "Street choices never carry over to tracks");
            s.ChooseConnector(shared, railway, railway);
            s.ChooseConnector(oneWayTrack, railway, railway);
            Check(s.ConnectorChoice(railway, railway) == oneWayTrack.Index, "A single line can branch off double track");
            s.ChooseConnector(shared, railway, railway);
            s.ChooseConnector(tram, railway, railway);
            Check(s.ConnectorChoice(railway, railway) == shared.Index, "Ignore incompatible track choices");
            s.ChooseConnector(null, railway, railway);
            Check(s.ConnectorChoice(railway, shared) == 0 && s.ConnectorChoice(three, two) == ramp.Index &&
                s.ConnectorChoice(street, street) == avenue.Index, "Track Auto leaves road preferences alone");
            var paved = Road(19, false, 1, 1);
            var gravel = Road(20, false, 1, 1);
            paved.Path = gravel.Path = true;
            Check(paved.Group == 4 && !paved.Road && !paved.Rail && s.ConnectorChoice(paved, gravel) == 0,
                "Paths have a dedicated picker group and ignore stored street choices");
            s.ChooseConnector(gravel, paved, gravel);
            s.ChooseConnector(street, paved, gravel);
            s.ChooseConnector(railway, paved, gravel);
            Check(s.ConnectorChoice(paved, paved) == gravel.Index, "Path connector rejects street and track choices");
            s.Reset();
            Check(s.ConnectorChoice(paved, paved) == 0 && s.ConnectorChoice(street, street) == avenue.Index,
                "Path choice is local to the current draft");
            CheckPathEnds();
            CheckBranchHeadings();
            CheckValueReset();
            s.ChooseConnector(null, three, two);
            s.RemapChoices(i => i == avenue.Index ? 12 : 0);
            Check(s.ConnectorChoice(three, null) == 0 && s.ConnectorChoice(street, street) == 12,
                "Auto clears only the active family and refreshed catalog indices follow the prefab");
            s.ChooseConnector(null, null, null);
            Check(s.ConnectorChoice(street, avenue) == 0 && s.ConnectorChoice(null, null) == 0,
                "Auto before the first pick clears both choices for the city");
        }

        private static void CheckValueReset()
        {
            var s = new ConnectSession();
            var a = Highway(1, -350, 0, new float3(-120, 0, 4));
            var b = Highway(2, 200, 80, new float3(300, 0, 76));
            s.Pick(a);
            s.Pick(b);
            s.ApplySettings(true, 8, 37, 62);
            s.SuggestBalance(1, true, true);
            Check(!s.CanResetValues, "Automatic lane suggestions and curvature preferences need no reset");
            s.Edit("set-a:2");
            Check(s.CanResetValues, "Changing a picked lane enables reset");
            s.Edit("set-bend:7");
            s.Edit("set-grade:0");
            s.Balance(0);
            s.ResetValues();
            Check(!s.CanResetValues && s.AutoGrade && s.AutomaticBalance && s.Bend == 0 &&
                s.A == a && s.B == b && s.LaneA == a.NearestLane && s.LaneB == b.NearestLane &&
                s.Eased && s.JoinAngle == 8 && s.Transition == 37 && s.Spiral == 62,
                "Connect reset keeps the picks and saved settings while restoring automatic values");
            s.Edit("straight");
            s.Edit("byHeight");
            s.ResetValues();
            Check(s.Straight && s.AutoGrade && !s.CanResetValues, "Reset keeps the chosen connection shape");
        }

        private static void CheckPathEnds()
        {
            var turns = new Dictionary<int, HashSet<int>>
            {
                { 1, new HashSet<int> { 10, 11 } }, { 2, new HashSet<int> { 10, 11 } }
            };
            Check(JunctionRoutes.CanPair(turns), "A fully connected crossover can route both tracks");
            turns[2].Remove(11);
            Check(JunctionRoutes.CanPair(turns), "Reassign the first train to the other exit");
            turns[1].Remove(11);
            Check(!JunctionRoutes.CanPair(turns), "Two tracks cannot both claim the only reachable exit");
            turns[2].Clear();
            Check(!JunctionRoutes.CanPair(turns), "A disconnected incoming track remains blocked");
            bool connected = JunctionRoutes.CanPair(turns);
            Check(TrackGeometry.CheckJoin(connected, true, true, 3, out var warning) &&
                warning.Contains("copied sections 3 and 4") && !warning.Contains("grade"),
                "Anarchy allows an unverified Parallel track with a specific connection warning");
            Check(!TrackGeometry.CheckJoin(connected, true, false, 3, out var blocker) &&
                blocker.Contains("copied sections 3 and 4") &&
                !TrackGeometry.CheckJoin(connected, false, true, 3, out var existing) && existing.Contains("existing"),
                "Ordinary copies and existing track routes still require a verified connection");
            turns[2].Add(11);
            Check(TrackGeometry.CheckJoin(JunctionRoutes.CanPair(turns), true, true, 3, out var clean) && clean == null,
                "A connected parallel track under Anarchy needs no warning");
            HighwaySection Path(int index)
            {
                var path = new HighwaySection { Path = true, Id = new Entity { Index = index },
                    Axis = LaneTests.Line(index * 150, index * 150 + 80, 0).Curve };
                path.SetPathAxis();
                return path;
            }
            var a = Path(1);
            var b = Path(2);
            var arm = Path(3);
            arm.Axis = LaneTests.Line(150, 230, 100).Curve;
            var branch = new ConnectSession();
            branch.Pick(HighwayLanes.BranchPoint(a, .5f));
            var target = HighwayLanes.BranchPoint(arm, .5f);
            var hover = branch.Candidate(target);
            branch.Pick(target);
            Check(branch.A.Along && branch.B.Along && !branch.Loop && branch.Path != null &&
                Near(branch.Path.Length, hover.Path.Length) && Math.Abs(branch.Path.At(.5 * branch.Path.Length).X - 190) > 1,
                "Curve bows between parallel path midpoints in both guide and preview");
            branch.Edit("straight");
            Check(branch.Straight && Math.Abs(branch.Path.Length - 100) < .001 && Math.Abs(branch.Path.At(50).X - 190) < .001,
                "Straight still follows the chord between the same two path points");
            branch.Edit("curve");
            Check(Near(branch.Path.Length, hover.Path.Length), "Curve restores the original path alignment");
            double bow = branch.Path.At(.5 * branch.Path.Length).X;
            branch.Reposition(HighwayLanes.BranchPoint(arm, .499f), false);
            Check(Math.Abs(branch.Path.At(.5 * branch.Path.Length).X - bow) < .5,
                "Passing perpendicular does not flip the path to the opposite side");
            branch.Edit("set-grade:-3");
            var moved = HighwayLanes.BranchPoint(arm, .75f);
            branch.Reposition(moved, false);
            Check(!branch.AutoGrade && Near(branch.Grade, -3) && branch.B == moved, "Dragging B keeps a manual grade");
            branch.StepBack();
            var uphill = branch.Candidate(moved);
            branch.Pick(moved);
            Check(branch.AutoGrade && uphill.AutoGrade && branch.Grade > 0 && Near(branch.Grade, uphill.Grade),
                "A new uphill path destination gets its own grade starting with the hover guide");
            branch.Edit("set-grade:0");
            Check(!branch.AutoGrade && Near(branch.Grade, 0), "An explicit zero grade is still manual");
            branch.Edit("gradeAuto");
            Check(branch.AutoGrade && Near(branch.Grade, uphill.Grade) && branch.B == moved,
                "Auto recomputes the grade in the current selection");
            var junction = new Entity { Index = 81 };
            b.Ends.m_Start = junction;
            Check(HighwayLanes.AtNode(b, junction, b.Axis.a, 3, false, out var nodePick) &&
                nodePick.AtJunction && nodePick.JunctionNode == junction &&
                !HighwayLanes.AtNode(b, junction, b.Axis.a, 1, false, out _),
                "Connect accepts a junction without mistaking an open end for one");
            var fromArm = new ConnectSession();
            fromArm.Pick(target);
            fromArm.Pick(nodePick);
            Check(fromArm.Path != null && fromArm.Path.Length > Math.Sqrt(110 * 110 + 100 * 100) + .1,
                "An oblique path connection can curve into an existing junction");
            var cycle = new HighwaySection { Path = true, Axis = a.Axis };
            cycle.SetPathAxis(backward: false);
            Check(HighwayLanes.TryEnd(cycle, true, true, out var forward, out _) && forward.Opposite == 0 &&
                !HighwayLanes.TryEnd(cycle, true, false, out _, out _) &&
                HighwayLanes.TryEnd(cycle, false, false, out _, out _),
                "A one-way cycle path only accepts connections in its travel direction");
            var cycleB = new HighwaySection { Id = arm.Id, Path = true, Axis = arm.Axis };
            cycleB.SetPathAxis(backward: false);
            Check(HighwayLanes.TryOpenEnd(cycleB, false, true, out var cycleEnd, out _) && cycleEnd.DestinationEnd,
                "A one-way bicycle path can be picked at B first");
            var backwards = new ConnectSession();
            backwards.Pick(cycleEnd);
            backwards.Pick(forward);
            Check(backwards.A == forward && backwards.B == cycleEnd, "One-way paths keep traffic direction");
            var oneWay = new ConnectSession();
            oneWay.Pick(HighwayLanes.BranchPoint(cycle, .5f));
            oneWay.Pick(HighwayLanes.BranchPoint(cycleB, .5f));
            Check(oneWay.Path != null && oneWay.Path.At(0).Tx > .1 && oneWay.Path.At(oneWay.Path.Length).Tx > .1,
                "A one-way cycle connector curves with the direction of travel at both joins");
            Check(a.SameNetwork(b) && !a.SameNetwork(new HighwaySection()) &&
                !a.SameNetwork(new HighwaySection { Track = Game.Net.TrackTypes.Tram }),
                "A path cannot wander onto a nearby road or track");
            var street = Highway(3, 100, 0, new float3(100, 0, 0));
            foreach (var end in new[] { false, true })
            {
                Check(HighwayLanes.TryEnd(a, end, true, out var start, out _) && start.Path && !start.Rail &&
                    start.Reversed != end && start.Count == 1 && start.Opposite == 1, "Either path end can start a connector");
                Check(HighwayLanes.TryEnd(b, end, false, out var finish, out _) && finish.Path && finish.Reversed == end,
                    "Either path end can receive a connector");
                var s = new ConnectSession();
                s.Pick(start);
                Check(s.DestinationError(street) != null && s.DestinationError(finish) == null &&
                    s.DestinationError(start) != null, "Connect uses two different path sections");
                var snap = new DrawPoint(end ? a.Axis.d : a.Axis.a, a, end);
                Check(snap.Allows(true, false) && snap.Allows(true, true) &&
                    snap.Allows(false, false) && snap.Allows(false, true), "Draw keeps a shared path bidirectional");
            }
        }

        private static void CheckBranchHeadings()
        {
            bool Returns(ConnectPath path) => path != null && !path.IsLoop &&
                ConnectSolver.Opposing(path.At(0), path.At(path.Length));
            foreach (string family in new[] { "path", "street", "rail" })
            {
                HighwaySection Line(int id, int z, bool reverse, int x = 0, bool oneWay = false)
                {
                    int half = reverse ? -80 : 80;
                    var host = new HighwaySection
                    {
                        Id = new Entity { Index = id }, Path = family == "path",
                        Track = family == "rail" ? Game.Net.TrackTypes.Train : Game.Net.TrackTypes.None,
                        Axis = LaneTests.Line(x - half, x + half, z).Curve,
                        Forward = 1, Backward = oneWay ? 0 : 1, Width = family == "path" ? 4 : 12
                    };
                    host.Snapshot.Add(new Piece(host.Axis, new float2(0, 1)));
                    if (!oneWay) host.Snapshot.Add(new Piece(MathUtils.Invert(host.Axis), new float2(1, 0)));
                    return host;
                }
                var first = Line(18, 0, false);
                var last = Line(19, 180, true);
                var start = HighwayLanes.BranchPoint(first, .5f);
                var end = HighwayLanes.BranchPoint(last, .5f);
                var session = new ConnectSession();
                session.Pick(start);
                session.Pick(end);
                Check(session.CanReverseA && session.CanReverseB && session.Path?.Length > 181,
                    family + " bows between parallel two-way runs even with opposite edge storage");
                double directionA = session.Path.At(0).Tx;
                double directionB = session.Path.At(session.Path.Length).Tx;
                void CheckSwitches()
                {
                    if (family != "rail") return;
                    foreach (bool outgoing in new[] { true, false })
                    foreach (int change in new[] { -1, 1 })
                    {
                        var pick = outgoing ? start : end;
                        var host = outgoing ? first : last;
                        var heading = session.Path.At(outgoing ? 0 : session.Path.Length);
                        bool flip = outgoing ? session.ReversedA : session.ReversedB;
                        bool approach = pick.ChangeTrackApproach(pick.Pose(1), heading, outgoing, change);
                        var junction = MathUtils.Position(host.Axis, pick.Station);
                        RoadPlan.Cut(host.Axis, host.Ends, pick.Station, junction, pick.Reversed != approach, approach,
                            out _, out var changed);
                        var original = changed.m_Curve;
                        var result = RoadPlan.OffsetAxis(original, change * 2f);
                        var far = approach ? result.a : result.d;
                        Check((far.x > 0) == ((change < 0) != flip),
                            "Split follows the branch and Combine widens the opposite arm at both ends of the U");
                        var shift = result.a - original.a;
                        Check(Near(math.length(shift), 2) && (result.b - original.b).Equals(shift) &&
                            (result.c - original.c).Equals(shift) && (result.d - original.d).Equals(shift),
                            "A straight switch shifts both ends and handles together without turning the tracks");
                    }
                }
                CheckSwitches();
                if (family != "street")
                    Check(Returns(session.Path) && session.Path.At(.5 * session.Path.Length).X > 72,
                        family + " turns back across the gap with a full U");
                session.Edit("reverseA");
                Check(session.ReversedA && !session.ReversedB && session.Path != null &&
                    Near(session.Path.At(0).Tx, -directionA) && Near(session.Path.At(session.Path.Length).Tx, directionB),
                    family + " flips just A");
                CheckSwitches();
                session.Edit("reverseB");
                Check(session.ReversedB && session.Path != null && Near(session.Path.At(session.Path.Length).Tx, -directionB) &&
                    session.A == start && session.B == end, family + " flips B without replacing either source");
                CheckSwitches();
                if (family != "street")
                    Check(Returns(session.Path) && session.Path.At(.5 * session.Path.Length).X < -72,
                        family + " flips both ends to turn back on the other side");
                session.Edit("straight");
                Check(session.Path != null && Math.Abs(session.Path.Length - 180) < .001,
                    family + " Straight still follows the chord");
                session.Edit("curve");
                Check(session.ReversedA && session.ReversedB && Near(session.Path.At(0).Tx, -directionA),
                    family + " restores the chosen curve");
                session.StepBack();
                Check(session.ReversedA && !session.ReversedB, family + " clears just the discarded end");
                var node = new Entity { Index = 20 };
                last.Ends.m_Start = node;
                Check(HighwayLanes.AtNode(last, node, last.Axis.a, 3, false, out var junction), family + " node pick");
                session.Pick(junction);
                Check(session.CanReverseB, family + " can flip a junction branch");
                session.StepBack();
                Check(HighwayLanes.TryEnd(last, false, false, out var open, out _), family + " end pick");
                session.Pick(open);
                Check(!session.CanReverseB, family + " keeps an open end tangent locked");
                if (family == "street") continue;

                var approach = Line(21, 0, true, 80);
                approach.Ends.m_End = new Entity { Index = 22 };
                Check(HighwayLanes.AtNode(approach, approach.Ends.m_End, approach.Axis.d, 2, true, out var atNode),
                    family + " two-arm node pick");
                var bend = new ConnectSession();
                bend.Pick(atNode);
                var guide = bend.Candidate(end);
                bend.Pick(end);
                Check(Returns(guide.Path) && Returns(bend.Path) && Near(guide.Path.Length, bend.Path.Length),
                    family + " node-to-interior U agrees with the hover guide");
                Check(HighwayLanes.TryEnd(approach, true, true, out var locked, out _), family + " free A");
                bend = new ConnectSession();
                bend.Pick(locked);
                bend.Pick(end);
                Check(Returns(bend.Path) && !bend.CanReverseA && bend.CanReverseB &&
                    bend.Path.At(0).Tx < -.99 && bend.Path.At(bend.Path.Length).Tx > .9,
                    family + " branches on the side chosen by the fixed end");

                var staggered = HighwayLanes.BranchPoint(Line(23, 76, true, 132), .5f);
                foreach (var flip in new[] { "reverseA", "reverseB" })
                {
                    bend = new ConnectSession();
                    bend.Pick(atNode);
                    bend.Pick(staggered);
                    Check(bend.Path != null && !Returns(bend.Path), family + " starts with a crossover on staggered runs");
                    bend.Edit(flip);
                    Check(Returns(bend.Path), family + " " + flip + " requests a U for staggered runs");
                }

                bend = new ConnectSession();
                bend.Pick(HighwayLanes.BranchPoint(Line(24, 0, false, oneWay: true), .5f));
                bend.Pick(HighwayLanes.BranchPoint(Line(25, 180, true, oneWay: true), .5f));
                bend.Edit("reverseA");
                Check(Returns(bend.Path) && !bend.CanReverseA && !bend.CanReverseB &&
                    bend.Path.At(0).Tx > .9 && bend.Path.At(bend.Path.Length).Tx < -.9,
                    family + " one-way U follows both travel directions");
            }

            // The stock shared and double train tracks have 8 m and 12 m beds.
            // Exercise the same node-to-midpoint crossover as the game fixture.
            foreach (int width in new[] { 8, 12 })
            {
                var node = new Entity { Index = 22 };
                var first = new HighwaySection
                {
                    Id = new Entity { Index = 23 }, Track = Game.Net.TrackTypes.Train,
                    Axis = LaneTests.Line(-64, 0, 0, 0, 0).Curve, Width = width, Forward = 1, Backward = 1
                };
                first.Ends.m_End = node;
                first.Snapshot.Add(new Piece(first.Axis, new float2(0, 1)));
                first.Snapshot.Add(new Piece(MathUtils.Invert(first.Axis), new float2(1, 0)));
                var last = new HighwaySection
                {
                    Id = new Entity { Index = 24 }, Track = Game.Net.TrackTypes.Train,
                    Axis = LaneTests.Line(69, 195, 76, 0, 0).Curve, Width = width, Forward = 1, Backward = 1
                };
                Check(HighwayLanes.AtNode(first, node, first.Axis.d, 2, true, out var start), "Rail node pick");
                var tracks = new HighwayCatalog();
                var single = new HighwayCatalog.Entry { Index = 1, Prefab = new Entity { Index = 130 }, Track = first.Track,
                    Lanes = 1, Back = 1, Offsets = new[] { 0f } };
                var pair = new HighwayCatalog.Entry { Index = 2, Prefab = new Entity { Index = 131 }, Track = first.Track,
                    Lanes = 1, Back = 1, Offsets = new[] { -2f, 2f } };
                ((List<HighwayCatalog.Entry>)tracks.Entries).AddRange(new[] { single, pair });
                if (width == 12)
                {
                    Check(tracks.MergeTrack(pair, pair, 0) == pair, "Two double tracks can share a stock double");
                    var four = new HighwayCatalog.Entry { Index = 3, Prefab = new Entity { Index = 132 },
                        Track = first.Track, Lanes = 2, Back = 2, Custom = true, Offsets = new[] { -6f, -2f, 2f, 6f } };
                    ((List<HighwayCatalog.Entry>)tracks.Entries).Add(four);
                    Check(tracks.MergeTrack(pair, pair, 0) == four && tracks.MergeTrack(pair, pair, four.Index) == four &&
                        tracks.MergeTrack(pair, pair, pair.Index) == pair && tracks.MergeTrack(single, single, 0) == pair,
                        "Merge adds physical lines on Auto and honours an explicit shared or four-line choice");
                }
                var host = width == 8 ? single : pair;
                first.Type = last.Type = host.Prefab;
                var next = new HighwaySection { Id = new Entity { Index = 25 }, Type = host.Prefab, Track = first.Track };
                start.SetTrackDeparture(true, next);
                int change = width == 8 ? 1 : -1;
                var replacement = width == 8 ? pair : single;
                Check(start.Departure == next && tracks.TrackChange(start, single, change) == replacement &&
                    tracks.TrackChange(HighwayLanes.BranchPoint(last, .5f), single, change) == replacement,
                    width + " m track has the same replacement at a node and on a segment");
                Check(HighwayLanes.AtNode(first, node, first.Axis.d, 2, false, out var arrival), "Train arrival pick");
                arrival.SetTrackDeparture(false, next);
                Check(arrival.Departure == first && tracks.TrackChange(arrival, single, change) == replacement,
                    "Track replacement follows the departure out of B");
                var session = new ConnectSession();
                session.Pick(start);
                session.Pick(HighwayLanes.BranchPoint(last, .5f));
                session.Edit("set-changeA:" + change);
                Check(session.ChangeA == change && session.CanReverseA && session.ChangeB == 0 &&
                    tracks.TrackChange(start, single, session.ChangeA) == replacement, "Track edit changes only A and keeps curve controls");
                session.Edit("set-changeA:0");
                foreach (string continuity in new[] { "g2", "g3" })
                {
                    session.Edit(continuity);
                    bool Clear(LanePose p) => -p.Y + width * .25 * p.Ty >= width + .1 &&
                        76 + p.Y + width * .25 * p.Ty >= width + .1;
                    Check(session.Path?.Length > 153.32 &&
                        NativeFit.TryFitWithFallback(session.Path, out var fit, NativeFit.PreferredSpan(width), Clear) &&
                        fit.Segments.Count > 1 && fit.Segments[0].End > 30 &&
                        session.Path.Length - fit.Segments[fit.Segments.Count - 1].Start > 30,
                        width + " m " + continuity + " crossover leaves both switch footprints clear");
                }
                next.Type = replacement.Prefab;
                if (width == 12) session.Edit("reverseA");
                Check(tracks.TrackChange(session, true, single, -1) == single &&
                    tracks.TrackChange(session, true, single, 1) == pair,
                    "A mixed-width node splits its double arm and combines its single arm");
                session.Edit("reverseA");
                Check(tracks.TrackChange(session, true, single, -1) == null &&
                    tracks.TrackChange(session, true, single, 1) == null,
                    "Flipping the connector updates both track choices at the node");
            }
        }

        private static void CheckAutomaticForks()
        {
            var s = new ConnectSession(fitAtContacts: true);
            s.Pick(Highway(1, -350, 0, new float3(-120, 0, 4)));
            s.Pick(Highway(2, 200, 80, new float3(300, 0, 76)));
            s.Edit("loop");
            s.SuggestBalance(1, true, true);
            Check(s.AngleA == 6 && s.AngleB == 6, "Base game uses the normal fork at both ends");
            s.SetAnarchy(true);
            Check(s.AngleA == 0 && s.AngleB == 0 && !s.TryWiderBranch(),
                "Anarchy follows the lane at a drop and a gain");
            s.SuggestBalance(1, false, true);
            Check(s.AngleA == 6 && s.AngleB == 0 && s.TryWiderBranch() && s.AngleA == 8 && s.AngleB == 0,
                "Only the unavailable lane drop needs a wider fork");
            s.Balance(0);
            Check(s.AngleA == 6 && s.AngleB == 6 && s.TryWiderBranch() && s.AngleA == 8 && s.AngleB == 8 &&
                s.TryWiderBranch() && s.Angle == 10 && !s.TryWiderBranch(), "Keep retries exactly as in the base game");
            s.Balance(1);
            s.Edit("set-changeB:0");
            Check(s.AngleA == 0 && s.AngleB == 6, "An explicit Keep at B leaves the drop at A tangent");
            s.Edit("set-angle:2.5");
            Check(s.AngleA == 2.5 && s.AngleB == 2.5 && !s.TryWiderBranch(), "Manual angle overrides both ends");
            s.SetAnarchy(false);
            Check(s.AngleA == 2.5 && s.AngleB == 2.5, "Anarchy toggle leaves the manual angle alone");
            s.Edit("angleAuto");
            Check(s.AngleA == 6 && s.AngleB == 6, "Switching back to Auto restores both normal forks");

            s.Edit("curve");
            Check(!s.TryWiderBranch() && s.TrySpaceSupports() && s.Angle == 8 &&
                s.TrySpaceSupports() && s.Angle == 10 && s.TrySpaceSupports() && s.Angle == 12 &&
                !s.TrySpaceSupports(), "Only a rejected support unlocks the bounded deck fork retry");
            s.Edit("set-angle:6");
            Check(!s.TrySpaceSupports() && s.Angle == 6, "A bridge keeps a manually entered fork angle");
            s.Edit("angleAuto");
            s.Edit("set-bend:3");
            Check(!s.TrySpaceSupports() && s.Angle == 6, "A manual bend stays where the player put it");
            s.Edit("set-bend:0");
            s.Edit("straight");
            Check(!s.TrySpaceSupports(), "A straight connection cannot become a curve during a retry");
            s.Edit("loop");
            s.Edit("set-clearance:10");
            var start = new LanePose(0, 0, 12.5, 1, 0);
            var end = new LanePose(105, -40, 12.5, 1, 0);
            s.Edit("slide");
            s.FitLoop(start, end, 56, 56);
            var radius = s.Radius;
            var shift = s.ShiftA;
            for (int attempt = 0; attempt < 3; ++attempt)
            {
                Check(s.TrySpaceSupports(), "An automatic radius can move overlapping supports apart");
                s.FitLoop(start, end, 56, 56);
                Check(s.Path != null && s.AutoRadius && s.Radius > radius && s.Clearance == 10 &&
                    s.ShiftA == shift && s.ShiftB > 0, "A refit keeps the selected height and both approaches");
                radius = s.Radius;
            }
            Check(!s.TrySpaceSupports(), "The loop retry stops after three attempts");
            s.SetRadius(55);
            Check(!s.TrySpaceSupports() && !s.AutoRadius && s.Radius == 55, "A manual radius stays fixed");
            s.Edit("autoRadius");
            s.FitLoop(start, end, 56, 56);
            Check(s.AutoRadius && s.Radius < radius && s.TrySpaceSupports(),
                "Requesting Auto starts again at the suggested radius");
        }

        private static void CheckUnequalLandings()
        {
            bool Level(NativeSegment c, double z) =>
                Near(c.A.Z, z) && Near(c.B.Z, z) && Near(c.C.Z, z) && Near(c.D.Z, z);
            const double start = 30;
            foreach (var (length, end) in new[] { (240d, 34d), (64d, 29d) })
            {
                if (!ConnectSolver.TrySolve(new LanePose(0, 0, start, 1, 0), new LanePose(length, 0, end, 1, 0),
                    out var plan, straight: true)) throw new Exception("Missing straight connection");
                var s = new ConnectSession();
                ConnectPath Profile(string edit)
                {
                    s.Edit(edit);
                    var path = s.Profile(plan, 24, 32);
                    Check(NativeFit.TryFit(path, out var fit, NativeFit.MinimumSpan) &&
                        Level(fit.Segments[0], start) && Level(fit.Segments[fit.Segments.Count - 1], end),
                        $"Connect keeps both end sections level at their own heights ({length} m, {edit})");
                    return path;
                }

                // The short link trims each landing to one quarter of the span.
                double first = Math.Min(24, length / 4), run = length - first - Math.Min(32, length / 4);
                Check(Near(Profile("gradeAuto").GradeAt(first + run / 4), 100 * (end - start) / (.875 * run)),
                    "Connect calculates the automatic grade over the middle run");
                Check(Near(Profile("set-grade:-1.5").GradeAt(first + run / 4), -1.5),
                    "Connect applies the manual grade beyond the first landing");
                Check(Near(Profile("set-rise:1").At(length / 2).Z, start + 1),
                    "Connect holds the requested height halfway along the entire connection");
            }
        }

        private static void CheckStockLandings()
        {
            // Actual stock launch, Keep and Balance cross-sections. A fixed
            // 24.2 m level section stranded the first node inside the road.
            var ramps = new[] {
                (roadGap: 60.0, widthA: 16.0, laneA: 4.0, laneB: 4.0),
                (roadGap: 70.0, widthA: 20.0, laneA: 6.0, laneB: 4.0),
                (roadGap: 70.0, widthA: 20.0, laneA: 6.0, laneB: 8.0)
            };
            int count = 0;
            foreach (var r in ramps)
            foreach (bool eased in new[] { false, true })
            foreach (int side in new[] { -1, 1 })
            foreach (double grade in new[] { -.5, 0, .5 })
            {
                var s = new ConnectSession();
                double angle = side * s.Angle * Math.PI / 180;
                double a = r.widthA / 2 + 4.1, b = 8 + 4.1;
                LanePose End(double x, double y) =>
                    new LanePose(x, side * y, 460.132, Math.Cos(angle), Math.Sin(angle));
                if (!ConnectSolver.TrySolve(End(0, r.laneA), End(200, r.roadGap - r.laneB), out var plan, eased: eased))
                    throw new Exception("Missing stock ramp");
                bool AtA(LanePose p) => side * (p.Y - 2 * p.Ty) >= a;
                bool AtB(LanePose p) => side * (p.Y + 2 * p.Ty) <= r.roadGap - b;
                bool Clear(LanePose p) => AtA(p) && AtB(p);
                bool Level(NativeSegment c) => Math.Abs(c.A.Z - 460.132) < .0001 &&
                    Math.Abs(c.B.Z - c.A.Z) < .0001 && Math.Abs(c.C.Z - c.A.Z) < .0001 &&
                    Math.Abs(c.D.Z - c.A.Z) < .0001;
                s.Edit("set-grade:" + grade.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var path = s.Profile(plan, 2 * a, 2 * b, AtA, AtB);
                if (grade != 0)
                {
                    var first = path.Vertical.FlatStart;
                    var last = path.Vertical.FlatEnd;
                    if (!(first > 2 * a && last > 2 * b && AtA(path.At(first)) && AtB(path.At(path.Length - last)) &&
                        !AtA(path.At(first - .01)) && !AtB(path.At(path.Length - last + .01))))
                        throw new Exception($"Missed edge of through road, got {first}, {last}");
                }
                if (!NativeFit.TryFit(path, out var fit, 5, Clear) && !NativeFit.TryFit(path, out fit, 3, Clear))
                    throw new Exception("Cannot fit the stock connection");
                int n = fit.Segments.Count;
                if (!Level(fit.Segments[0]) || !Level(fit.Segments[n - 1]) ||
                    Math.Abs(s.Grade - grade) > .0001 || Math.Sign(path.At(path.Length / 2).Z - 460.132) != Math.Sign(grade))
                    throw new Exception("Changed grade or wrong stock landing");
                for (int i = 1; i < n; i++)
                    if (!Clear(fit.Segments[i].At(0))) throw new Exception("Node still overlaps the highway");
                s.SetAnarchy(true);
                s.Pick(Highway(1, -350, 0, new float3(-120, 0, 4)));
                s.Pick(Highway(2, 200, 80, new float3(300, 0, 76)));
                s.Balance(0);
                var keep = s.Profile(plan, 2 * a, 2 * b, AtA, AtB);
                if (!Near(keep.Vertical.FlatStart, path.Vertical.FlatStart) || !Near(keep.Vertical.FlatEnd, path.Vertical.FlatEnd))
                    throw new Exception("Anarchy changed a Keep landing");
                s.Edit("set-changeA:-1");
                var mixed = s.Profile(plan, 2 * a, 2 * b, AtA, AtB);
                if (grade != 0 && (mixed.Vertical.FlatStart != 2 * a || !Near(mixed.Vertical.FlatEnd, path.Vertical.FlatEnd)))
                    throw new Exception("Anarchy changed the wrong landing");
                s.Balance(1);
                var relaxed = s.Profile(plan, 2 * a, 2 * b, AtA, AtB);
                if (grade != 0 && (relaxed.Vertical.FlatStart != 2 * a || relaxed.Vertical.FlatEnd != 2 * b))
                    throw new Exception("Extended an Anarchy landing unnecessarily");
                count++;
            }
            Check(count == 36, "36 stock ramp layouts with Keep, Balance, mirrored curves, both transitions and signed grades");
        }

        private static void CheckParallelGap()
        {
            const double width = 12.4;
            var near = DesignValue.ParallelGap(5, width, true, true);
            var over = DesignValue.ParallelGap(-1, width, near.right, true);
            var back = DesignValue.ParallelGap(.5, width, over.right, true);
            Check(near == (true, -7.5) && over == (false, -11.5) && back == (true, -12),
                "Parallel flips at the centreline, never at the first shoulder");
            Check(DesignValue.ParallelGap(0, width, true, false) == (true, -width) &&
                DesignValue.ParallelGap(.001, width, false, true) == (false, -width),
                "The parallel grip keeps its side at the centreline");
            Check(DesignValue.ParallelGap(-width - 3.73, width, true, false) == (false, 3.73) &&
                DesignValue.ParallelGap(width + 3.73, width, false, true) == (true, 3.5) &&
                DesignValue.ParallelGap(-width - 4, width, false, true) == (false, 4),
                "Parallel measures and snaps the edge gap independently of direction and road width");
        }

        private static void CheckGeometryEdits()
        {
            var s = new ConnectSession();
            s.Edit("loop");
            s.Edit("spiral+");
            s.Edit("set-angle:89.5");
            s.Edit("angle+");
            Check(s.Spiral == 40 && s.Angle == 89.99, "Spiral 39 to 40 and angle 89.5 to 89.99");
            s.Edit("angle+");
            s.Edit("spiral-");
            Check(s.Spiral == 35 && s.Angle == 89.99, "Spiral steps down to 35 and angle stays at its upper stop");
            s.Edit("angle-");
            s.Edit("set-spiral:39");
            s.Edit("spiral-");
            s.Edit("transition+");
            Check(s.Spiral == 35 && s.Angle == 89.5 && s.Transition == 27, "Step down from off-grid settings");
            s.Edit("curve");
            for (int percent = 10; percent <= 125; ++percent)
            {
                s.Edit("set-spiral:" + percent);
                if (s.Spiral != percent) throw new Exception("Inexact spiral input " + percent);
                s.Edit("spiral+");
                if (s.Spiral != Math.Min(125, (percent / 5 + 1) * 5)) throw new Exception("Wrong step above " + percent);
                s.Edit("set-spiral:" + percent);
                s.Edit("spiral-");
                if (s.Spiral != Math.Max(10, (percent - 1) / 5 * 5)) throw new Exception("Wrong step below " + percent);
            }
            Check(DesignValue.StepReach(135, true) == 140 && DesignValue.StepReach(135, false) == 130 &&
                DesignValue.StepReach(10, false) == DesignValue.MinReach && DesignValue.StepReach(DesignValue.MinReach, false) > 0,
                "Move reach steps by ten and never decreases to full stretch");
            Check(DesignValue.StepReach(0, false) == DesignValue.DefaultReach && DesignValue.StepReach(0, true) == 0,
                "Full stretch is above every finite reach");
            s.Edit("set-angle:90");
            s.Edit("set-transition:9");
            s.Edit("set-spiral:126");
            Check(s.Angle == 89.99 && s.Transition == 10 && s.Spiral == 125, "Typed settings respect the shared limits");
            s.Edit("set-angle:-1");
            s.Edit("set-transition:46");
            s.Edit("set-spiral:9");
            Check(s.Angle == 0 && s.Transition == 45 && s.Spiral == 10, "Opposite settings limits");
            s.Reset();
            Check(s.Angle == 6 && s.Transition == 26 && s.Spiral == 39, "Fresh picks use stock geometry");
            Check(DesignValue.LaneChange(32) == 31 && DesignValue.LaneChange(-32) == -31,
                "One lane remains when changing all other lanes");
        }

        private static void CheckReselection()
        {
            var a = Highway(201, -350, 0, default);
            var b = Highway(202, 200, 60, new float3(200, 0, 64.1f));
            var otherA = Highway(203, -350, 12, new float3(0, 0, 16));
            var otherB = Highway(204, 250, 40, new float3(250, 0, 40));
            var pair = new ConnectSession();
            pair.Pick(a);
            pair.Pick(otherA, Repick.A);
            Check(pair.A == otherA && pair.B == null && pair.LaneA == otherA.NearestLane,
                "A is replaceable before choosing B");
            pair.Pick(b);
            pair.Edit("set-b:2");
            pair.Edit("bend+");
            int revision = pair.Revision;
            var trial = pair.Candidate(a, Repick.A);
            Check(trial.A == a && trial.B == b && trial.LaneB == 2 && trial.Path != null &&
                pair.A == otherA && pair.Revision == revision && pair.Bend == trial.Bend,
                "Previewing A leaves both original points and the bend intact");
            Check(pair.DestinationError(b, Repick.A) != null && pair.DestinationError(otherA, Repick.A) == null,
                "Only the held endpoint counts as already selected when replacing A");
            pair.Pick(a, Repick.A);
            pair.Edit("set-a:3");
            var end = pair.Candidate(otherB, Repick.B);
            Check(end.A == a && end.B == otherB && pair.B == b && end.LaneA == 3,
                "A new B can be previewed without losing the selected lane at A");
            pair.Pick(otherB, Repick.B);
            Check(pair.A == a && pair.B == otherB && pair.LaneA == 3 && pair.Bend == trial.Bend &&
                pair.Path != null, "Replacing B keeps A and the chosen bend");
            pair.Reset();
            pair.Pick(b);
            pair.Pick(otherB, Repick.B);
            Check(pair.PickingSource && pair.A == otherB && pair.B == null,
                "The first selected point can be B on one-way roads");
            pair.Pick(a);
            Check(pair.A == a && pair.B == otherB, "Replacing B first respects the original pick order");
        }

        private static void CheckPickOrder()
        {
            foreach (bool reverse in new[] { false, true })
            {
                var start = Highway(101, reverse ? 510 : 0, 0, new float3(reverse ? 510 : 350, 0, 4), reverse);
                var end = Highway(102, reverse ? 0 : 510, 0, new float3(reverse ? 350 : 510, 0, -4), reverse);
                var pair = new ConnectSession();
                pair.Pick(end);
                pair.Edit("set-a:2");
                var candidate = pair.Candidate(start);
                Check(pair.PickingSource && pair.B == null && candidate.A == start && candidate.B == end &&
                    candidate.LaneB == 2 && candidate.Path != null, "Hover orders one-way ends without changing the draft");
                pair.Pick(start);
                Check(pair.A == start && pair.LaneA == start.NearestLane && pair.B == end && pair.LaneB == 2 &&
                    pair.Path != null && pair.StepBack() && pair.A == end && pair.LaneA == 2 && pair.PickingSource,
                    "Connect normalizes reverse picks and Back keeps the first click");
                pair.Pick(start);
                pair.SwapEnds(end, start);
                Check(pair.A == end && pair.LaneA == 2 && pair.B == start && pair.LaneB == start.NearestLane,
                    "Flip A/B moves the selected lanes with their points");
                pair.SwapEnds(start, end);
                Check(pair.Path != null && pair.B == end && pair.LaneB == 2, "Flip twice restores the original connection");
            }
        }

        internal static void Run()
        {
            CheckReselection();
            CheckPickOrder();
            CheckGeometryEdits();
            CheckParallelGap();
            CheckConnectorChoices();
            CheckArrows();
            CheckAutomaticForks();
            CheckTrafficSide();
            CheckUnequalLandings();
            CheckStockLandings();
            CheckBalance();
            var a = Highway(1, -350, 0, default);
            var b = Highway(2, 200, 60, new float3(200, 0, 64.1f));
            var s = new ConnectSession();
            s.Pick(a);
            int revision = s.Revision;
            var trial = s.Candidate(b);
            Check(Joins(trial) && trial.LaneB == 1 && s.B == null && s.Path == null && s.Revision == revision,
                "Aiming at B draws a temporary guide without committing a pick");
            trial.Edit("bend+");
            Check(s.Bend == 0 && s.A == a && s.Revision == revision && s.Error == "",
                "An edited hover path does not affect the active selection");
            Check(ConnectSolver.TrySolve(new LanePose(0, 0, 0, 1, 0), new LanePose(175, -25, 1, 1, 0),
                out var ramp), "Narrow ramp centreline");
            trial.Edit("mid+", ramp);
            Check(Near(trial.Path.At(trial.Path.Length * .5).Z, DesignValue.Step(ramp.At(ramp.Length / 2).Z, true, trial.ElevationStep)),
                "Midpoint control follows the displayed route length");
            Check(s.UsesStart(a) && !s.UsesStart(b), "Suppress a second hover target on the pick at A");
            s.Pick(a);
            Check(s.A == a && s.LaneA == 2 && s.B == null && s.Path == null && s.Error.Length > 0,
                "Same-edge B leaves A selected");
            var opposite = Highway(3, 200, 60, new float3(200, 0, 60), reverse: true);
            s.Edit("curve");
            s.Pick(opposite);
            Check(s.A == a && s.B == opposite && s.Path != null && !s.Path.IsLoop && Joins(s),
                "Curve makes a single U-bend between opposing picks");
            s.Edit("straight");
            Check(s.Straight && s.Path != null && s.Path.Pieces.Count == 1 && s.Path.Crossing == null,
                "Straight joins opposing picks directly");
            s.Edit("loop");
            Check(s.A == a && s.B == opposite && s.Path?.Crossing?.Over == false && !s.Over && Joins(s) &&
                Near(s.Path.Crossing.FirstLevel - s.Path.Crossing.SecondLevel, s.Clearance),
                "Loop defaults to Under with both picks and the first crossing above the second");
            s.Edit("over");
            Check(s.Over && s.Path?.Crossing?.Over == true && Joins(s), "Over exchanges the loop decks");
            s.Edit("defaults");
            Check(!s.Over && s.Path?.Crossing?.Over == false && Joins(s), "Defaults restore Under without losing the loop");
            s.Edit("set-spiral:53");
            Check(s.Spiral == 53 && MeasureRoad.CheckSpiral(s.Path, 53) > 0, "Exact off-grid spiral reaches both loop transitions");
            bool rejected = false;
            try { MeasureRoad.CheckSpiral(s.Path, 54); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "The geometry check detects a one-point discrepancy independently of session state");
            s.Edit("set-spiral:39");
            s.StepBack();
            s.Edit("curve");
            s.Pick(b);
            Check(s.LaneA == 2 && s.LaneB == 1 && Joins(s) && Near(s.Path.Length, 215.6673927075543),
                "first-connect preview after invalid picks");
            double length = s.Path.Length;
            s.Edit("a+");
            Check(s.A == a && s.B == b && s.LaneA == 3 && s.LaneB == 1 && Joins(s)
                && s.Path.Length > length && Near(s.Path.At(0).Y, 4.1), "A changes 2 to 3 without repicking");
            s.Edit("b+");
            Check(s.A == a && s.B == b && s.LaneA == 3 && s.LaneB == 2 && Joins(s)
                && Near(s.Path.Length, length) && Near(s.Path.At(s.Path.Length).Y, -60),
                "B changes 1 to 2 without repicking");
            s.Edit("a+");
            Check(s.LaneA == 3 && Joins(s), "Lane index stays in range");

            s.Edit("straight");
            Check(s.Straight && s.Path.Pieces.Count == 1 && Near(s.Path.Length, Math.Sqrt(200 * 200 + 64.1 * 64.1)),
                "Straight follows the chord");
            s.Edit("curve");
            var mid = s.Path.At(s.Path.Length / 2);
            s.Edit("bend+");
            Check(!s.Straight && s.Bend == 2 && Joins(s) && s.Path.At(s.Path.Length / 2).Y > mid.Y + 1,
                "Bend moves the middle and preserves G2 joins");
            s.Edit("grade+");
            Check(s.Grade == 0.5 && s.Path.EntryGrade == 0 && s.Path.ExitGrade == 0 &&
                Near(s.Path.GradeAt(.25 * s.Path.Length), .5) && Near(s.Path.GradeAt(.75 * s.Path.Length), -.5) && Joins(s),
                "Grade changes in percent with both endpoint heights intact");
            double height = s.Path.At(s.Path.Length / 2).Z;
            s.Edit("mid+");
            Check(Near(s.Path.At(s.Path.Length / 2).Z, DesignValue.Step(height, true, s.ElevationStep)) && Joins(s),
                "Midpoint follows the elevation step without moving either endpoint");
            Check(s.StepBack() && s.A == a && s.B == null && s.LaneA == 3 && s.LaneB == 0 &&
                s.Path == null && s.AutoGrade && s.Rise == 0 && s.Bend == 2 && s.Error == "",
                "Back keeps A and bend, clearing the old midpoint height");
            s.Pick(b);
            s.Edit("b+");
            Check(Joins(s) && s.AutoGrade && Near(s.Path.At(s.Path.Length / 2).Z, 0),
                "Re-picking a level road restores automatic elevation");
            s.Edit("defaults");
            Check(s.A == a && s.B == b && s.LaneA == 3 && s.LaneB == 2
                && !s.Straight && s.Bend == 0 && s.Grade == 0 && Joins(s), "Defaults preserve both picks");
            s.Edit("reset");
            Check(s.A == null && s.B == null && s.LaneA == 0 && s.LaneB == 0
                && s.Path == null && s.Error.Length == 0, "Cancel clears both roads and the preview");

            s.Pick(a);
            s.Pick(Highway(4, 200, 0, new float3(200, 0, 0)));
            s.Edit("straight");
            Check(s.LaneA == 2 && s.LaneB == 2 && Joins(s) && Near(s.Path.Length, 200),
                "first-straight preview after cancellation");

            s.Edit("reset");
            s.Edit("loop");
            s.Edit("over");
            s.Edit("radius-5");
            s.Edit("radius-");
            s.Pick(Highway(5, -345, 70, new float3(5, 0, 70)));
            var start = new float3(-36.05f, 0, 29);
            var direction = new float3(0, 0, 100);
            var turn = new Bezier4x3(start, start + direction, start + 2 * direction, start + 3 * direction);
            var edge = new Entity { Index = 6, Version = 1 };
            if (!HighwayLanes.TryFromCurves(edge, start, true, true,
                new[] { new Piece(turn, new float2(0, 1)) }, out var destination, out string error))
                throw new InvalidOperationException(error);
            // The same picks can wrap around an existing crossing or make
            // a new crossover. The first choice should require only two clicks.
            var sweep = new ConnectSession();
            sweep.Pick(s.A);
            var guide = sweep.Candidate(destination);
            Check(!guide.Loop && !guide.Straight && Joins(guide) && guide.Path.Crossing == null &&
                sweep.B == null, "Hover suggests a single return curve");
            sweep.Pick(destination);
            Check(!sweep.Loop && Joins(sweep) && Near(sweep.Path.Length, guide.Path.Length),
                "Click keeps the return guide");
            sweep.Edit("straight");
            Check(sweep.Path == null, "Straight cannot make the long turn");
            sweep.Edit("loop");
            Check(sweep.Path?.Crossing != null && Joins(sweep), "Loop explicitly adds a crossing");
            sweep.Edit("curve");
            var originalGrip = sweep.Path.BendPoint;
            sweep.MoveBend(sweep.Path, -4, 12);
            var placed = sweep.Path.BendPoint;
            Check(Near(placed.X, originalGrip.X + 4 * originalGrip.Ty + 12 * originalGrip.Tx) &&
                Near(placed.Y, originalGrip.Y - 4 * originalGrip.Tx + 12 * originalGrip.Ty) && Joins(sweep),
                "Drag a return bend forward and sideways while holding both contacts");
            sweep.ResetValues();
            Check(Near(sweep.BendAlong, 0) && Near(sweep.Path.BendPoint.X, originalGrip.X) &&
                Near(sweep.Path.BendPoint.Y, originalGrip.Y), "Reset the free bend");
            sweep.Edit("set-bend:-4");
            sweep.Edit("set-bendAlong:12");
            Check(Near(sweep.Path.BendPoint.X, placed.X) && Near(sweep.Path.BendPoint.Y, placed.Y) && Joins(sweep),
                "The two Connect inputs reproduce the same bend as dragging the handle");
            sweep.ResetValues();
            sweep.Edit("bend+");
            Check(sweep.Bend > 0 && sweep.Path?.Crossing == null && Joins(sweep),
                "Manual Curve and Bend preserve the two picks");
            sweep.StepBack();
            sweep.Pick(destination);
            Check(!sweep.Loop && Joins(sweep), "Back and repick keep the selected shape");
            var loopGuide = s.Candidate(destination);
            Check(loopGuide.B == destination && loopGuide.LaneB == 1 && loopGuide.Path == null &&
                loopGuide.Error == "" && s.B == null, "Loop guide waits for actual join angles without changing A");
            s.Pick(destination);
            Check(s.Loop && s.Radius == 45 && Joins(s) && s.Path.Crossing != null &&
                Near(s.Path.Crossing.SecondLevel - s.Path.Crossing.FirstLevel, 8.75), "A loop crosses over itself at fixed picks");
            var before = s.Path.At(s.Path.Crossing.First);
            s.Edit("under");
            var after = s.Path.At(s.Path.Crossing.First);
            Check(Joins(s) && Near(before.X, after.X) && Near(before.Y, after.Y) &&
                Near(s.Path.Crossing.FirstLevel - s.Path.Crossing.SecondLevel, 8.75), "Swapping levels keeps the plan");
            s.Edit("set-clearance:14.25");
            s.Edit("set-rise:1.25");
            Check(s.ByHeight && Near(s.Rise, 1.25) && Near(s.Path.Crossing.SecondLevel, 1.25) &&
                Near(s.Path.Crossing.FirstLevel, 15.5), "Underpass rise is relative to B");
            s.ElevationStep = 1.25;
            s.Edit("clearance+");
            Check(Near(s.Clearance, 15) && Near(s.Path.Crossing.FirstLevel, 16.25), "Clearance snaps to the active elevation step");
            s.Edit("clearance-");
            Check(Near(s.Clearance, 13.75), "Clearance steps back on the same grid");
            s.Edit("set-grade:2.5");
            Check(!s.ByHeight && Near(s.Path.ExitGrade, 0) && Near(s.Path.Crossing.LowerGrade, 2.5),
                "Under holds the chosen grade and eases into B");
            s.Edit("over");
            Check(s.Over && Near(s.Path.EntryGrade, 0) && Near(s.Path.Crossing.LowerGrade, 2.5),
                "Over eases out of A to the chosen grade");
            s.Edit("left");
            Check(!s.Right && Joins(s) && !s.Path.Crossing.Right, "Left loop still crosses");
            s.Edit("right");
            s.Edit("radius+5");
            s.Edit("radius+");
            Check(s.Radius == 51 && Joins(s) && !s.AutoGrade && Near(s.Grade, 2.5),
                "Turn and radius edits retain both lanes and the manual loop grade");
            s.StepBack();
            s.Pick(destination);
            Check(s.AutoGrade && s.Radius == 51 && Near(s.Path.Crossing.LowerGrade, 0),
                "Re-picking a loop destination restores the automatic crossing grade");
            s.Edit("set-grade:2.5");
            s.Edit("gradeAuto");
            Check(s.AutoGrade && !s.AutoRadius && s.Radius == 51 && Near(s.Path.Crossing.LowerGrade, 0),
                "Loop Auto clears just the grade and keeps the chosen radius");
            Check(s.StepBack() && s.StepBack() && !s.StepBack() && s.A == null && s.B == null &&
                s.Loop && s.Radius == 51 && s.MinimumRadius == 0, "Back clears one pick at a time before closing");
            s.Edit("reset");
            Check(!s.Loop && !s.Straight && !s.Over && s.Radius == 51, "Reset clears the explicit Over choice");
            s.Pick(a);
            s.Pick(opposite);
            Check(!s.Loop && Joins(s) && s.Path.Crossing == null, "Default to a simple opposing bend");
            s.Edit("loop");
            Check(s.Loop && Joins(s) && s.AutoRadius && s.Path.Crossing != null,
                "Loop remains available for opposing picks");
            s.FitLoop(new LanePose(0, 0, 0, 1, 0), new LanePose(-312, 312, 0, 0, -1), 0, 0);
            Check(s.Path?.Crossing != null && s.AutoRadius && s.Radius < 150 && s.Path.Length > 800,
                "Large loop automatically fits approaches without a 385 m minimum");
            // Replay the two perpendicular approaches with the additional
            // Draw destination already present on the Plains practice map.
            var approach = new LanePose(360, 100, 0, -1, 0);
            var destinationRoad = new LanePose(672, -212, 0, 0, 1);
            var obstacle = new CrossingCurve(new NativePoint(100, -470, 0), new NativePoint(129, -470, 0),
                new NativePoint(159, -470, 0), new NativePoint(189, -470, 0));
            double FitNearDraw()
            {
                NativeFit fit = null;
                s.FitLoop(approach, destinationRoad, 145, 142, halfWidth: 4,
                    accept: c => NativeFit.TryFit(c, out fit, 5) || NativeFit.TryFit(c, out fit, 3));
                double nearest = double.PositiveInfinity;
                foreach (var c in fit.Segments)
                    nearest = Math.Min(nearest, new CrossingCurve(c.A, c.B, c.C, c.D).Separation(obstacle));
                return nearest;
            }
            double nearest = FitNearDraw();
            double chosen = s.Radius;
            int sequence = s.Revision;
            Check(s.AutoRadius && chosen == LoopSolver.SuggestRadius(Math.Sqrt(2 * 312 * 312), 8) &&
                FitNearDraw() == nearest && chosen == s.Radius && sequence == s.Revision,
                "An extra approach has no effect on the calculated radius or picks");
            s.Edit("slide");
            s.FitLoop(new LanePose(0, 0, 0, 1, 0), new LanePose(60, 0, 0, 1, 0), 35, 200);
            Check(s.Path?.Crossing != null && Near(s.ShiftA, 35) && Near(s.ShiftB, 62.5) &&
                Near(s.Path.At(0).X, -35) && Near(s.Path.At(s.Path.Length).X, 122.5), "Use only available parallel straights");
            var firstPick = s.A;
            var lastPick = s.B;
            double slideRadius = s.Radius;
            Check(s.UseOriginalPicks() && s.HoldingPicks && s.Slide && !s.UseOriginalPicks(),
                "A rejected slide gives the original picks a single retry");
            s.FitLoop(new LanePose(0, 0, 0, 1, 0), new LanePose(60, 0, 0, 1, 0), 35, 200);
            Check(s.A == firstPick && s.B == lastPick && s.ShiftA == 0 && s.ShiftB == 0 &&
                s.Radius == slideRadius && s.Path?.Crossing != null, "Retry retains radius, both selections and direction");
            var fixedCentre = LoopSolver.ArcCentre(s.Path);
            s.MoveCentre(fixedCentre.X + 1, fixedCentre.Y);
            Check(s.HoldingPicks && s.ShiftA == 0 && s.ShiftB == 0, "Centre drag keeps the working contacts");
            s.Edit("fixed");
            var from = s.A.Pose(s.LaneA);
            var to = s.B.Pose(s.LaneB);
            double preferred = LoopSolver.SuggestRadius(Math.Sqrt(Math.Pow(from.X - to.X, 2) + Math.Pow(from.Y - to.Y, 2)), 8);
            s.FitLoop(from, to, 0, 0, halfWidth: 4, accept: candidate => false);
            Check(s.Path != null && s.Radius == preferred && s.AutoRadius && s.MinimumRadius > 4,
                "An unbuildable layout still shows the chosen design without trying other radii");
            s.SetRadius(57.5);
            s.FitLoop(from, to, 0, 0, halfWidth: 4);
            Check(s.Path?.Crossing != null && !s.AutoRadius && Near(s.Radius, 57.5) && Joins(s),
                "Manual radius retains both picks");
            var one = new LanePose(0, 0, 0, 0, 1);
            var two = new LanePose(130, 96, 0, 1, 0);
            var arms = new ConnectSession(fitAtContacts: true);
            arms.Edit("loop");
            arms.Pick(a);
            arms.Pick(opposite);
            void Twin() => arms.FitLoop(new LanePose(0, 0, 0, 1, 0),
                new LanePose(280, 0, 0, 1, 0), 120, 120, halfWidth: 4);
            Twin();
            double ar = arms.Path.Crossing.BendRadius(true), br = arms.Path.Crossing.BendRadius(false);
            Check(ar > 0 && br > 0, "Expected two outside bends");
            arms.Edit("approachA+");
            Twin();
            double ar1 = arms.Path.Crossing.BendRadius(true);
            Check(ar1 > ar && Near(arms.Path.Crossing.BendRadius(false), br), "Independent entry bend step");
            arms.Edit("set-approachB:72.25");
            Twin();
            Check(Near(arms.Path.Crossing.BendRadius(true), ar1) && Near(arms.Path.Crossing.BendRadius(false), 72.25),
                "Independent exit radius");
            arms.Edit("under");
            Twin();
            Check(arms.Path.Crossing.BendEdited(true) && arms.Path.Crossing.BendEdited(false), "Preserve bends on deck swap");
            Check(LoopSolver.TryBendCentre(arms.Path, false, out var centerB, out _), "Missing B grip");
            arms.MoveCentre(centerB.X - 8, centerB.Y, false);
            Twin();
            Check(LoopSolver.TryBendCentre(arms.Path, false, out var shiftedB, out _) &&
                Math.Abs(shiftedB.X - centerB.X + 8) < .001, "Move the B grip");
            arms.Edit("approachBAuto");
            Twin();
            Check(!arms.Path.Crossing.BendEdited(false) && Near(arms.Path.Crossing.BendRadius(false), br) &&
                Near(arms.Path.Crossing.BendRadius(true), ar1), "Return only B to auto");
            arms.Edit("centreAuto");
            Twin();
            Check(!arms.CentreMoved && !arms.Path.Crossing.BendEdited(true), "Recenter both bends");
            arms.MoveCentre(centerB.X - 8, centerB.Y, false);
            Twin();
            Check(arms.CanResetValues, "Dragging a loop approach enables reset");
            // Simulate a hard limit on one coordinate, then drag along it
            // without first walking the mouse back from the rejected point.
            double px = 0, py = 0;
            bool Limit(double x, double y)
            {
                if (y > 3) return false;
                (px, py) = (x, y);
                return true;
            }
            Check(ConnectSession.DragWithin(-9, 100, Limit) && Near(px, -9) && py > 2.94 && py <= 3,
                "A diagonal drag slides along the first limit");
            Check(LoopSolver.TryBendCentre(arms.Path, false, out var initialGrip, out _), "Lost exit grip");
            arms.MoveCentre(initialGrip.X - 700, initialGrip.Y, false);
            Twin();
            Check(LoopSolver.TryBendCentre(arms.Path, false, out var limitGrip, out _) &&
                limitGrip.X < initialGrip.X - 1 && limitGrip.X > initialGrip.X - 699, "Overshoot stops at a reachable bend");
            arms.MoveCentre(limitGrip.X + 2, limitGrip.Y, false);
            Twin();
            Check(LoopSolver.TryBendCentre(arms.Path, false, out var insideGrip, out _) &&
                Near(insideGrip.X, limitGrip.X + 2), "The next stroke moves away from the limit immediately");
            arms.ResetValues();
            Twin();
            Check(!arms.CanResetValues && arms.Loop && arms.A == a && arms.B == opposite &&
                Near(arms.Path.Crossing.BendRadius(false), br), "Loop reset restores the automatic approach and keeps picks");
            var limited = new ConnectSession(fitAtContacts: true) { AutoGradeLimit = 4.5 };
            limited.Edit("loop");
            limited.Edit("over");
            limited.Pick(a);
            limited.Pick(opposite);
            limited.Edit("set-clearance:8.75");
            void Graded() => limited.FitLoop(new LanePose(355, -245, 460, 1, 0),
                new LanePose(355, -91, 460, -1, 0), 80, 80, halfWidth: 4);
            Graded();
            double peak = 0;
            for (int k = 0; k <= limited.Path.Length; ++k) peak = Math.Max(peak, Math.Abs(limited.Path.GradeAt(k)));
            Check(peak > 4 && peak <= 4.5 && limited.AutoRadius && limited.ShiftA == 0 && limited.ShiftB == 0,
                "Leave both endpoints fixed when automatic placement can satisfy a grade limit");
            var firstLoop = limited.Path;
            CheckProjection(firstLoop);
            limited.Edit("set-grade:9");
            Graded();
            Check(Near(limited.Grade,9), "An explicit steep grade stays visible until the user requests a refit");
            limited.Edit("set-radius:61");
            Graded();
            limited.Edit("fitGrade");
            Graded();
            Check(Near(firstLoop.Length, limited.Path.Length) && limited.AutoRadius && limited.A == a && limited.B == opposite &&
                Near(limited.Grade,0) && Near(limited.Clearance,8.75), "Fit to grade resets the bends and grade without losing the picks");
            var deferred = new ConnectSession(fitAtContacts: true);
            deferred.Edit("loop");
            deferred.Edit("set-radius:0.1");
            deferred.Pick(a);
            deferred.Pick(opposite);
            Check(deferred.Path == null && deferred.Radius == .1, "No provisional radius before contact alignment");
            // Two free ends from the loaded Plains test city. Changing
            // vertical clearance used to shift this crossing in plan, even
            // though the displayed automatic radius remained at 53 m.
            var angled = new ConnectSession(fitAtContacts: true);
            angled.Pick(a);
            angled.Pick(opposite);
            angled.SetAnarchy(true);
            angled.Edit("loop");
            angled.Edit("over");
            void FitAngled() => angled.FitLoop(new LanePose(3590, 2809.99951171875, 460.132, 1, 0),
                new LanePose(3610, 2741.999267578125, 460.132, 1, 0), 90, 90, halfWidth: 6,
                accept: c => NativeFit.TryFit(c, out _, 7.5) || NativeFit.TryFit(c, out _, 3));
            FitAngled();
            var reference = angled.Path;
            var at = reference.At(reference.Crossing.First);
            double fixedLimit = LoopSolver.RadiusFloor(6, reference.Crossing.CrossingAngle, angled.Spiral * .01, angled.Eased);
            Check(Near(fixedLimit, 7.01), "Balanced approach fits the full deck at the 7.01 m rim");
            foreach (var change in new[] { "under", "set-clearance:7.5", "set-clearance:8.25", "set-clearance:8.75",
                "set-clearance:10", "set-clearance:8", "set-clearance:14", "set-clearance:16",
                "set-clearance:12", "set-rise:4", "over", "set-grade:0" })
            {
                angled.Edit(change);
                FitAngled();
                var curve = angled.Path;
                Check(curve?.Crossing != null && Near(curve.Crossing.SecondLevel - curve.Crossing.FirstLevel,
                    angled.Over ? angled.Clearance : -angled.Clearance), "Both deck levels after " + change);
                Check(angled.AutoRadius && curve?.Crossing != null && angled.Radius == 53 &&
                    Near(angled.MinimumRadius, fixedLimit) && Near(reference.Length, curve.Length) &&
                    Near(at.X, curve.At(curve.Crossing.First).X) && Near(at.Y, curve.At(curve.Crossing.First).Y) &&
                    Near(curve.Crossing.Clearance, angled.Clearance),
                    $"Keep the crossing fixed while editing {change} (radius {angled.Radius}, min {angled.MinimumRadius}, lengths {reference.Length} and {curve?.Length}, " +
                    $"crossing {at.X}, {at.Y} and {curve?.At(curve.Crossing.First).X}, {curve?.At(curve.Crossing.First).Y}, clearance {curve?.Crossing?.Clearance}/{angled.Clearance})");
            }
            foreach (var change in new[] { "set-grade:9", "set-grade:0", "approachA+", "approachB+", "centreAuto" })
            {
                angled.Edit(change);
                FitAngled();
                var crossing = angled.Path?.Crossing;
                Check(crossing != null &&
                    Near(crossing.BendRadius(true), change == "approachA+" || change == "approachB+" ? 41 : 40) &&
                    Near(crossing.BendRadius(false), change == "approachB+" ? 41 : 40) &&
                    Near(angled.Grade, change == "set-grade:9" ? 9 : 0),
                    "Independent bend edits on saved approach " + change);
            }
            NearbyLoops(a, opposite);
            // Fixed ends 27.76 m apart on a 14 m road. Previously all
            // shortlisted curves had an extra crossing, yet specifying
            // the other turn by hand worked. Check both mirror images.
            foreach (int sign in new[] { -1, 1 })
            {
                var close = new ConnectSession(fitAtContacts: true);
                close.Pick(a);
                close.Pick(opposite);
                close.Edit("loop");
                close.Edit("g3");
                double entry = sign * -1.96185688703043, exit = sign * 1.72414655287304;
                var p = new LanePose(0, 0, 0, Math.Cos(entry), Math.Sin(entry));
                var q = new LanePose(-14.6601163757314, sign * -23.5735576150816, 5.30898305369028,
                    Math.Cos(exit), Math.Sin(exit));
                bool FitClose()
                {
                    ConnectPath accepted = null;
                    bool Accept(ConnectPath test)
                    {
                        if (accepted != null) throw new InvalidOperationException("Replaced an accepted loop.");
                        if (!NativeFit.TryFit(test, out _, 3) && !NativeFit.TryTightLoop(test, out _)) return false;
                        accepted = test;
                        return true;
                    }
                    close.FitLoop(p, q, 0, 0, halfWidth: 7, accept: Accept);
                    return accepted != null && ReferenceEquals(close.Path, accepted) &&
                        Matches(p, accepted.At(0)) && Matches(q, accepted.At(accepted.Length));
                }
                double expected = LoopSolver.SuggestRadius(Math.Sqrt(q.X * q.X + q.Y * q.Y), 14);
                Check(FitClose() && close.AutoRadius && close.Radius == expected
                    && close.ShiftA == 0 && close.ShiftB == 0, "Automatic loop between close ends, mirror " + sign);
                var crossing = close.Path.Crossing;
                var centre = close.Path.At(crossing.First);
                close.Edit("set-radius:0");
                Check(FitClose() && close.Radius == close.MinimumRadius && close.Right == crossing.Right &&
                    Near(centre.X, close.Path.At(close.Path.Crossing.First).X) &&
                    Near(centre.Y, close.Path.At(close.Path.Crossing.First).Y),
                    "Close ends keep the crossing at the radius limit, mirror " + sign);
                int atLimit = close.Revision;
                close.Edit("radius-");
                Check(close.Path != null && close.Revision == atLimit, "Repeated decrease keeps the close loop, mirror " + sign);
            }
            foreach (double half in new double[] { 3, 4, 8, 12 })
            {
                s.Edit("autoRadius");
                s.FitLoop(one, two, 0, 0, halfWidth: half);
                double limit = s.MinimumRadius;
                deferred.FitLoop(one, two, 0, 0, halfWidth: half);
                Check(deferred.Radius == limit && deferred.MinimumRadius == limit &&
                    deferred.Path.Pieces.Count == 5, "Changing width at the floor keeps the same crossing");
                deferred.Edit("set-radius:0.01");
                Check(deferred.Path != null && deferred.Radius == limit, "Repeated drag below limit keeps the preview");
                s.Edit("set-radius:0.01");
                s.FitLoop(one, two, 0, 0, halfWidth: half);
                Check(s.Path?.Crossing != null && Near(s.Radius, limit) && s.MinimumRadius == limit &&
                    limit > half && s.Path.Pieces.Count == 5, "Minimum radius and straight approaches at width " + half * 2);
                int stopped = s.Revision;
                s.Edit("radius-");
                Check(s.Revision == stopped && s.Radius == limit && s.Path != null, "Decreasing at the limit leaves the preview in place");
            }
            s.SetAnarchy(true);
            s.Edit("set-clearance:0.5");
            Check(!s.TryWiderBranch(), "Anarchy keeps a tangent at free ends");
            Check(s.A == a && s.B == opposite && s.Angle == 0 && s.Path?.Crossing != null && s.Clearance == .5,
                "Anarchy supports low crossings and a tangent join");
            s.Edit("set-angle:0");
            s.Edit("angle+");
            Check(s.Angle == .5 && !s.TryWiderBranch(), "A tangent join is editable");
            s.Edit("angleAuto");
            s.SetAnarchy(false);
            Check(s.Angle == 6 && s.Path?.Crossing != null && Near(s.Clearance, .5) && s.A == a && s.B == opposite,
                "Let the game check the same low crossing when Anarchy changes");
            s.Edit("set-clearance:12");
            Check(s.TryWiderBranch() && s.Angle == 8 && s.TryWiderBranch() && s.Angle == 10 &&
                !s.TryWiderBranch() && s.A == a && s.B == opposite && !s.JoinAngle.HasValue,
                "Automatic loop retries are bounded and retain both picks");
            s.Edit("set-angle:6");
            Check(!s.TryWiderBranch() && s.Angle == 6, "A manual fork angle stays fixed after a rejection");
            s.Edit("angleAuto");
            Check(s.Angle == 6, "Returning to automatic angles starts with a shallow fork");
            s.SetRadius(401.25);
            Check(!s.AutoRadius && Near(s.Radius, 401.25), "Manual radius accepts fractions above 150 m");
            s.Reset();
            s.Pick(a);
            s.Pick(b);
            s.Edit("set-grade:2.13");
            s.Edit("grade+");
            Check(s.Grade == 2.5, "Increase snaps to next half percent");
            s.Edit("set-grade:-2,13");
            s.Edit("grade-");
            Check(s.Grade == -2.5, "Decrease snaps to negative half percent");
            s.Edit("set-rise:3.25");
            s.Edit("set-bend:-11.45");
            Check(s.ByHeight && Near(s.Path.At(s.Path.Length * .5).Z, 3.25) && Joins(s),
                "Entered rise stays fixed through a change of length");
            double held = s.Grade;
            s.Edit("byGrade");
            s.Edit("set-grade:NaN");
            s.Edit("set-grade:Infinity");
            s.Edit("set-grade:1,2.3");
            Check(!s.ByHeight && Near(s.Grade, held) && Near(s.Path.At(s.Path.Length * .5).Z, 3.25),
                "Changing units preserves the shape and rejects malformed input");
        }
    }
}
