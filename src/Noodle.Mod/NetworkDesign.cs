using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class NetworkDesign
    {
        internal WorkMode Mode { get; private set; }
        internal bool Active => Mode != WorkMode.Connect;
        internal HighwayPick Pick { get; private set; }
        internal bool EditingRun => Mode == WorkMode.Smooth || Mode == WorkMode.Slope || CopyBeside;
        internal bool Pair => EditingRun || Mode == WorkMode.Merge;
        internal bool AwaitingEnd => Pair && Pick != null && EndPick == null;
        internal bool Placing => Mode == WorkMode.Move && Pick != null && !Placed;
        internal bool Placed { get; private set; }
        internal HighwayPick EndPick { get; private set; }
        internal RoadRun Chain;
        private const double DefaultSmoothing = 160, DefaultStiffness = 45;
        internal double Reach, Bend, Smoothing = DefaultSmoothing, ElevationStep = 10;
        internal bool Spread = true, EvenGrade, Eased;
        internal bool Right, ByHeight, Anarchy, Entry;
        internal double Run, Taper, Gap, Grade, Rise;
        internal int SplitLanes = 1, FirstChoice, SecondChoice;
        internal HighwayCatalog.Entry First, Second, Wider;
        // Widen the common side of the junction (+1), keep shared lanes
        // (0), or narrow the through arm (-1). Null balances automatically.
        internal int? RampChange;
        internal int LaneAction { get; private set; }
        internal int CommonCount => (Pick?.Out ?? 0) + (LaneAction > 0 ? SplitLanes : 0);
        internal int ThroughCount => (Pick?.Out ?? 0) - (LaneAction < 0 ? SplitLanes : 0);
        internal bool ParentReversed => LaneAction > 0 && Wider != null ? Wider.Reverse != Entry : !Pick.FromEnd;
        internal int RampLimit => Pick == null ? 1 : Pick.SharedRamp ? Pick.Out : RampChange > 0 ? 31 - Pick.Out :
            RampChange < 0 ? Math.Max(1, Pick.Out - 1) : Pick.Out;
        internal double FirstOffset, SecondOffset;
        internal double RampAngle { get; private set; }
        private void SetBearing(double angle) =>
            Bearing = Mode == WorkMode.Divide ? Math.Max(-90, Math.Min(90, angle)) : angle;
        internal bool TangentRamp;
        private double chosenGap, chosenAngle;
        private void SetRampAngle(double angle)
        {
            if (Mode != WorkMode.Split) return;
            RampAngle = Math.Max(0, Math.Min(90, angle));
            if (RampAngle > 0) TangentRamp = false;
        }
        internal double GapFloor, TangentGap;
        private void SetGap(double value)
        {
            TangentRamp = false;
            Gap = Math.Max(GapFloor, value);
        }
        internal List<Bezier4x3> RampGuides;
        internal float3 RampCentre;
        internal float Along, Across, Height;
        internal string Message = "";
        internal ConnectPath Path, Other;
        internal float3 Target => AtOffset(Along, Across);
        private float3 AtOffset(float along, float across) => Pick.Position + Offset(Pick.Direction, along) +
            Offset(MathUtils.Right(Pick.Direction), across) + new float3(0, Height, 0);
        internal int SecondPart, FirstPart;
        internal double Mark;
        private static float3 Offset(float2 d, float amount) => new float3(d.x * amount, 0, d.y * amount);

        internal void Switch(WorkMode mode)
        {
            Entry = false;
            Mode = mode;
            Clear();
            Defaults();
        }

        private bool PairedArms => Mode == WorkMode.Divide || Mode == WorkMode.Merge;
        private double DefaultRun => PairedArms ? 62 : 76;
        private double DefaultTaper => PairedArms ? 128 : 72;
        private double DefaultGap => PairedArms ? 18 : CopyBeside ? 4 : 9;
        private bool DefaultRight => CopyBeside || Pick?.Right != false;
        private int DefaultSplitLanes => Mode == WorkMode.Split && Pick?.Transition != null && !Pick.SharedRamp
            ? Math.Max(1, Pick.Out - Pick.Transition.Through) : 1;

        internal bool CanResetValues => Mode switch
        {
            WorkMode.Move => !Spread || Whole || Stiffness != DefaultStiffness || Adjusting ||
                Along != 0 || Across != 0 || Height != 0 || CanMark && Sharp != Corners.Contains(Pick.Node),
            WorkMode.Smooth => Smoothing != DefaultSmoothing || Bend != 0 || EvenGrade,
            WorkMode.Slope => SlopeMode != SlopeShape.Between || Ease.HasValue || SlideNodes || LimitHeight,
            WorkMode.Parallel => Gap != DefaultGap || Right != DefaultRight || FlipCopy,
            WorkMode.Split => ArmValuesChanged || Gap != DefaultGap || Right != DefaultRight ||
                TangentRamp || RampAngle != 0 || RampChange.HasValue || SecondChoice == 0 && SplitLanes != DefaultSplitLanes,
            WorkMode.Divide => ArmValuesChanged || Gap != DefaultGap,
            WorkMode.Merge => ArmValuesChanged,
            _ => false
        };

        private bool ArmValuesChanged => Run != DefaultRun || Taper != DefaultTaper || Bearing != 0 ||
            Across != 0 || ByHeight || Grade != 0;

        private void Defaults(bool keepSelection = false)
        {
            ResetSlope();
            if (!keepSelection)
            {
                Reach = 0;
                Eased = false;
                FirstChoice = SecondChoice = 0;
            }
            Stiffness = DefaultStiffness;
            Whole = EvenGrade = false;
            Spread = true;
            Smoothing = DefaultSmoothing;
            Bearing = Bend = 0;
            Run = DefaultRun;
            Taper = DefaultTaper;
            TangentRamp = false;
            RampAngle = 0;
            TangentGap = 0;
            GapFloor = CopyBeside && Pick != null ? -Pick.First.Width : 0;
            Gap = DefaultGap;
            FlipCopy = false;
            Grade = Rise = 0;
            if (SecondChoice == 0) SplitLanes = DefaultSplitLanes;
            RampChange = null;
            Right = DefaultRight;
            ByHeight = false;
            Along = Across = Height = 0;
        }

        private int AutomaticRampChange(HighwayCatalog catalog) =>
            Pick.Out > SplitLanes && catalog.Variant(Pick.First.Type, Pick.Out - SplitLanes, Pick.In) != null ? -1 :
            catalog.Variant(Pick.First.Type, Pick.Out + SplitLanes, Pick.In) != null ? 1 : 0;

        internal void ResetValues(HighwayCatalog catalog)
        {
            if (Mode == WorkMode.Move && Placed) DiscardMove();
            Defaults(keepSelection: true);
            Sharp = CanMark && Corners.Contains(Pick.Node);
            // A manually selected through road may no longer fit the
            // automatic lane count. Keep it whenever it still matches.
            if (Mode == WorkMode.Split && Pick != null && FirstChoice != 0 &&
                !Pick.SharedRamp && !Pick.First.Rail && !Pick.First.Path &&
                catalog.At(FirstChoice)?.Fits(Pick.Out + AutomaticRampChange(catalog) * SplitLanes, Pick.In) != true)
                FirstChoice = 0;
        }

        internal void Clear(string message = "")
        {
            Pick = EndPick = null;
            Route = null;
            Selection = Array.Empty<HighwayPick>();
            MovePreview = null;
            Recent = null;
            Adjusting = Sharp = false;
            if (Mode == WorkMode.Slope) ResetSlope();
            Chain = null;
            First = Second = Wider = null;
            LaneAction = 0;
            Path = Other = Stem = null;
            SmoothGuide = null;
            RampGuides = null;
            Placed = false;
            Mark = 0;
            Along = Across = Height = 0;
            Message = message;
        }

        internal void Select(HighwayPick source)
        {
            if (AwaitingEnd || EditingRun && Pick != null)
            {
                if (source.Node == Pick.Node) { Message = "Choose a different node for the other end."; return; }
                if (Mode != WorkMode.Slope && !source.First.SameNetwork(Pick.First))
                {
                    Message = Pick.First.NextHint;
                    return;
                }
                if (Mode == WorkMode.Slope) RetargetSlope = EndPick != null;
                Chain = null;
                Path = Other = Stem = null;
                EndPick = source;
                Message = "";
                return;
            }
            Clear();
            Pick = source;
            if (EditingRun) Route = new SlopeRoute(source, Mode);
            if (Mode == WorkMode.Move && !source.Interior) Selection = new[] { source };
            // Input events can arrive before the first preview. Offer the
            // road-width allowance immediately, then refine it with the
            // actual lane offsets once the ramp prefab is known.
            if (Mode == WorkMode.Split)
            {
                GapFloor = source.First.Rail || source.First.Path ? 0 : -.5 * source.First.Width;
                if (source.First.Rail || source.First.Path) TangentRamp = false;
            }
            if (CopyBeside)
            {
                // At -width the centrelines coincide. Beyond it the copy
                // changes sides, which the map grip handles separately.
                GapFloor = -source.First.Width;
                Gap = Math.Max(GapFloor, Gap);
            }
            Sharp = CanMark && Corners.Contains(source.Node);
            Entry = source.Entry;
            if (Mode == WorkMode.Split && source.Transition != null && !source.SharedRamp && !RampChange.HasValue)
                SplitLanes = DefaultSplitLanes;
            SplitLanes = Math.Max(1, Math.Min(RampLimit, SplitLanes));
            FirstChoice = SecondChoice = 0;
            if (!CopyBeside) Right = source.Right;
        }

        internal NetworkDesign Candidate(HighwayPick source)
        {
            var copy = (NetworkDesign)MemberwiseClone();
            if (copy.Pick == null || copy.AwaitingEnd || copy.EditingRun) copy.Select(source);
            return copy;
        }

        internal bool Back()
        {
            if (Pick == null) return false;
            if (Pair && EndPick != null)
            {
                EndPick = null;
                if (Mode == WorkMode.Slope) ResetSlope();
                Chain = null;
                Path = Other = Stem = null;
                First = Second = null;
                Message = "";
            }
            else if (Mode == WorkMode.Move && Placed)
            {
                DiscardMove();
            }
            else Clear();
            return true;
        }

        private float2 Displacement(float3 point)
        {
            float2 delta = point.xz - Pick.Position.xz;
            var offset = new float2(math.dot(Pick.Direction, delta), math.dot(MathUtils.Right(Pick.Direction), delta));
            return FreePointer ? offset : math.round(offset * 2) * .5f;
        }

        internal float3 Snap(float3 point)
        {
            var d = Displacement(point);
            return AtOffset(d.x, d.y);
        }

        internal void Place(float3 point)
        {
            var d = Displacement(point);
            Along = d.x;
            Across = d.y;
            Placed = true;
        }

        internal void Edit(string command, HighwayCatalog catalog)
        {
            if (Mode == WorkMode.Slope && EditSlope(command)) return;
            if (DesignValue.Read(command, out var field, out double number))
            {
                switch (field)
                {
                    case "bearing": SetBearing(number); break;
                    case "rampAngle": SetRampAngle(number); break;
                    case "stiffness" when number >= 0 && number <= 100: Stiffness = number; break;
                    case "reach" when number >= DesignValue.MinReach: Reach = number; Spread = true; Whole = false; break;
                    case "bend": Bend = number; break;
                    case "smoothing" when number >= 0: Smoothing = number; break;
                    case "run" when number >= 0: Run = number; break;
                    case "taper" when number > 0: Taper = number; break;
                    case "gap": SetGap(number); break;
                    case "grade": Grade = number; ByHeight = false; break;
                    case "rise": Rise = number; ByHeight = true; break;
                    case "along" when Pick != null: Along = (float)number; Placed = true; break;
                    case "across" when Pick != null: Across = (float)number; Placed = true; break;
                    case "height" when Pick != null: Height = (float)number; Placed = true; break;
                    case "lanes" when Pick != null:
                        SplitLanes = DesignValue.Whole(number, 1, RampLimit);
                        FirstChoice = SecondChoice = 0;
                        break;
                    case "firstRoad": FirstChoice = DesignValue.Whole(number, 0, catalog.Entries.Count); break;
                    case "secondRoad":
                        SecondChoice = DesignValue.Whole(number, 0, catalog.Entries.Count);
                        var type = catalog.At(SecondChoice);
                        if (Mode == WorkMode.Split && type != null && type.Lanes != SplitLanes)
                        {
                            SplitLanes = type.Lanes;
                            FirstChoice = 0;
                        }
                        break;
                }
                return;
            }
            switch (command)
            {
                case "bearing+": SetBearing(Bearing + 1); break;
                case "bearing-": SetBearing(Bearing - 1); break;
                case "rampAngle+": case "rampAngle-":
                    SetRampAngle(DesignValue.Step(RampAngle, command == "rampAngle+", DesignValue.AngleStep));
                    break;
                case "spread": Spread = true; Whole = false; break;
                case "single": Spread = Whole = false; break;
                case "whole": Spread = false; Whole = true; break;
                case "stiffness-": Stiffness = Math.Max(0, Stiffness - 5); break;
                case "stiffness+": Stiffness = Math.Min(100, Stiffness + 5); break;
                case "corner" when CanMark: Sharp = !Sharp; Placed = true; break;
                case "reachFull": Reach = 0; Spread = true; Whole = false; break;
                case "reach-": case "reach+": Reach = DesignValue.StepReach(Reach, command == "reach+"); break;
                case "smoothing-": Smoothing = Math.Max(0, Smoothing - 10); break;
                case "smoothing+": Smoothing += 10; break;
                case "bend-": Bend -= 2; break;
                case "bend+": Bend += 2; break;
                case "copySame": FlipCopy = false; break;
                case "copyOpposite": FlipCopy = true; break;
                case "even": EvenGrade = true; break;
                case "preserve": EvenGrade = false; break;
                case "g2": case "g3": Eased = command == "g3"; break;
                case "entry": case "exit":
                    if (Mode != WorkMode.Split) break;
                    Entry = command == "entry";
                    if (Pick != null) Pick = Pick.AsRamp(Entry);
                    if (Pick != null && (Pick.Out < SplitLanes || Pick.Out < 2 && RampChange < 0))
                    {
                        SplitLanes = Math.Max(1, Math.Min(RampLimit, SplitLanes));
                        FirstChoice = SecondChoice = 0;
                    }
                    break;
                case "ramp-auto": case "ramp-add": case "ramp-keep": case "ramp-remove":
                    RampChange = command == "ramp-auto" ? (int?)null : command == "ramp-add" ? 1 :
                        command == "ramp-remove" ? -1 : 0;
                    FirstChoice = 0;
                    if (Pick != null && SplitLanes > RampLimit)
                    {
                        SplitLanes = Math.Max(1, RampLimit);
                        SecondChoice = 0;
                    }
                    break;
                case "left": Right = false; break;
                case "right": Right = true; break;
                case "run-": Run = Math.Max(0, Run - 5); break;
                case "run+": Run += 5; break;
                case "taper-": if (Taper > 5) Taper -= 5; break;
                case "taper+": Taper += 5; break;
                case "tangentRamp":
                    if (Mode != WorkMode.Split || Pick?.First.Rail == true || Pick?.First.Path == true) break;
                    if (TangentRamp) { SetGap(chosenGap); RampAngle = chosenAngle; }
                    else { chosenGap = Gap; chosenAngle = RampAngle; TangentRamp = true; RampAngle = 0; }
                    break;
                case "gap-": SetGap(DesignValue.Step(Gap, false, 1)); break;
                case "gap+": SetGap(DesignValue.Step(Gap, true, 1)); break;
                case "byGrade": ByHeight = false; break;
                case "byHeight": ByHeight = true; break;
                case "grade-":
                case "grade+": Grade = DesignValue.Step(Grade, command == "grade+", .5); ByHeight = false; break;
                case "rise-": case "rise+":
                    Rise = DesignValue.Step(Rise, command == "rise+", ElevationStep); ByHeight = true; break;
                case "lanes-": case "lanes+":
                    if (Pick != null) Edit("set-lanes:" + (SplitLanes + (command == "lanes+" ? 1 : -1)), catalog);
                    break;
                case "along-": Along -= 2; Placed = true; break;
                case "along+": Along += 2; Placed = true; break;
                case "across-": Across -= 2; Placed = true; break;
                case "across+": Across += 2; Placed = true; break;
                case "height-": case "height+":
                    Height = (float)DesignValue.Step(Height, command == "height+", ElevationStep); Placed = true; break;
                case "defaults": Defaults(); break;
            }
        }

        internal string Prepare(EntityManager em, TerrainSystem terrain, HighwayCatalog catalog, out RoadPlan plan)
        {
            plan = null;
            Path = Other = Stem = null;
            SmoothGuide = null;
            RampGuides = null;
            Mark = 0;
            Chain = null;
            if (Pick == null || Placing || AwaitingEnd) return "";
            Message = "";
            if (!Pick.Current(em)) return Mode == WorkMode.Split ?
                "That end is already connected. Pick a point along the wider road." :
                "This section has changed. Choose it again.";
            if (Mode != WorkMode.Slope && Mode != WorkMode.Smooth && !(Mode == WorkMode.Move && !Pick.Interior)
                && !em.HasComponent<PlaceableNetData>(Pick.First.Type))
                return "Choose a road, track or path you can build.";
            if (EndPick?.Current(em) == false) return "The second section changed. Choose it again.";
            if (Mode == WorkMode.Slope) return PrepareSlope(em, out plan);
            if (CopyBeside) return PrepareCopy(em, out plan);
            if (Mode == WorkMode.Smooth) return PrepareRun(em, catalog, out plan);
            if (Mode == WorkMode.Move) { MovePreview = null; return PrepareGesture(em, out plan); }
            if (Mode == WorkMode.Merge) return PrepareMerge(em, terrain, catalog, out plan);
            bool split = Mode == WorkMode.Split;
            Wider = null;
            LaneAction = 0;
            bool track = Pick.First.Rail;
            bool path = Pick.First.Path;
            if (path)
            {
                // A fork introduces a shared path on each arm. Keep the
                // existing surface on both sides of an interior branch.
                SplitLanes = 1;
                First = catalog.PathVariant(Pick.Second?.Type ?? Pick.First.Type, split ? 0 : FirstChoice);
                Second = catalog.PathVariant(Pick.First.Type, SecondChoice);
            }
            else if (track)
            {
                if (Pick.Out != 1 || Pick.In > 1) return "Choose a track with one line in each direction or a one-way track.";
                SplitLanes = 1;
                First = split ? catalog.Find(Pick.First.Type) : catalog.TrackVariant(Pick.First.Track, false, FirstChoice);
                Second = catalog.TrackVariant(Pick.First.Track, false, SecondChoice);
            }
            else if (split)
            {
                LaneAction = Pick.SharedRamp ? 0 : RampChange ?? AutomaticRampChange(catalog);
                if (ThroughCount < 1 || CommonCount < SplitLanes)
                    return "The main road needs at least one lane. Add lanes, keep the current count or choose a narrower ramp.";
                if (LaneAction > 0)
                {
                    Wider = catalog.Variant(Pick.First.Type, CommonCount, Pick.In, FirstChoice);
                    if (Wider == null || !HighwayCatalog.Available(em, Wider.Prefab))
                        return $"No matching {CommonCount}-lane road. Choose a wider road or keep the lanes.";
                }
            }
            if (!track && !path)
            {
                First = Pick.SharedRamp ? catalog.Find(Pick.Second.Type)?.Oriented((Pick.Second.Ends.m_End == Pick.Node) != Entry) :
                    catalog.Variant(Pick.Second?.Type ?? Pick.First.Type, split ? ThroughCount : Pick.Out,
                    split ? Pick.In : 0, LaneAction > 0 ? 0 : FirstChoice);
                Second = catalog.Variant(Pick.First.Type, split ? SplitLanes : Pick.In, 0, SecondChoice);
            }
            // On an unchanged two-way section both orientations have the
            // same lane counts. Retain its actual storage direction when
            // the selected branch serves the reverse side.
            if (split && (Pick.Interior || Pick.Second != null) && First != null && First.Lanes == First.Back &&
                First.Prefab == (Pick.Second ?? Pick.First).Type)
            {
                bool endAtFork = Pick.Interior ? !Pick.FromEnd : Pick.Second.Ends.m_End == Pick.Node;
                First = First.Oriented(endAtFork != Entry);
            }
            var first = First;
            var second = Second;
            if (first == null || second == null || !HighwayCatalog.Available(em, first.Prefab, track) ||
                !HighwayCatalog.Available(em, second.Prefab, track))
                return path ? "Choose an unlocked path for each arm." :
                    track ? "Choose an unlocked one-way track of the same kind." :
                    first == null ? (split ? "Choose a matching main road." : "Choose an unlocked outbound road.") :
                    split ? "Choose an unlocked one-way ramp." : "Choose an unlocked inbound road.";
            var p = Pick.Position;
            bool atJoin = split && Pick.Second != null;
            float3 logical = atJoin ? em.GetComponentData<Node>(Pick.Node).m_Position : p;
            var d = Pick.Direction;
            var source = Pick.First;
            var origin = new LanePose(p.x, -p.z, p.y, d.x, -d.y);

            var courses = new List<NetCourse>();
            var types = new List<Entity>();
            var originals = new List<Entity>();
            var data = terrain.GetHeightData(true);
            void Add(NetCourse course, Entity prefab, Entity original = default)
            {
                var shape = em.GetComponentData<NetGeometryData>(prefab);
                if (Pick.SharedRamp && original != Entity.Null) ElevationProfile.KeepOffsets(em, ref course, original);
                else ElevationProfile.SetOffsets(ref data, ref course, shape.m_ElevationLimit);
                courses.Add(course);
                types.Add(prefab);
                originals.Add(original);
            }

            string Trace(ParallelFork fork, HighwayCatalog.Entry type, bool inward)
            {
                if (fork.Path.FoldsInsideEdge(type.Width))
                    return "The inside edge folds over. Lengthen the taper or reduce the gap.";
                bool flip = type.Reverse != inward;
                int n = fork.Segments.Count;
                for (int i = 0; i < n; ++i)
                {
                    var curve = RoadPlan.Cubic(fork.Segments[flip ? n - 1 - i : i], flip);
                    var course = RoadPlan.Course(curve, i == 0 && !flip ? Pick.Node : Entity.Null,
                        i == n - 1 && flip ? Pick.Node : Entity.Null,
                        i == 0 ? 0 : .5f, i == n - 1 ? 1 : .5f);
                    if (i == 0 && !flip) course.m_StartPosition.m_Position = logical;
                    if (i == n - 1 && flip) course.m_EndPosition.m_Position = logical;
                    Add(course, type.Prefab);
                }
                return null;
            }

            // Use the real road edges, not lane count times an assumed lane
            // width. On an open split retain the far edge of the through road.
            bool armRight = Right != Entry;
            int side = armRight ? 1 : -1;
            if (split)
            {
                RampGuides = new List<Bezier4x3>(2 * SplitLanes);
                double lanes = Pick.LaneCentre(!Entry, armRight, SplitLanes, Wider == null ? RampGuides : null);
                RampCentre = p + Offset(MathUtils.Right(d), (float)lanes);
                FirstOffset = first.ShiftFrom(catalog.Find(source.Type), source.Width, !Pick.FromEnd,
                    first.Reverse != Entry, armRight);
                if (Pick.SharedRamp)
                {
                    var mouth = Pick.Second.Ends.m_End == Pick.Node ? Pick.Second.Axis.d : Pick.Second.Axis.a;
                    FirstOffset = math.dot(mouth.xz - p.xz, MathUtils.Right(d));
                }
            }
            else
            {
                side = Pick.Right ? 1 : -1;
                FirstOffset = Across + side * (Gap + first.Width) * .5;
                SecondOffset = Across - side * (Gap + second.Width) * .5;
            }
            var branchType = split ? second : first;
            double extra = Wider == null ? 0 : Wider.ShiftFrom(catalog.Find(source.Type), source.Width,
                !Pick.FromEnd, Wider.Reverse != Entry, armRight);
            double outside = Wider == null ? Pick.LaneCentre(!Entry, armRight, 1) :
                extra + (Entry ? -1 : 1) * ParallelFork.OutsideLane(Wider.DrivingOffsets, Right);
            // Once a curved edge is split the new lane ends take their
            // offsets from the prefab cross-section. The old interior lane
            // is itself a cubic approximation and can miss by centimetres.
            if (split && Pick.Interior && Wider == null && !HighwayLanes.Straight(source.Axis))
            {
                var existing = catalog.Find(source.Type);
                var offsets = Pick.FromEnd != Entry ? existing?.ForwardOffsets : existing?.BackwardOffsets;
                if (offsets != null && offsets.Length == Pick.Out)
                    outside = (Entry ? -1 : 1) * ParallelFork.OutsideLane(offsets, Right);
            }
            double start = outside - (Entry ? -1 : 1) * ParallelFork.OutsideLane(branchType.DrivingOffsets, Right);
            if (split)
            {
                TangentGap = ParallelFork.TangentGap(source.Width, first.Width, second.Width, start, armRight, FirstOffset);
                GapFloor = track || path ? 0 : Math.Min(-source.Width * .5, TangentGap);
                Gap = TangentRamp ? TangentGap : Math.Max(GapFloor, Gap);
                SecondOffset = TangentRamp ? start : ParallelFork.BranchOffset(source.Width, first.Width, second.Width, Gap, armRight, FirstOffset);
            }
            // The incoming carriageway's offset is measured in the opposite
            // direction to the construction axis.
            double otherStart = split ? FirstOffset : Pick.LaneCentre(false, !Right, 1) +
                ParallelFork.OutsideLane(second.DrivingOffsets, Right);
            if (ByHeight && Run == 0 && Rise != 0)
                return "Lengthen the straight run to change elevation. The taper stays level.";
            // On two-way highways the junction cut must also accommodate
            // opposing lanes. Give it the longer first curve so the game's
            // pavement and markings separate even with a 0° dedicated lane.
            // A shared lane still needs a nonzero departure angle.
            bool shared = split && LaneAction == 0;
            bool clearJunction = !Anarchy || track || path || shared || split && Pick.In > 0;
            // Narrow paths can acquire a native terrain cut close to the
            // fork. Give a single branch room to clear the straight arm.
            double approach = path && split ? 15 : !Anarchy || track || path || shared ? 5 : split ? 0 : 2;
            ParallelFork main, other = null;
            double? lift = ByHeight ? Rise : (double?)null;
            if (!split)
            {
                if (!ParallelFork.TryDivideArm(origin, start, FirstOffset, Taper, Run, Grade, lift,
                    out main, approach, clearJunction, Bearing) ||
                    !ParallelFork.TryDivideArm(origin, otherStart, SecondOffset, Taper, Run, 0, main.Rise,
                    out other, approach, clearJunction, Bearing))
                    return "Lengthen the taper or reduce the turn or side offset.";
                Other = other.Path;
            }
            else if (!ParallelFork.TryCreate(ForkSolver.Offset(origin, start), SecondOffset - start, Taper, Run, Grade,
                lift, out main, approach, clearJunction, side * RampAngle))
                return "Adjust the taper or the straight run.";
            Path = main.Path;
            Mark = main.TaperLength;
            Rise = main.Rise;
            Grade = main.Grade;
            if (split && !Pick.Interior && !atJoin)
            {
                if (!ParallelFork.TryCreate(ForkSolver.Offset(origin, otherStart), 0, Taper + Run, 0,
                    0, 0, out other, approach, clearJunction))
                    return "Adjust the taper or the straight run.";
                Other = other.Path;
            }
            FirstPart = 0;
            string problem;
            void Common(NetCourse incoming)
            {
                if (Wider == null) Add(incoming, source.Type);
                else
                {
                    // Match the physical outer lanes of the widened approach,
                    // including asymmetric shoulders. Preserve the far junction.
                    if (ParentReversed == Pick.FromEnd)
                        incoming = RoadPlan.Course(MathUtils.Invert(incoming.m_Curve),
                            incoming.m_EndPosition.m_Entity, incoming.m_StartPosition.m_Entity, 0, 1);
                    JoinPoint.OffsetThrough(em, ref incoming, !ParentReversed, -extra);
                    var axis = ParentReversed ? MathUtils.Invert(incoming.m_Curve) : incoming.m_Curve;
                    float centre = 0;
                    for (int i = 0; i < SplitLanes; ++i)
                    {
                        var offsets = Wider.DrivingOffsets;
                        float lane = offsets[Right ? offsets.Length - 1 - i : i] * (Entry ? -1 : 1);
                        RampGuides.Add(RoadPlan.OffsetAxis(axis, lane));
                        centre += lane;
                    }
                    RampCentre = axis.d + Offset(MathUtils.Right(d), centre / SplitLanes);
                    // At an open end the widened road has the same two
                    // nodes. Submit a single replacement, otherwise the
                    // game's duplicate-edge check discards the approach.
                    if (atJoin)
                    {
                        if (ParentReversed) incoming.m_StartPosition.m_Position = logical;
                        else incoming.m_EndPosition.m_Position = logical;
                    }
                    Add(incoming, Wider.Prefab, Pick.Interior ? Entity.Null : source.Id);
                }
                FirstPart = courses.Count;
            }
            if (Pick.Interior)
            {
                RoadPlan.Cut(source.Axis, source.Ends, Pick.T, p, !Pick.FromEnd, first.Reverse != Entry,
                    out var incoming, out var outgoing);
                JoinPoint.OffsetThrough(em, ref outgoing, first.Reverse != Entry, FirstOffset);
                ConnectPath.TryFromBeziers(new[] { Points(first.Reverse != Entry ? MathUtils.Invert(outgoing.m_Curve) :
                    outgoing.m_Curve) }, out Other);
                Common(incoming);
                Add(outgoing, first.Prefab);
            }
            else if (atJoin)
            {
                // Keep both existing node identities. Only the arm whose
                // lanes change needs a new prefab. Hold connected nodes
                // independently of the physical carriageway offset.
                if (Wider != null)
                    Common(RoadPlan.Course(source.Axis, source.Ends.m_Start, source.Ends.m_End, 0, 1));
                var section = Pick.Second;
                bool backwards = first.Reverse != Entry;
                bool invert = (section.Ends.m_End == Pick.Node) != backwards;
                var c = invert ? MathUtils.Invert(section.Axis) : section.Axis;
                float3 mouth = backwards ? c.d : c.a;
                var shift = FirstOffset - math.dot(mouth.xz - p.xz, MathUtils.Right(d));
                var change = Pick.Transition;
                if (change != null && change.Wide == source && first.Prefab == change.Narrow.Type)
                    shift = change.Correction(Right) * (Entry ? -1 : 1);
                if (!Pick.SharedRamp) c = RoadPlan.OffsetAxis(c, (float)(backwards ? -shift : shift));
                var outgoing = RoadPlan.Course(c, backwards ? Pick.Other : Pick.Node, backwards ? Pick.Node : Pick.Other, 0, 1);
                var far = Pick.HoldLast || Pick.SharedRamp ? em.GetComponentData<Node>(Pick.Other).m_Position : (backwards ? c.a : c.d);
                outgoing.m_StartPosition.m_Position = backwards ? far : logical;
                outgoing.m_EndPosition.m_Position = backwards ? logical : far;
                ConnectPath.TryFromBeziers(new[] { Points(backwards ? MathUtils.Invert(c) : c) }, out Other);
                Add(outgoing, first.Prefab, section.Id);
            }
            else
            {
                if (Wider != null)
                    Common(RoadPlan.Course(source.Axis, source.Ends.m_Start, source.Ends.m_End, 0, 1));
                problem = Trace(split ? other : main, first, Entry);
                if (problem != null) return problem;
            }
            SecondPart = courses.Count;
            problem = Trace(split ? main : other, second, !split || Entry);
            if (problem != null) return problem;
            plan = new RoadPlan(first.Prefab, courses.ToArray(), types: types.ToArray(), originals: originals.ToArray())
                { Design = this, Replaced = Pick.Interior ? source : null, BuildType = first, SecondType = second };
            return "Checking junction…";
        }

        internal static LanePose[] Points(Bezier4x3 c)
        {
            LanePose P(float3 p) => new LanePose(p.x, -p.z, p.y, 1, 0);
            return new[] { P(c.a), P(c.b), P(c.c), P(c.d) };
        }
    }
}
