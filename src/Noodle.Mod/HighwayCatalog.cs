using System;
using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Noodle.Core;
using Unity.Collections;
using Unity.Entities;
using Flags = Game.Prefabs.RoadFlags;

namespace Noodle.Mod
{
    // One entry per unlocked road, track or path. Counts describe the actual
    // normal cross-section, never a guess from the display name. This also
    // works for Road Builder designs that have never been placed in the city.
    internal sealed class HighwayCatalog
    {
        internal sealed class Entry
        {
            internal Entity Prefab;
            internal int Index, Lanes, Back;
            internal bool Reverse, Standard, Highway, Custom, RegularStreet, RoadBuilder;
            internal TrackTypes Track;
            internal bool Rail => Track != TrackTypes.None;
            internal bool Path, CycleOnly;
            internal bool Road => !Path && !Rail;
            internal bool AutomaticRoad => Road && (Highway || RegularStreet || RoadBuilder);
            internal int Group => Path ? 4 : Rail ? 3 : Highway ? 1 : 2;
            internal bool Matches(HighwaySection section) => section.Track == Track && section.Path == Path;
            internal string Name, PrefabName;
            internal float Width, Speed;
            internal float[] Offsets, ForwardOffsets, BackwardOffsets;
            internal float[] DrivingOffsets => Reverse ? BackwardOffsets : ForwardOffsets;
            // Physical running lines, including a shared line just once.
            internal float OuterTrack(bool right, bool reverse) =>
                (reverse ? -1 : 1) * Offsets[right != reverse ? Offsets.Length - 1 : 0];
            // Offsets are measured to the driver's right in each direction.
            // The line between opposing lanes can be off the prefab centre
            // on an asymmetric road. Shoulder widths need not match, either.
            internal float Median(bool reverse)
            {
                var f = ForwardOffsets;
                var b = BackwardOffsets;
                bool keepRight = f[0] > -b[0];
                float middle = keepRight ? f[0] - b[0] : f[f.Length - 1] - b[b.Length - 1];
                return middle * (reverse ? -.5f : .5f);
            }

            internal double ShiftFrom(Entry before, float width, bool beforeReverse, bool reverse, bool right) =>
                Back > 0 && before?.Back > 0 ? before.Median(beforeReverse) - Median(reverse) :
                    ParallelFork.ThroughOffset(width, Width, right);
            internal bool Fits(int forward, int back) =>
                (Lanes == forward && Back == back) || (back > 0 && Back == forward && Lanes == back);

            // Orient an asymmetric road to preserve the opposite direction.
            internal Entry Facing(int forward, int back)
            {
                if (!Fits(forward, back)) return null;
                return Oriented(Lanes == forward ? Reverse : !Reverse);
            }

            internal Entry Oriented(bool reverse)
            {
                if (Reverse == reverse) return this;
                var copy = (Entry)MemberwiseClone();
                copy.Lanes = Back;
                copy.Back = Lanes;
                copy.Reverse = !Reverse;
                return copy;
            }
        }

        private readonly List<Entry> entries = new List<Entry>();
        internal IReadOnlyList<Entry> Entries => entries;
        internal string[] Names { get; private set; } = Array.Empty<string>();
        internal int[] Counts { get; private set; } = Array.Empty<int>();
        internal int[] BackCounts { get; private set; } = Array.Empty<int>();
        internal int[] Groups { get; private set; } = Array.Empty<int>();
        internal int[] TrackKinds { get; private set; } = Array.Empty<int>();
        internal int[] TrackCounts { get; private set; } = Array.Empty<int>();
        internal bool[] Custom { get; private set; } = Array.Empty<bool>();
        internal float[] Widths { get; private set; } = Array.Empty<float>();
        internal int[] Standard { get; private set; } = new int[5];
        internal Entry At(int index) => index > 0 && index <= entries.Count ? entries[index - 1] : null;
        internal Entry RampRecommendation => Stock(1) ?? entries.Find(e => e.Highway && e.Lanes == 1 && e.Back == 0);
        internal Entry PavementPath { get; private set; }

        // Store only player overrides, keyed by the permanent prefab name.
        // Catalogue order, translated titles and temporarily missing mods can
        // all change without losing a star or bringing a removed one back.
        private static HashSet<string> Overrides(string saved) =>
            new HashSet<string>((saved ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));

