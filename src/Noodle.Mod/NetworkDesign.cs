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
        internal readonly SiteBrush Site = new SiteBrush();
        internal HighwayPick Pick { get; private set; }
        internal bool EditingRun => Mode == WorkMode.Smooth || Mode == WorkMode.Slope || CopyBeside;
        internal bool SnapSlope;
        internal bool ChangeNodes => Mode == WorkMode.Slope ? SlideNodes : nodeChoice ?? Mode == WorkMode.Smooth;
        internal bool Pair => EditingRun || Mode == WorkMode.Merge || FollowRamp;
        internal bool AwaitingEnd => Pair && Pick != null && EndPick == null;
        internal bool Placing => Mode == WorkMode.Move && Pick != null && !Placed;
        internal bool Placed { get; private set; }
        internal HighwayPick EndPick { get; private set; }
        // Survey from the point that stays put. When replacing A, use the
        // same search from B for every hover and preserve the clicked branch.
        private SlopeRoute fromA, fromB;
        private bool pickedStartLast;
        internal void ClearRoutes() => fromA = fromB = null;
        internal SlopeRoute Route => !EditingRun || Pick == null ? null : fromA ??= new SlopeRoute(Pick, Mode);
        internal SlopeRoute RouteFromAnchor(bool replacingStart) => !replacingStart ? Route :
            EndPick == null ? null : fromB ??= new SlopeRoute(EndPick, Mode);
        private RoadRun SelectedRun(EntityManager em) =>
            RouteFromAnchor(pickedStartLast).Between(em, pickedStartLast ? Pick : EndPick, pickedStartLast);
        internal RoadRun Chain;
        private const double DefaultSmoothing = 160, DefaultStiffness = 45;
        internal double Reach, Bend, Smoothing = DefaultSmoothing, Refit, ElevationStep = 10;
        internal LaneAlignment Alignment;
        internal bool AlignForks = true;
        internal bool Spread = true, EvenGrade, Eased;
        internal bool Right, ByHeight, Anarchy, Entry;
        internal double Run, Taper, Gap, Grade, Rise;
        internal int SplitLanes = 1, FirstChoice, SecondChoice;
        internal bool OneWayDivide => Mode == WorkMode.Divide && Pick?.In == 0 && !Pick.First.Rail && !Pick.First.Path;
        internal int FirstLanes => OneWayDivide ? SplitLanes : Pick?.Out ?? 0;
        internal int SecondLanes => OneWayDivide ? Math.Max(1, Pick.Out - SplitLanes) : Pick?.In ?? 0;
        internal bool SecondInward => Mode == WorkMode.Divide && !OneWayDivide || Entry;
        internal HighwayCatalog.Entry First, Second, Wider;
        // Widen the common side of the junction (+1), keep shared lanes
        // (0), or narrow the through arm (-1). Null balances automatically.
        internal int? RampChange;
        internal int LaneAction { get; private set; }
        internal int CommonCount => (Pick?.Out ?? 0) + (LaneAction > 0 ? SplitLanes : 0);
        internal int ThroughCount => (Pick?.Out ?? 0) - (LaneAction < 0 ? SplitLanes : 0);
        internal bool ParentReversed => LaneAction > 0 && Wider != null ? Wider.Reverse != Entry : !Pick.FromEnd;
        internal int RampLimit => Pick == null ? 1 : OneWayDivide ? Math.Max(1, Pick.Out - 1) :
            RampChange > 0 ? Math.Max(1, DesignValue.MaxLanes - Pick.Out) :
            RampChange < 0 ? Math.Max(1, Pick.Out - 1) : Pick.Out;
        internal double FirstOffset, SecondOffset;
        internal double RampAngle { get; private set; }
        private void SetBearing(double angle) =>
            Bearing = Mode == WorkMode.Divide ? Math.Max(-90, Math.Min(90, angle)) : angle;
        internal bool TangentRamp;
        internal bool? SeparateBarriers;
        private bool gapPicked;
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
            gapPicked = true;
            Gap = Math.Max(GapFloor, value);
        }

        internal void ResetAutomaticGap()
        {
            if (Mode == WorkMode.Split && !gapPicked && !TangentRamp) Gap = DefaultGap;
        }

        // Only retry a rejected, untouched preview. The player can always
        // pick the original gap, including zero, and get the game's verdict.
        internal bool TryWiderRamp()
        {
            if (Mode != WorkMode.Split || Pick == null || gapPicked || TangentRamp ||
                FollowRamp || Gap != DefaultGap) return false;
            Gap = Pick.First.Path ? 2.5 : 2;
            return true;
        }
        internal List<Bezier4x3> RampGuides;
        internal float3 RampCentre;
        internal float Along, Across, Height;
        internal string Message = "";
        internal ConnectPath Path, Other;
        internal float3 Target => NodeEdit == NodeAction.Move ? AtOffset(Along, Across) : nodeTarget;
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
        private double DefaultGap => PairedArms ? 18 : CopyBeside ? 4 : ParallelFork.DefaultRampGap;
        private bool DefaultRight => CopyBeside || Pick?.Right != false;
        private int DefaultSplitLanes => OneWayDivide ? Math.Max(1, Pick.Out / 2) :
            Mode == WorkMode.Split && Pick?.Transition != null && !Pick.MixedThrough
            ? Math.Max(1, Pick.Out - Pick.Transition.Through) : 1;

        internal bool CanResetValues => Mode switch
        {
            WorkMode.Move => !Spread || Whole || Stiffness != DefaultStiffness || Adjusting ||
                Along != 0 || Across != 0 || Height != 0 || CanMark && Sharp != Corners.Contains(Pick.Node),
            WorkMode.Smooth => !ChangeNodes || Smoothing != DefaultSmoothing || Refit != 0 || Bend != 0 || EvenGrade ||
                Alignment != LaneAlignment.Keep || !AlignForks,
            WorkMode.Slope => SlopeValuesChanged,
            WorkMode.Parallel => ChangeNodes || Gap != DefaultGap || Right != DefaultRight || FlipCopy,
            WorkMode.Split => FollowRamp || ArmValuesChanged || gapPicked || Right != DefaultRight ||
                TangentRamp || RampAngle != 0 || RampChange.HasValue || SecondChoice == 0 && SplitLanes != DefaultSplitLanes,
            WorkMode.Divide => ArmValuesChanged || Gap != DefaultGap || OneWayDivide && SplitLanes != DefaultSplitLanes,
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
            Refit = 0;
            Alignment = LaneAlignment.Keep;
            AlignForks = true;
            Bearing = Bend = 0;
            Run = DefaultRun;
            if (FollowRamp) SetFollow(false);
            Taper = DefaultTaper;
            TangentRamp = false;
            RampAngle = 0;
            TangentGap = 0;
            GapFloor = CopyBeside && Pick != null ? -Pick.First.Width : 0;
            gapPicked = false;
            Gap = DefaultGap;
            FlipCopy = false;
            Grade = Rise = 0;
            if (OneWayDivide && SplitLanes != DefaultSplitLanes) FirstChoice = SecondChoice = 0;
            if (SecondChoice == 0) SplitLanes = DefaultSplitLanes;
            RampChange = null;
            Right = DefaultRight;
            ByHeight = false;
            Along = Across = Height = 0;
        }

        private int AutomaticRampChange(HighwayCatalog catalog)
        {
            // Use lanes that already begin or end here. Otherwise preserve
            // every through lane, also when the ramp follows a bend.
            if (Pick.Transition != null && Pick.Out - Pick.Transition.Through == SplitLanes) return -1;
            return catalog.Variant(Pick.First.Type, Pick.Out + SplitLanes, Pick.In) != null ? 1 : 0;
        }

        internal void ResetValues(HighwayCatalog catalog)
        {
            if (Mode == WorkMode.Slope) { ResetSlopeValues(); return; }
            if (Mode == WorkMode.Move && Placed) DiscardMove();
            Defaults(keepSelection: true);
            Sharp = CanMark && Corners.Contains(Pick.Node);
            // A manually selected through road may no longer fit the
            // automatic lane count. Keep it whenever it still matches.
            if (Mode == WorkMode.Split && Pick != null && FirstChoice != 0 &&
                !Pick.First.Rail && !Pick.First.Path &&
                catalog.At(FirstChoice)?.Fits(Pick.Out + AutomaticRampChange(catalog) * SplitLanes, Pick.In) != true)
                FirstChoice = 0;
        }

        internal void Clear(string message = "")
        {
            FollowRamp = FollowHeight = false;
            SeparateBarriers = null;
            ResetAutomaticGap();
            Junction.Clear();
            Site.Painting = false;
            Pick = EndPick = null;
            NodeEdit = NodeAction.Move;
            ClearRoutes();
            pickedStartLast = false;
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

        internal void Select(HighwayPick source, bool replaceStart = false)
        {
            if (Pair && Pick != null && (!replaceStart || EndPick != null))
            {
                var anchor = replaceStart ? EndPick : Pick;
                if (FollowRamp ? math.distancesq(source.Position, anchor.Position) < .01f : source.Node == anchor.Node)
                { Message = "Choose a different point for the other end."; return; }
                if (Mode != WorkMode.Slope && !source.First.SameNetwork(anchor.First))
                {
                    Message = anchor.First.NextHint;
                    return;
                }
                if (Mode == WorkMode.Slope) RetargetSlope = EndPick != null;
                // Keep a manual stem choice when moving an approach with
                // the same lanes. Recalculate Auto if its layout changes.
                var previous = replaceStart ? Pick : EndPick;
                if (Mode == WorkMode.Merge && (previous?.Out != source.Out || previous?.In != source.In))
                    FirstChoice = 0;
                Chain = null;
                Path = Other = Stem = null;
                pickedStartLast = replaceStart;
                if (replaceStart)
                {
                    Pick = source;
                    fromA = null;
                    if (CopyBeside) SetCopyWidth(source);
                }
                else
                {
                    EndPick = source;
                    fromB = null;
                }
                Message = "";
                return;
            }
            bool keepFollow = FollowRamp && replaceStart;
            Clear();
            Pick = source;
            if (keepFollow && CanFollow) SetFollow(true);
            if (Mode == WorkMode.Move && !source.Interior) Selection = new[] { source };
            // Input events can arrive before the first preview. Offer the
            // road-width allowance immediately, then refine it with the
            // actual lane offsets once the ramp prefab is known.
            if (Mode == WorkMode.Split)
            {
                GapFloor = source.First.Rail || source.First.Path ? 0 : -.5 * source.First.Width;
                if (source.First.Rail || source.First.Path) TangentRamp = false;
            }
            if (CopyBeside) SetCopyWidth(source);
            Sharp = CanMark && Corners.Contains(source.Node);
            Entry = source.Entry;
            if (OneWayDivide || Mode == WorkMode.Split && source.Transition != null && !source.MixedThrough && !RampChange.HasValue)
                SplitLanes = DefaultSplitLanes;
            SplitLanes = Math.Max(1, Math.Min(RampLimit, SplitLanes));
            FirstChoice = SecondChoice = 0;
            if (!CopyBeside) Right = source.Right;
        }

        private void SetCopyWidth(HighwayPick source)
        {
            // At -width the centrelines coincide. Beyond it the copy
            // changes sides, which the map grip handles separately.
            GapFloor = -source.First.Width;
            Gap = Math.Max(GapFloor, Gap);
        }

        internal NetworkDesign Candidate(HighwayPick source, bool replaceStart = false)
        {
            if (FollowRamp && !replaceStart) PrepareFollowSearch();
            var copy = (NetworkDesign)MemberwiseClone();
            if (copy.Pick == null || copy.Pair) copy.Select(source, replaceStart);
            return copy;
        }

        internal bool Back()
        {
            if (Mode == WorkMode.SuperNode) return Junction.Back();
            if (Mode == WorkMode.Site) return Site.Back();
            if (Pick == null) return false;
            if (Pair && EndPick != null)
            {
                EndPick = null;
                fromB = null;
                pickedStartLast = false;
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

        internal void SetMoveHeight(float change)
        {
            Height = change;
            Placed = true;
        }

        internal void Edit(string command, HighwayCatalog catalog)
        {
            if (Mode == WorkMode.SuperNode) { Junction.Edit(command); return; }
            if (Mode == WorkMode.Site) { Site.Edit(command); return; }
            if (Mode == WorkMode.Slope && EditSlope(command)) return;
            if ((Mode == WorkMode.Smooth || CopyBeside) && (command == "nodes-slide" || command == "nodes-keep"))
            {
                nodeChoice = command == "nodes-slide";
                return;
            }
            if (DesignValue.Read(command, out var field, out double number))
            {
                switch (field)
                {
                    case "bearing": SetBearing(number); break;
                    case "rampAngle": SetRampAngle(number); break;
                    case "stiffness" when number >= 0 && number <= 100: Stiffness = number; break;
                    case "reach" when number >= DesignValue.MinReach: Reach = number; Spread = true; Whole = false; break;
                    case "bend": Bend = number; break;
                    case "alignment": Alignment = (LaneAlignment)DesignValue.Whole(number, 0, 3); break;
                    case "smoothing" when number >= 0: Smoothing = number; break;
                    case "refit" when number >= 0 && number <= 100: Refit = number; break;
                    case "run" when number >= 0: Run = number; break;
                    case "taper" when number > 0: Taper = number; break;
                    case "gap": SetGap(number); break;
                    case "grade": Grade = number; ByHeight = FollowHeight = false; break;
                    case "rise": Rise = number; ByHeight = true; FollowHeight = false; break;
                    case "along" when Pick != null: Along = (float)number; Placed = true; break;
                    case "across" when Pick != null: Across = (float)number; Placed = true; break;
                    case "height" when Pick != null: SetMoveHeight((float)number); break;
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
                case "refit-": Refit = Math.Max(0, Refit - 5); break;
                case "refit+": Refit = Math.Min(100, Refit + 5); break;
                case "bend-": Bend -= 2; break;
                case "bend+": Bend += 2; break;
                case "copySame": FlipCopy = false; break;
                case "copyOpposite": FlipCopy = true; break;
                case "fork-align": AlignForks = true; break;
                case "fork-preserve": AlignForks = false; break;
                case "even": EvenGrade = true; break;
                case "preserve": EvenGrade = false; break;
                case "g2": case "g3": Eased = command == "g3"; break;
                case "entry": case "exit":
                    if (Mode != WorkMode.Split) break;
                    if (FollowRamp && Entry != (command == "entry")) { EndPick = null; ClearRoutes(); }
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
                    if (Pick != null && !Pick.First.Rail && SplitLanes > RampLimit)
                    {
                        SplitLanes = Math.Max(1, RampLimit);
                        SecondChoice = 0;
                    }
                    break;
                case "left": Right = false; break;
                case "right": Right = true; break;
                case "followRoad": case "freeRamp": SetFollow(command == "followRoad"); break;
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
                case "followHeight" when FollowRamp: FollowHeight = true; ByHeight = false; break;
                case "byGrade": ByHeight = FollowHeight = false; break;
                case "byHeight": ByHeight = true; FollowHeight = false; break;
                case "grade-":
                case "grade+": Grade = DesignValue.Step(Grade, command == "grade+", .5); ByHeight = FollowHeight = false; break;
                case "rise-": case "rise+":
                    Rise = DesignValue.Step(Rise, command == "rise+", ElevationStep); ByHeight = true; FollowHeight = false; break;
                case "lanes-": case "lanes+":
                    if (Pick != null) Edit("set-lanes:" + (SplitLanes + (command == "lanes+" ? 1 : -1)), catalog);
                    break;
                case "along-": Along -= 2; Placed = true; break;
                case "along+": Along += 2; Placed = true; break;
                case "across-": Across -= 2; Placed = true; break;
                case "across+": Across += 2; Placed = true; break;
                case "height-": case "height+":
                    SetMoveHeight((float)DesignValue.Step(Height, command == "height+", ElevationStep)); break;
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
            if (Mode == WorkMode.SuperNode) return Junction.Prepare(em, out plan);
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
            if (Mode == WorkMode.Move)
            {
                MovePreview = null;
                return NodeEdit == NodeAction.Move ? PrepareGesture(em, out plan) : PrepareNode(em, out plan);
            }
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
                First = split ? catalog.Find(Pick.First.Type) : catalog.TrackVariant(Pick.First.Track, false, FirstChoice);
                Second = split && SecondChoice != 0 ? catalog.At(SecondChoice) :
                    catalog.TrackVariant(Pick.First.Track, false, SecondChoice);
                if (Second?.Track != Pick.First.Track) Second = null;
                SplitLanes = Second?.Lanes ?? 1;
                if (split && First != null && Second != null && RampChange.GetValueOrDefault() != 0)
                {
                    var variant = catalog.TrackLayout(First, RampChange.Value * Second.Offsets.Length);
                    if (variant != null)
                    {
                        LaneAction = RampChange.Value;
                        if (LaneAction > 0) Wider = variant;
                        else First = variant;
                    }
                }
            }
            else if (split)
            {
                LaneAction = RampChange ?? AutomaticRampChange(catalog);
                if (ThroughCount < 1 || CommonCount < SplitLanes)
                    return "The main road needs at least one lane. Add lanes, keep the current count or choose a narrower ramp.";
                if (LaneAction > 0)
                {
                    Wider = catalog.Variant(Pick.First.Type, CommonCount, Pick.In, FirstChoice);
                    if (Wider == null || !HighwayCatalog.Available(em, Wider.Prefab))
                    {
                        if (RampChange.HasValue || FirstChoice != 0)
                            return $"No matching {CommonCount}-lane road. Choose a wider road or keep the lanes.";
                        Wider = null;
                        LaneAction = 0;
                    }
                }
            }
            if (!track && !path)
            {
                // A continuous change of road type (for example, at a bridge)
                // can still gain a lane on the common side. Keep the other
                // arm's exact prefab and axis unless explicitly changing it.
                First = Pick.MixedThrough && LaneAction >= 0 && (Wider != null || FirstChoice == 0)
                    ? catalog.Find(Pick.Second.Type)?.Oriented((Pick.Second.Ends.m_End == Pick.Node) != Entry) :
                    catalog.Variant(Pick.Second?.Type ?? Pick.First.Type, split ? ThroughCount : FirstLanes,
                    split ? Pick.In : 0, LaneAction > 0 ? 0 : FirstChoice);
                Second = catalog.Variant(Pick.First.Type, split ? SplitLanes : SecondLanes, 0, SecondChoice);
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
                    OneWayDivide ? "Choose an available road for each side or change the lane split." :
                    first == null ? (split ? "Choose a matching main road." : "Choose an unlocked outbound road.") :
                    split ? "Choose an unlocked one-way ramp." : "Choose an unlocked inbound road.";
            var p = Pick.Position;
            bool atJoin = split && Pick.Second != null;
            float3 logical = atJoin ? em.GetComponentData<Node>(Pick.Node).m_Position : p;
            var d = Pick.Direction;
            var source = Pick.First;
            bool keepAxis = Pick.MixedThrough && first.Prefab == Pick.Second.Type;
            var origin = new LanePose(p.x, -p.z, p.y, d.x, -d.y);

            var courses = new List<NetCourse>();
            var types = new List<Entity>();
            var originals = new List<Entity>();
            var data = terrain.GetHeightData(true);
            void Add(NetCourse course, Entity prefab, Entity original = default)
            {
                var shape = em.GetComponentData<NetGeometryData>(prefab);
                if (Pick.MixedThrough && original != Entity.Null) ElevationProfile.KeepOffsets(em, ref course, original);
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
            bool armRight = split ? Right != Entry : Right;
            int side = armRight ? 1 : -1;
            if (split)
            {
                RampGuides = new List<Bezier4x3>(2 * SplitLanes);
                double lanes = Pick.LaneCentre(!Entry, armRight, SplitLanes, Wider == null ? RampGuides : null);
                RampCentre = p + Offset(MathUtils.Right(d), (float)lanes);
                FirstOffset = first.ShiftFrom(catalog.Find(source.Type), source.Width, !Pick.FromEnd,
                    first.Reverse != Entry, armRight);
                if (keepAxis)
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
            double start = outside - (Entry ? -1 : 1) * ParallelFork.OutsideLane(branchType.DrivingOffsets, armRight != Entry);
            if (track && split && (LaneAction != 0 || second.Back > 0))
            {
                // Keep the through line on the far rail. Match the branch
                // to the near rail of the common bed in construction order.
                var bed = catalog.Find(source.Type);
                bool reverse = !Pick.FromEnd;
                if (Wider != null)
                    extra = bed.OuterTrack(!armRight, reverse) - Wider.OuterTrack(!armRight, ParentReversed);
                if (LaneAction != 0)
                    FirstOffset = bed.OuterTrack(!armRight, reverse) - first.OuterTrack(!armRight, first.Reverse != Entry);
                start = extra + (Wider ?? bed).OuterTrack(armRight, Wider == null ? reverse : ParentReversed) -
                    second.OuterTrack(armRight, second.Reverse != Entry);
            }
            if (split)
            {
                TangentGap = ParallelFork.TangentGap(source.Width, first.Width, second.Width, start, armRight, FirstOffset);
                GapFloor = track || path ? 0 : Math.Min(-source.Width * .5, TangentGap);
                Gap = TangentRamp ? TangentGap : Math.Max(GapFloor, Gap);
                SecondOffset = TangentRamp ? start : ParallelFork.BranchOffset(source.Width, first.Width, second.Width, Gap, armRight, FirstOffset);
                // Bridge and quay barriers follow the outside of each physical
                // deck, even inside the fork. Both mouths can use the same
                // logical node while their decks start clear of one another.
                if (!track && !path && !TangentRamp && (SeparateBarriers ??
                    (PreviewGeometry.OpenBridge(em, source.Id) || PreviewGeometry.QuayLeft(PreviewGeometry.EdgeFlags(em, source.Id)).HasValue)))
                    start = ParallelFork.SeparateMouth(start, FirstOffset, SecondOffset, first.Width, second.Width, armRight);
            }
            // The incoming carriageway's offset is measured in the opposite
            // direction to the construction axis.
            double otherStart = split ? FirstOffset : OneWayDivide ? Pick.LaneCentre(!Entry, true, 1) -
                (Entry ? -1 : 1) * ParallelFork.OutsideLane(second.DrivingOffsets, !Entry) : Pick.LaneCentre(false, !Right, 1) +
                ParallelFork.OutsideLane(second.DrivingOffsets, Right);
            if (ByHeight && Run == 0 && Rise != 0 && !FollowRamp)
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
            else if (FollowRamp)
            {
                string error = Follow(em, start, approach, clearJunction, lift, out main);
                if (error != null) return error;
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
                if (!keepAxis) c = RoadPlan.OffsetAxis(c, (float)(backwards ? -shift : shift));
                var outgoing = RoadPlan.Course(c, backwards ? Pick.Other : Pick.Node, backwards ? Pick.Node : Pick.Other, 0, 1);
                var far = Pick.HoldLast || keepAxis ? em.GetComponentData<Node>(Pick.Other).m_Position : (backwards ? c.a : c.d);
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
            // A split can replace the approach or both halves of a cut.
            // Recomputing their offsets from the centreline alone can turn a
            // one-sided quay into two raised sides. Keep the physical wall.
            if (split)
            for (int i = 0; i < SecondPart; ++i)
            {
                var old = Pick.Interior ? source.Id : originals[i];
                if (old == Entity.Null || !PreviewGeometry.QuayLeft(PreviewGeometry.EdgeFlags(em, old)).HasValue) continue;
                var course = courses[i];
                bool flip = RoadAttachments.Reversed(em, old, course);
                bool cutStart = course.m_StartPosition.m_Entity == Entity.Null;
                bool cutEnd = course.m_EndPosition.m_Entity == Entity.Null;
                ElevationProfile.Read(em, old).Apply(ref course, em.GetComponentData<NetGeometryData>(types[i]),
                    flip ? cutEnd : cutStart, flip ? cutStart : cutEnd, flip);
                courses[i] = course;
            }
            problem = Trace(split ? main : other, second, SecondInward);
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