        internal bool[] Favourites(string saved)
        {
            var changes = Overrides(saved);
            var ramp = RampRecommendation;
            var result = new bool[entries.Count + 1];
            foreach (var item in entries)
            {
                bool initial = item == ramp || item == PavementPath ||
                    item.Rail && !item.Custom && item.Back > 0 && item.Offsets.Length == 1;
                result[item.Index] = initial != changes.Contains(Uri.EscapeDataString(item.PrefabName));
            }
            return result;
        }

        internal string ToggleFavourite(string saved, int index)
        {
            var entry = At(index);
            if (entry == null) return saved;
            var changes = Overrides(saved);
            string key = Uri.EscapeDataString(entry.PrefabName);
            if (!changes.Add(key)) changes.Remove(key);
            return string.Join("|", changes);
        }

        // Match the actual prefab. A tie keeps A, including custom roads.
        // Count both directions so a two-way street is compared by its
        // whole cross-section. A two-way connector also needs a return lane
        // at each open end.
        internal static Entry Match(Entry a, Entry b, HighwayLanes start, HighwayLanes end)
        {
            if (a == null || b == null || a == b) return a ?? b;
            if (a.Back == 0 && b.Back > 0 && start?.Along == false) return a;
            if (b.Back == 0 && a.Back > 0 && end?.Along == false) return b;
            return b.Lanes + b.Back < a.Lanes + a.Back ? b : a;
        }

        internal Entry AutoConnector(ConnectSession session, Entry source, Entry target)
        {
            var a = session.A;
            var b = session.B;
            var change = a?.ChangedLanes > 0 ? a.Transition : b?.ChangedLanes > 0 ? b.Transition : null;
            if (change != null)
                return Variant(change.Wide.Type, change.Offsets.Length - change.Through, 0);
            // A return ramp can remain beside a severed highway. Continue
            // the two-way main road even when the other pick is one-way.
            if (a?.RoundStub == true && source?.Back > 0) return source;
            if (b?.RoundStub == true && target?.Back > 0) return target;
            // A one-way connector uses only the selected direction of the
            // two-way road. Prefer its narrower count in either pick order.
            if (source?.Road == true && target?.Road == true && (source.Back == 0) != (target.Back == 0))
            {
                var oneWay = source.Back == 0 ? source : target;
                int lanes = Math.Min(a.Count, b.Count);
                return lanes == oneWay.Lanes ? oneWay : Variant(oneWay.Prefab, lanes, 0) ?? oneWay;
            }
            return Match(source, target, a, b);
        }

        internal Entry Connector(ConnectSession session, Entry source, Entry target)
        {
            var a = session.A;
            var b = session.B;
            var entry = At(session.ConnectorChoice(source, target)) ?? AutoConnector(session, source, target);
            if (entry == null || entry.Back == 0 || entry.Lanes == entry.Back) return entry;
            // The catalog puts the larger direction first. If only B matches
            // the chosen street, preserve its direction of travel at the join.
            var atA = a == null ? null : entry.Facing(a.Count, a.Opposite);
            return atA ?? (b == null ? null : entry.Facing(b.Count, b.Opposite)) ?? entry;
        }
        internal Entry Find(Entity prefab) => entries.Find(e => e.Prefab == prefab);
        internal Entry PathVariant(Entity source, int choice, bool merge = false)
        {
            var entry = choice == 0 ? Find(source) : At(choice);
            if (entry?.Path != true) return null;
            if (!merge || entry.Back != 0) return entry;
            // Opposing dedicated cycle paths need a two-way cycleway on
            // the shared stem. Never replace them with a sidewalk.
            if (choice != 0) return null;
            return entries.Find(p => p.CycleOnly && p.Back > 0 && !p.Custom) ??
                entries.Find(p => p.CycleOnly && p.Back > 0);
        }
        internal Entry Stock(int lanes) => lanes >= 1 && lanes <= Standard.Length ? At(Standard[lanes - 1]) : null;

        // An explicit pick or a snapped end can be any network, including a
        // port gate. Without either, use the same streets as lane matching.
        internal Entry DrawType(Entity choice, Entity source)
        {
            if (choice != Entity.Null && Find(choice) is Entry selected) return selected;
            if (source != Entity.Null && Find(source) is Entry snapped) return snapped;
            return Stock(2) ?? Stock(1) ??
                entries.Find(e => e.RegularStreet && e.Lanes == 1 && e.Back == 1) ??
                entries.Find(e => e.AutomaticRoad || e.Custom || !e.Road);
        }

        internal Entry TrackChange(ConnectSession session, bool outgoing, Entry branch, int sign)
        {
            var point = outgoing ? session.A : session.B;
            var other = outgoing ? session.B : session.A;
            bool approach = false;
            // At an existing change of width, each arm can offer different
            // choices. Use the same bearing as the preview for the picker.
            if (point?.TrackApproach != null && point.TrackApproach.Type != point.Departure.Type && other != null)
            {
                var host = point.Pose(outgoing ? session.LaneA : session.LaneB);
                var target = other.Pose(outgoing ? session.LaneB : session.LaneA);
                var heading = session.BranchHeading(outgoing, host, target, !session.Loop && !session.Straight,
                    session.CanFlipCurve(outgoing, branch));
                approach = point.ChangeTrackApproach(host, heading, outgoing, sign);
            }
            return TrackChange(point, branch, sign, approach);
        }

        internal Entry TrackChange(HighwayLanes point, Entry branch, int sign, bool approach = false)
        {
            if (point?.Rail != true || !point.CanChangeLanes || branch?.Track != point.Track) return null;
            var arm = approach ? point.TrackApproach : point.Departure;
            var host = Find(arm?.Type ?? point.SectionType);
            return host == null ? null : TrackLayout(host, Math.Sign(sign) * branch.Offsets.Length);
        }

        // Keep the host's travel directions when a double line narrows
        // to one shared track. Prefer stock assets for an automatic change.
        internal Entry TrackLayout(Entry source, int change)
        {
            if (change == 0) return source;
            var count = source.Offsets.Length + change;
            Entry best = null;
            foreach (var item in entries)
            {
                if (item.Track != source.Track || item.Offsets.Length != count ||
                    (item.Back > 0) != (source.Back > 0)) continue;
                if (best == null || best.Custom && !item.Custom) best = item;
            }
            return best;
        }

        // Count physical lines, not directions. Two doubles can merge into
        // four running lines, or share a double if that is all the city has.
        internal Entry MergeTrack(Entry first, Entry second, int choice)
        {
            if (first?.Rail != true || second?.Track != first.Track) return null;
            if (choice != 0)
            {
                var selected = At(choice);
                return selected?.Track == first.Track && selected.Back > 0 ? selected : null;
            }
            var shared = first.Back > 0 ? first : second.Back > 0 ? second : null;
            if (shared != null)
            {
                var combined = TrackLayout(shared, (shared == first ? second : first).Offsets.Length);
                if (combined != null) return combined;
            }
            return TrackVariant(first.Track, true, 0) ?? shared;
        }

        // Prefer a double track when bringing two one-way lines together.
        internal Entry TrackVariant(TrackTypes family, bool twoWay, int choice)
        {
            bool Matches(Entry type) => type != null && type.Track == family && type.Lanes == 1 &&
                type.Back == (twoWay ? 1 : 0);
            if (!TrackGeometry.Supported(family)) return null;
            if (choice != 0) return Matches(At(choice)) ? At(choice) : null;
            Entry best = null;
            foreach (var entry in entries)
            {
                if (!Matches(entry)) continue;
                if (best == null || best.Custom && !entry.Custom || best.Custom == entry.Custom &&
                    entry.Offsets.Length > best.Offsets.Length) best = entry;
            }
            return best;
        }

        // Match stable prefab IDs, never translated display names. Gates,
        // quays and dedicated parking roads can have identical lane counts
        // and even a closer width or speed than the street we want.
        internal static bool IsRegularStreet(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            int split = id.IndexOf(" - ", StringComparison.Ordinal);
            if (split >= 0)
            {
                if (!id.EndsWith(" lane", StringComparison.Ordinal) &&
                    !id.EndsWith(" lanes", StringComparison.Ordinal)) return false;
                id = id.Substring(0, split);
            }
            int space = id.IndexOf(' ');
            if (space <= 0) return false;
            string size = id.Substring(0, space);
            if (size != "Small" && size != "Medium" && size != "Large" && size != "XL") return false;
            string kind = id.Substring(space + 1);
            return kind == "Road" || kind == "Road Oneway" || kind == "Road Asymmetric" || kind == "Road Divided";
        }

        // Only select a compatible family automatically. Explicit choices may
        // cross families, but they must retain the requested traffic pattern.
        internal Entry Variant(Entity source, int lanes, int back, int choice = 0)
        {
            if (choice != 0) return At(choice)?.Road == true ? At(choice).Facing(lanes, back) : null;
            var prior = Find(source);
            if (prior?.Road != true) return null;
            if (prior.Fits(lanes, back)) return prior.Facing(lanes, back);
            if (back == 0 && prior.Highway && !prior.Custom && Stock(lanes) != null) return Stock(lanes);
            return AutomaticVariant(entries, prior, lanes, back);
        }

        internal static Entry AutomaticVariant(IReadOnlyList<Entry> options, Entry prior, int lanes, int back)
        {
            float best = float.PositiveInfinity;
            Entry match = null;
            for (int i = 0; i < options.Count; i++)
            {
                var item = options[i];
                if (!item.AutomaticRoad || item.Highway != prior.Highway || !item.Fits(lanes, back)) continue;
                float score = (item.Custom == prior.Custom ? 0 : 4) + Math.Abs(item.Speed - prior.Speed) * 3 +
                    Math.Abs(item.Width - prior.Width - (lanes + back - prior.Lanes - prior.Back) * 4);
                if (score >= best) continue;
                best = score;
                match = item;
            }
            return match?.Facing(lanes, back);
        }

        internal static bool Available(EntityManager em, Entity prefab, bool includeTracks = false) =>
            em.Exists(prefab) && !em.HasComponent<Game.Common.Deleted>(prefab) &&
            em.HasComponent<PlaceableNetData>(prefab) &&
            (em.HasComponent<RoadData>(prefab) || em.HasComponent<PathwayData>(prefab) ||
             includeTracks && em.HasComponent<TrackData>(prefab)) &&
            em.HasComponent<NetGeometryData>(prefab) &&
            (!em.HasComponent<Locked>(prefab) || !em.IsComponentEnabled<Locked>(prefab));

        private static string DisplayName(string id, bool highway, bool custom, bool path = false)
        {
            var locale = Game.SceneFlow.GameManager.instance.localizationManager.activeDictionary;
            if (locale != null && locale.TryGetValue("Assets.NAME[" + id + "]", out var title) &&
                !string.IsNullOrWhiteSpace(title) && title != id) return title.Trim();
            if (!string.IsNullOrWhiteSpace(id) && !Guid.TryParse(id, out _) && (!custom || id.Length < 55)) return id;
            return path ? "Custom path" : highway ? "Custom highway" : "Custom road";
        }

        internal void Refresh(EntityManager em, PrefabSystem prefabs, EntityQuery roads,
            BufferLookup<NetSubSection> subSections, BufferLookup<NetSectionPiece> sectionPieces,
            ComponentLookup<NetPieceData> pieceData, ComponentLookup<NetVertexMatchData> matches, bool leftHand)
        {
            entries.Clear();
            PavementPath = null;
            using (var list = roads.ToEntityArray(Allocator.Temp))
            using (var pieces = new NativeList<NetCompositionPiece>(Allocator.Temp))
            {
                foreach (var p in list)
                {
                    if (!Available(em, p, true) || !em.HasBuffer<NetGeometrySection>(p) ||
                        !prefabs.TryGetPrefab<NetGeometryPrefab>(p, out var asset)) continue;
                    bool roadBuilder = asset.GetType().FullName == "RoadBuilder.Domain.Prefabs.RoadBuilderPrefab";
                    if (roadBuilder && RoadBuilderLayout.Discarded(asset)) continue;
                    bool path = em.HasComponent<PathwayData>(p);
                    bool rail = !path && !em.HasComponent<RoadData>(p);
                    var road = rail || path ? default : em.GetComponentData<RoadData>(p);
                    var track = rail ? em.GetComponentData<TrackData>(p) : default;
                    // Station and building pieces can be placeable, too.
                    if ((rail || path) && (!em.HasComponent<UIObjectData>(p) ||
                        em.GetComponentData<UIObjectData>(p).m_Group == Entity.Null)) continue;
                    if (path ? !(asset is PathwayPrefab) : rail ? !(asset is TrackPrefab) ||
                        !TrackGeometry.Supported(track.m_TrackType) : !(asset is RoadPrefab)) continue;
                    bool highway = !rail && !path && (road.m_Flags & Flags.UseHighwayRules) != 0;
                    var data = em.GetComponentData<NetGeometryData>(p);
                    if ((data.m_Flags & (GeometryFlags.RequireElevated | GeometryFlags.Marker | GeometryFlags.OnWater)) != 0 ||
                        !(data.m_DefaultWidth > 0)) continue;
                    var name = prefabs.GetPrefabName(p);
                    pieces.Clear();
                    NetCompositionHelpers.GetCompositionPieces(pieces, em.GetBuffer<NetGeometrySection>(p, true).AsNativeArray(),
                        HighwaySection.TrafficSide(data.m_Flags, leftHand), subSections, sectionPieces);
                    // Raw section offsets are relative to each individual
                    // piece. Lay them out first so the aiming preview shows
                    // the built road's lane spacing, shoulders and median.
                    var layout = new NetCompositionData();
                    NetCompositionHelpers.CalculateCompositionData(ref layout, pieces.AsArray(), pieceData, matches);
                    int forward = 0, backward = 0;
                    bool walking = false;
                    var offsets = new List<float>();
                    var forwardOffsets = new List<float>();
                    var backwardOffsets = new List<float>();
                    foreach (var piece in pieces)
                    {
                        if (!em.HasBuffer<NetPieceLane>(piece.m_Piece)) continue;
                        bool invert = (piece.m_SectionFlags & NetSectionFlags.Invert) != 0;
                        bool flip = (piece.m_SectionFlags & NetSectionFlags.FlipLanes) != 0;
                        foreach (var lane in em.GetBuffer<NetPieceLane>(piece.m_Piece, true))
                        {
                            if (!em.HasComponent<NetLaneData>(lane.m_Lane)) continue;
                            var laneFlags = em.GetComponentData<NetLaneData>(lane.m_Lane).m_Flags | lane.m_ExtraFlags;
                            if ((laneFlags & (LaneFlags.Master | LaneFlags.Secondary | LaneFlags.Virtual)) != 0) continue;
                            if (path)
                            {
                                if ((laneFlags & LaneFlags.Pedestrian) != 0)
                                {
                                    walking = true;
                                    laneFlags |= LaneFlags.Twoway;
                                }
                                else if (!Pathway.IsCycleLane(em, lane.m_Lane)) continue;
                            }
                            else if (rail)
                            {
                                if (!em.HasComponent<TrackLaneData>(lane.m_Lane) ||
                                    (em.GetComponentData<TrackLaneData>(lane.m_Lane).m_TrackTypes & track.m_TrackType) == 0) continue;
                            }
                            else
                            {
                                if (!em.HasComponent<CarLaneData>(lane.m_Lane) || (laneFlags & (LaneFlags.Parking |
                                    LaneFlags.BicyclesOnly | LaneFlags.PublicOnly | LaneFlags.Twoway)) != 0) continue;
                                if (!HighwayLanes.AllowsPersonalCars(em.GetComponentData<CarLaneData>(lane.m_Lane))) continue;
                            }
                            float x = piece.m_Offset.x + (invert ? -lane.m_Position.x : lane.m_Position.x);
                            // A bidirectional single track has one physical
                            // centreline but serves both travel directions.
                            bool shared = (laneFlags & LaneFlags.Twoway) != 0;
                            bool backLane = invert != flip || (laneFlags & LaneFlags.Invert) != 0;
                            if (shared || backLane)
                            { ++backward; backwardOffsets.Add(-x); }
                            if (shared || !backLane) { ++forward; forwardOffsets.Add(x); }
                            offsets.Add(x);
                        }
                    }
                    if (path)
                    {
                        // Target the whole path, retaining the travel direction
                        // on a dedicated one-way cycleway.
                        bool both = forward > 0 && backward > 0 || forward + backward == 0;
                        var pathEntry = new Entry { Prefab = p, PrefabName = name, Path = true, Lanes = 1, Back = both ? 1 : 0,
                            Reverse = forward == 0 && backward > 0, CycleOnly = !walking && forward + backward > 0,
                            Width = data.m_DefaultWidth, Name = DisplayName(name, false, !asset.isBuiltin, true),
                            Custom = !asset.isBuiltin, Speed = em.GetComponentData<PathwayData>(p).m_SpeedLimit,
                            ForwardOffsets = new[] { 0f }, BackwardOffsets = new[] { 0f }, Offsets = new[] { 0f } };
                        entries.Add(pathEntry);
                        if (name == "PedestrianPathWide01") PavementPath = pathEntry;
                        continue;
                    }
                    if (forward + backward == 0 || Math.Max(forward, backward) > DesignValue.MaxLanes) continue;
                    bool reverse = backward > forward;
                    int count = Math.Max(forward, backward), back = Math.Min(forward, backward);
                    var stock = back == 0 && name == $"Highway Oneway - {count} lane" + (count == 1 ? "" : "s");
                    bool custom = !asset.isBuiltin && !stock;
                    // A newly registered Road Builder asset can reach the
                    // picker before its localised name has been published.
                    var config = roadBuilder ? asset.GetType().GetProperty("Config")?.GetValue(asset) : null;
                    var title = config?.GetType().GetProperty("Name")?.GetValue(config) as string;
                    offsets.Sort();
                    forwardOffsets.Sort();
                    backwardOffsets.Sort();
                    entries.Add(new Entry { Prefab = p, PrefabName = name, Lanes = count, Back = back, Standard = stock,
                        Name = string.IsNullOrWhiteSpace(title) ? DisplayName(name, highway, custom) : title.Trim(),
                        Width = data.m_DefaultWidth, Reverse = reverse,
                        ForwardOffsets = forwardOffsets.ToArray(), BackwardOffsets = backwardOffsets.ToArray(),
                        Highway = highway, Custom = custom, Track = track.m_TrackType,
                        RoadBuilder = roadBuilder,
                        RegularStreet = !rail && !highway && !custom && IsRegularStreet(name),
                        Speed = rail ? track.m_SpeedLimit : road.m_SpeedLimit, Offsets = offsets.ToArray() });
                }
            }
            entries.Sort((x, y) => x.Group != y.Group ? x.Group.CompareTo(y.Group) :
                x.Track != y.Track ? x.Track.CompareTo(y.Track) :
                x.Back != y.Back ? x.Back.CompareTo(y.Back) :
                x.Lanes != y.Lanes ? x.Lanes.CompareTo(y.Lanes) :
                x.Standard != y.Standard ? y.Standard.CompareTo(x.Standard) : string.CompareOrdinal(x.Name, y.Name));
            Names = new string[entries.Count + 1];
            Counts = new int[Names.Length];
            BackCounts = new int[Names.Length];
            Groups = new int[Names.Length];
            TrackKinds = new int[Names.Length];
            TrackCounts = new int[Names.Length];
            Custom = new bool[Names.Length];
            Widths = new float[Names.Length];
            Standard = new int[5];
            Names[0] = "Auto";
            var occurrences = new Dictionary<string, int>();
            for (int i = 1; i < Names.Length; ++i)
            {
                var item = entries[i - 1];
                item.Index = i;
                occurrences.TryGetValue(item.Name, out int number);
                occurrences[item.Name] = number + 1;
                if (number > 0) item.Name += " (" + (number + 1) + ")";
                Names[i] = item.Name;
                Counts[i] = item.Lanes;
                BackCounts[i] = item.Back;
                Widths[i] = item.Width;
                Groups[i] = item.Group;
                TrackKinds[i] = (int)item.Track;
                TrackCounts[i] = item.Rail ? item.Offsets.Length : 0;
                Custom[i] = item.Custom;
                if (item.Standard && item.Lanes <= Standard.Length) Standard[item.Lanes - 1] = i;
            }
        }
    }
}
