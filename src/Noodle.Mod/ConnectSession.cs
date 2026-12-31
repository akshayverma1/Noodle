using System;
using Noodle.Core;

namespace Noodle.Mod
{
    internal enum Repick { None, A, B }

    // Only the two cross-sections and the user's choices live here. Changing a
    // lane never raycasts again, even on the far half of a split edge.
    internal sealed class ConnectSession
    {
        // In the game only the actual contact points include lane offsets and
        // width. Headless callers may use the picked poses directly instead.
        private readonly bool fitAtContacts;
        private LoopCrossing alignment;
        private (bool? bend, (double x, double y)? centre, double? radius, LanePose origin)? pendingLoop;
        internal bool CentreMoved => alignment?.Repositioned == true;
        internal void MoveCentre(double x, double y, bool? bend = null)
        {
            if (!Loop || alignment == null || B == null || Path?.Crossing == null) return;
            LanePose origin;
            if (!bend.HasValue) origin = LoopSolver.ArcCentre(Path);
            else if (!LoopSolver.TryBendCentre(Path, bend.Value, out origin, out _)) return;
            pendingLoop = (bend, (x, y), null, origin);
            Refit(keepContacts: true);
        }
        internal void DragRadius(double radius)
        {
            if (!Loop || alignment == null || B == null) return;
            pendingLoop = (null, null, Math.Max(MinimumRadius, radius), default);
            Refit(keepContacts: true);
        }
        private void SetApproach(bool first, double? radius)
        {
            if (!Loop || alignment == null || B == null || alignment.BendRadius(first) == 0) return;
            pendingLoop = (first, null, radius, default);
            Refit(keepContacts: true);
        }

        // A drag can reach the edge of a feasible region in one frame.
        // Keep the furthest valid part of the stroke, then try sliding the
        // remaining movement along the boundary. Only successful trials
        // change the result. Typed dimensions are never silently shortened.
        internal static bool DragWithin(double x, double y, Func<double, double, bool> place, bool slide = true)
        {
            double length = Math.Sqrt(x * x + y * y);
            if (!(length > .001 && length < double.PositiveInfinity)) return false;
            if (place(x, y)) return true;
            double lo = 0, hi = 1;
            for (int i = 0; i < 13 && (hi - lo) * length > .04; i++)
            {
                double mid = (lo + hi) / 2;
                if (place(x * mid, y * mid)) lo = mid;
                else hi = mid;
            }
            if (slide && (1 - lo) * length > .04)
            {
                double dx = x * (1 - lo), dy = y * (1 - lo);
                bool Slide(double a, double b) => a * a + b * b > .0001 &&
                    place(x * lo + a, y * lo + b);
                // Try the nearer of the two axis projections first. Diagonal
                // projections allow a horizontal stroke to slide up a slope.
                if (Math.Abs(dx) > .01 && Math.Abs(dy) > .01 &&
                    (Math.Abs(dx) >= Math.Abs(dy) ? Slide(dx, 0) || Slide(0, dy) :
                        Slide(0, dy) || Slide(dx, 0))) return true;
                double a = (dx + dy) * .5, b = (dx - dy) * .5;
                if (Math.Abs(a) >= Math.Abs(b) ? Slide(a, a) || Slide(b, -b) :
                    Slide(b, -b) || Slide(a, a)) return true;
            }
            return lo > 0;
        }

        internal void MoveBend(ConnectPath display, double across, double along)
        {
            if (Loop || Straight || B == null || display == null) return;
            double start = Bend, forward = BendAlong;
            if (DragWithin(across, along, (x, y) =>
            {
                if (!TryCurve(display.At(0), display.At(display.Length), out _, start + x, forward + y)) return false;
                Bend = start + x;
                BendAlong = forward + y;
                return true;
            })) Refit(keepContacts: true);
        }
        internal ConnectSession(bool fitAtContacts = false) => this.fitAtContacts = fitAtContacts;
        internal HighwayLanes A { get; private set; }
        internal HighwayLanes B { get; private set; }
        internal int LaneA { get; private set; }
        internal int LaneB { get; private set; }
        internal bool PickingSource => B == null && A?.DestinationEnd == true;
        private bool destinationFirst;
        // Manual choices belong to the current city. An explicit cross-family
        // choice only overrides this draft. Merely hovering B never writes to
        // either preference, even when the candidate is a different family.
        private int highwayChoice, streetChoice, pendingChoice, draftChoice;
        internal bool HasConnectorChoices => highwayChoice != 0 || streetChoice != 0;
        internal (int highway, int street, int pending) ConnectorChoices
        {
            get => (highwayChoice, streetChoice, pendingChoice);
            set => (highwayChoice, streetChoice, pendingChoice) = value;
        }

        internal void ChooseConnector(HighwayCatalog.Entry choice, HighwayCatalog.Entry a, HighwayCatalog.Entry b)
        {
            int index = choice?.Index ?? 0;
            if (a?.Road == false)
            {
                if (choice == null || choice.Path == a.Path && choice.Track == a.Track &&
                    (a.Rail || choice.Lanes == a.Lanes && choice.Back == a.Back))
                    draftChoice = index;
                return;
            }
            if (choice?.Road == false) return;
            pendingChoice = index;
            draftChoice = a == null ? 0 : index;
            if (a == null && choice == null) { highwayChoice = streetChoice = 0; return; }
            if (a != null && (b != null && b.Highway != a.Highway || choice != null && choice.Highway != a.Highway))
                return;
            if ((a ?? choice).Highway) highwayChoice = index;
            else streetChoice = index;
        }

        internal int ConnectorChoice(HighwayCatalog.Entry a, HighwayCatalog.Entry b)
        {
            if (a == null) return pendingChoice;
            if (!a.Road || b?.Road == false) return !a.Road ? draftChoice : 0;
            if (draftChoice != 0) return draftChoice;
            if (b != null && b.Highway != a.Highway) return 0;
            return a.Highway ? highwayChoice : streetChoice;
        }

        internal bool Straight { get; private set; }
        internal bool AutoFit { get; private set; }
        internal bool Loop { get; private set; }
        internal bool ReversedA { get; private set; }
        internal bool ReversedB { get; private set; }
        // The branch heading is independent of the direction and lane
        // order of the through network. A taper still owns its chosen lane.
        private bool CanReverse(HighwayLanes pick, int change) =>
            pick?.TwoWayBranch == true && (pick.Rail || change == 0) &&
            (pick.Path || pick.Rail || pick.AtJunction || !JoinAngle.HasValue);
        internal bool CanReverseA => B?.Opposite > 0 && CanReverse(A, ChangeA);
        internal bool CanReverseB => A?.Opposite > 0 && CanReverse(B, ChangeB);
        internal bool CanFlipCurve(bool first, HighwayCatalog.Entry connector)
        {
            var point = first ? A : B;
            if (point == null || (first ? B : A) == null) return false;
            if (!point.Rail && !point.Path) return point.CurveBranch;
            return connector?.Back > 0 && (first ? CanReverseA : CanReverseB);
        }

        // Reflect just the curve tangent across the road normal. Keep
        // the selected lane, its contact and the A-to-B traffic direction.
        internal double CurveTurn(bool first, double turn) =>
            !Loop && !Straight && (first ? ReversedA : ReversedB) && (first ? A : B)?.CurveBranch == true
                ? (turn < 0 ? -Math.PI : Math.PI) - turn : turn;
        private LanePose JoinPose(bool first, bool curve, bool shared)
        {
            var other = first ? B.Pose(LaneB) : A.Pose(LaneA);
            var source = first ? A : B;
            return BranchHeading(first, source.Pose(first ? LaneA : LaneB), other, curve, shared);
        }

        internal bool ReverseStub(bool first)
        {
            var source = first ? A : B;
            bool facesAway = (source.Station == 1) != (first != source.Reversed);
            bool flipped = !Straight && !Loop && (first ? ReversedA : ReversedB);
            return facesAway != flipped;
        }

        // The hover guide and native courses share the same heading rule.
        // Only the final fit knows the exact mouths and connector width.
        internal LanePose BranchHeading(bool first, LanePose selected, LanePose other, bool curve, bool shared,
            double clearance = 0, double inset = 0)
        {
            var source = first ? A : B;
            if (source.RoundStub && !Straight)
            {
                // Continue the main road straight out of the cap, independent
                // of the direction of the return ramp sharing its node.
                return ReverseStub(first) ? new LanePose(selected.X, selected.Y, selected.Z,
                    -selected.Tx, -selected.Ty) : selected;
            }
            if (curve && source.AtJunction && !source.Path && !source.Rail && (!shared || source.Opposite == 0))
            {
                // A new arm needs room between the through lane and the
                // direct chord. Pointing both ends down the chord silently
                // made Curve identical to Straight after the first build.
                double dx = (other.X - selected.X) * (first ? 1 : -1);
                double dy = (other.Y - selected.Y) * (first ? 1 : -1);
                double bearing = Math.Atan2(selected.Tx * dy - selected.Ty * dx, selected.Tx * dx + selected.Ty * dy);
                double turn = JoinAngle.HasValue ? Math.Sign(bearing) * JoinAngle.Value * Math.PI / 180 : bearing * .5;
                if (source.Opposite == 0) turn = CurveTurn(first, turn);
                double c = Math.Cos(turn), s = Math.Sin(turn);
                return new LanePose(selected.X, selected.Y, selected.Z,
                    selected.Tx * c - selected.Ty * s, selected.Tx * s + selected.Ty * c);
            }
            return source.JoinPose(selected, other, first, curve, shared,
                shared && (first ? ReversedA : ReversedB), Transition * .01, clearance, inset,
                otherFixed: !(first ? B : A).TwoWayBranch, otherReverse: first ? ReversedB : ReversedA);
        }
        internal bool Right { get; private set; } = true;
        internal double Radius { get; private set; } = 51;
        internal double MinimumRadius { get; private set; }
        internal bool AutoRadius { get; private set; } = true;
        internal double AutoGradeLimit = double.PositiveInfinity;
        internal bool Anarchy { get; private set; }
        // A right or left contact can be tangent, including a lane drop or
        // gain. Keep its side separate from the angle, even at zero.
        internal double? JoinAngle { get; private set; }
        private int branchRetries, supportRetries;
        // A kept lane still carries through traffic. Give its branch the
        // same space as a normal fork even if Anarchy permits an overlap.
        // A lane drop or gain can continue straight along the selected lane.
        // Classify the two ends independently, including partial Balance.
        internal bool KeepA => A?.AtJunction == true || (A?.Transition?.Shared == true || A?.Along == true) && ChangeA == 0;
        internal bool KeepB => B?.AtJunction == true || (B?.Transition?.Shared == true || B?.Along == true) && ChangeB == 0;
        internal bool UseStockForkA => !Anarchy || KeepA;
        internal bool UseStockForkB => !Anarchy || KeepB;
        private double StockAngle => DesignValue.DefaultAngle + 2 * branchRetries;
        // At a return bend a shared branch runs beside the through lane
        // for longer than at an ordinary exit. Open it out at both mouths.
        private double AutoAngle(bool keep, bool stock)
        {
            if (!stock) return 0;
            return keep && !Straight && !Loop && A != null && B != null && !A.Path && !A.Rail &&
                ConnectSolver.Opposing(A.Pose(LaneA), B.Pose(LaneB)) ? StockAngle + DesignValue.DefaultAngle : StockAngle;
        }
        internal double AngleA => JoinAngle ?? AutoAngle(KeepA, UseStockForkA);
        internal double AngleB => JoinAngle ?? AutoAngle(KeepB, UseStockForkB);
        internal double Angle => Math.Max(AngleA, AngleB);
        // An automatic fork can widen after a native shape rejection.
        // Never move a manual angle or a player's repositioned loop.
        internal bool SharedTaper => A?.Transition?.SharedTaper == true || B?.Transition?.SharedTaper == true;
        private bool AutomaticFork => A != null && B != null && !JoinAngle.HasValue &&
            (UseStockForkA || UseStockForkB) && !CentreMoved;
        internal bool CanWidenBranch => (Loop || !Straight && SharedTaper) && AutomaticFork && branchRetries < 2;
        internal bool TryWiderBranch()
        {
            if (!CanWidenBranch) return false;
            ++branchRetries;
            if (!Loop)
            {
                Refit(keepContacts: true);
                return true;
            }
            alignment = null;
            Path = null;
            ++Revision;
            return true;
        }
        // On a bridge even a valid centreline can put two supports on top
        // of one another. Only retry after the game flags a preview pillar.
        // Keep the requested clearance, lane choices and through roads.
        internal bool TrySpaceSupports()
        {
            if (A == null || B == null || A.Rail || Straight || CentreMoved) return false;
            if (!Loop)
            {
                if (!AutomaticFork || HasBend || branchRetries >= 3 ||
                    !(A.Along && UseStockForkA || B.Along && UseStockForkB)) return false;
                ++branchRetries;
                Refit(keepContacts: true);
                return true;
            }
            if (!AutoRadius || HoldingPicks || supportRetries >= 3) return false;
            // Try the next 5 m radius marks, leaving the height profile
            // settings alone. The normal solver checks each candidate.
            Radius = 5 * (Math.Floor(Radius / 5) + 1);
            ++supportRetries;
            alignment = null;
            Path = null;
            ++Revision;
            return true;
        }

        // Keep the two passes distinct. Cities II decides whether they can be built.
        internal double MinClearance => .01;
        internal void SetAnarchy(bool enabled)
        {
            if (Anarchy == enabled) return;
            Anarchy = enabled;
            Refit();
        }
        private bool explicitSide, explicitShape, explicitGrade;
        internal double ShiftA { get; private set; }
        internal double ShiftB { get; private set; }
        internal double RoomA { get; private set; }
        internal double RoomB { get; private set; }
        internal double SlideSpan { get; private set; }
        internal double SlideTarget => Clearance * 18;
        internal bool Over { get; private set; }
        internal double ElevationStep = 10;
        // A collision-free crossing can still be solid embankment. CS2
        // selects an elevated composition at twice m_ElevationLimit.
        // Use the smallest supported increment for the initial height,
        // independently of the player's current +/- step.
        internal const double ElevationGrid = 1.25;
        internal const double StockDeckHeight = 8;
        internal double DeckHeight { get; private set; } = StockDeckHeight;
        internal static double OnGrid(double height) => Math.Ceiling(height / ElevationGrid) * ElevationGrid;
        internal static double DefaultClearance => OnGrid(StockDeckHeight);
        private bool explicitClearance;
        internal double Clearance { get; private set; } = DefaultClearance;
        internal void MatchDeck(double elevationLimit, double crossingEnvelope)
        {
            double height = Math.Max(elevationLimit * 2, crossingEnvelope);
            DeckHeight = height > 0 && height < double.PositiveInfinity ? height : StockDeckHeight;
            if (!explicitClearance) Clearance = OnGrid(DeckHeight);
        }
        internal bool Slide { get; private set; }
        internal bool HoldingPicks { get; private set; }
        internal bool UseOriginalPicks()
        {
            if (!Loop || !Slide || HoldingPicks || (ShiftA == 0 && ShiftB == 0)) return false;
            // Allow Slide is permission to shorten the roads, never a
            // prerequisite. Only one fallback and always the same radius.
            HoldingPicks = true;
            alignment = null;
            ShiftA = ShiftB = 0;
            Path = null;
            ++Revision;
            return true;
        }
        internal bool Eased { get; private set; }
        internal int Spiral { get; private set; } = DesignValue.DefaultSpiral;
        internal int Transition { get; private set; } = DesignValue.DefaultTransition;
        internal int Revision { get; private set; }
        internal double Bend { get; private set; }
        internal double BendAlong { get; private set; }
        private bool HasBend => Bend != 0 || BendAlong != 0;
        internal double Grade { get; private set; }
        internal bool ByHeight { get; private set; }
        internal bool AutoGrade => !explicitGrade && !ByHeight;
        internal double Rise { get; private set; }
        internal int ChangeA { get; private set; }
        internal int ChangeB { get; private set; }
        internal int AfterA { get; private set; }
        internal int AfterB { get; private set; }
        internal int BalanceCount { get; private set; }
        internal bool AutomaticBalance { get; private set; } = true;
        internal bool AlignA { get; private set; } = true;
        internal bool AlignB { get; private set; } = true;
        internal ConnectPath Path { get; private set; }
        internal string Error { get; private set; } = "";

        internal void ApplySettings(bool eased, double? angle, int transition, int spiral)
        {
            if (Eased == eased && JoinAngle == angle && Transition == transition && Spiral == spiral) return;
            Eased = eased;
            JoinAngle = angle;
            Transition = transition;
            Spiral = spiral;
            Refit();
        }

        internal void Reset(string message = "")
        {
            ++Revision;
            A = B = null;
            destinationFirst = false;
            draftChoice = 0;
            LaneA = LaneB = 0;
            Path = null;
            Error = message;
            AutomaticBalance = true;
            AutoFit = Loop = Straight = ReversedA = ReversedB = false;
            alignment = null;
            pendingLoop = null;
            Right = AlignA = AlignB = true;
            Over = false;
            explicitClearance = false;
            DeckHeight = StockDeckHeight;
            Clearance = DefaultClearance;
            Radius = 51;
            MinimumRadius = 0;
            AutoRadius = true;
            JoinAngle = null;
            branchRetries = supportRetries = 0;
            explicitShape = explicitSide = false;
            ClearGrade();
            ClearLaneChanges();
            ShiftA = ShiftB = RoomA = RoomB = SlideSpan = 0;
            HoldingPicks = Slide = Eased = false;
            Spiral = DesignValue.DefaultSpiral;
            Transition = DesignValue.DefaultTransition;
            Bend = BendAlong = 0;
        }

        internal void RemapChoices(Func<int, int> remap)
        {
            highwayChoice = remap(highwayChoice);
            streetChoice = remap(streetChoice);
            pendingChoice = remap(pendingChoice);
            draftChoice = remap(draftChoice);
            AfterA = remap(AfterA);
            AfterB = remap(AfterB);
        }

        internal void Pick(HighwayLanes road, Repick replacing = Repick.None)
        {
            if (replacing != Repick.None && B != null)
            {
                Reposition(road, replacing == Repick.A);
                return;
            }
            if (A == null || replacing != Repick.None)
            {
                // A single destination-first pick also lives in slot A.
                if (A != null)
                {
                    if (A.Track != road.Track || A.Path || road.Path) draftChoice = 0;
                    ++Revision;
                }
                A = road;
                LaneA = road.NearestLane;
                Error = "";
            }
            else if (B == null && SelectDestination(road)) Refit();
        }

        private static bool Overlaps(HighwayLanes a, HighwayLanes b) =>
            a != null && b != null && (a.Edge == b.Edge || a.AtJunction && a.JunctionNode == b.JunctionNode || a.Transition != null &&
            (b.Edge == a.Transition.Narrow.Id || a.Transition.Node == b.Transition?.Node ||
             a.Transition.Narrow.Id == b.Transition?.Narrow.Id) || b.Transition?.Narrow.Id == a.Edge);

        internal bool UsesStart(HighwayLanes road) => Overlaps(A, road);

        internal void SwapEnds(HighwayLanes start, HighwayLanes end)
        {
            if (B == null) return;
            (LaneA, LaneB) = (Math.Min(LaneB, start.Count), Math.Min(LaneA, end.Count));
            (A, B) = (start, end);
            (ReversedA, ReversedB) = (ReversedB, ReversedA);
            (AlignA, AlignB) = (AlignB, AlignA);
            (ChangeA, ChangeB) = (ChangeB, ChangeA);
            (AfterA, AfterB) = (AfterB, AfterA);
            if (BalanceCount > 0) UpdateBalance(BalanceCount);
            destinationFirst = false;
            Bend = -Bend;
            BendAlong = -BendAlong;
            alignment = null;
            if (Loop) Right = !Right;
            Refit();
        }

        // A branch can take a subset of a wider line.
        internal string DestinationError(HighwayLanes road, Repick replacing = Repick.None)
        {
            var anchor = replacing != Repick.None && B == null ? null : replacing == Repick.A ? B : A;
            if (anchor == null) return null;
            string point = replacing == Repick.A ? "A" : "B";
            if (anchor.Path != road.Path || anchor.Track != road.Track)
            {
                if (anchor.Path) return $"Pick another path at {point}.";
                string other = replacing == Repick.A ? "B" : "A";
                return anchor.Rail ? $"Pick the same kind of track as {other}." : $"Pick another road to connect to {other}.";
            }
            if (anchor.Path && anchor.Opposite != road.Opposite)
                return anchor.Opposite == 0 ? $"Choose another one-way path at {point}." : $"Choose a two-way path at {point}.";
            if (Overlaps(anchor, road))
                return anchor.Path ? $"Pick a different path section at {point}." :
                    anchor.Rail ? $"Pick {point} on a different track section." : $"Choose a different road section for {point}.";
            return null;
        }

        private bool SelectDestination(HighwayLanes road)
        {
            string error = DestinationError(road);
            if (error != null) { Error = error; return false; }
            destinationFirst = PickingSource && (road.OpenOneWay && !road.DestinationEnd || road.Rail && road.Along);
            if (destinationFirst)
            {
                B = A;
                LaneB = LaneA;
                A = road;
                LaneA = road.NearestLane;
            }
            else
            {
                B = road;
                LaneB = road.NearestLane;
            }
            if (BalanceCount > 0) UpdateBalance(BalanceCount);
            // An outward pair can make a single sweeping return. Suggest
            // Loop for the remaining backwards picks, respecting manual choices.
            if (!explicitShape) Loop = !CanJoinDirectly(JoinPose(true, true, CanReverseA), JoinPose(false, true, CanReverseB));
            Error = "";
            return true;
        }

        // Hovering either end must never change the committed selection.
        internal ConnectSession Candidate(HighwayLanes second, Repick replacing = Repick.None)
        {
            var trial = (ConnectSession)MemberwiseClone();
            if (replacing != Repick.None)
            {
                trial.Pick(second, replacing);
                return trial;
            }
            // RoadPlan.Align fits the loop once using the actual junction
            // angles and runway. A separate lane-only fit would be discarded
            // on every mouse move, including its full intersection grid.
            if (trial.A == null || trial.B != null || !trial.SelectDestination(second)) return trial;
            if (!trial.Loop) trial.Refit();
            return trial;
        }

        // Keep shape, radius and A's edited lane. A grade or midpoint
        // override belongs to the specific pair of picks that defined it.
        internal bool StepBack(string message = null)
        {
            if (B != null)
            {
                if (destinationFirst)
                {
                    A = B;
                    LaneA = LaneB;
                    ChangeA = AfterA = 0;
                    destinationFirst = false;
                }
                B = null;
                LaneB = ChangeB = AfterB = 0;
                AlignB = true;
                ReversedB = false;
            }
            else if (A != null) { A = null; LaneA = draftChoice = 0; AlignA = true; ReversedA = false; ClearLaneChanges(); }
            else return false;
            ClearGrade();
            Refit();
            if (message != null) Error = message;
            return true;
        }

        internal void SetRadius(double value, bool automatic = false)
        {
            if (!Loop || double.IsNaN(value) || Math.Abs(value) > float.MaxValue) return;
            value = Math.Max(.01, Math.Max(MinimumRadius, value));
            if (Radius == value && automatic == AutoRadius) return;
            Radius = value;
            AutoRadius = automatic;
            Refit();
        }

        internal ConnectPath Profile(ConnectPath path, double flatStart = 0, double flatEnd = 0,
            Func<LanePose, bool> clearStart = null, Func<LanePose, bool> clearEnd = null,
            double contactA = 0, double contactB = 0)
        {
            double z = path.At(0).Z, end = path.At(path.Length).Z;
            flatStart = NativeFit.Landing(path, flatStart, false, UseStockForkA ? clearStart : null);
            flatEnd = NativeFit.Landing(path, flatEnd, true, UseStockForkB ? clearEnd : null);
            double initial = AutoGrade ?
                VerticalCurve.CrestGrade(z, end, path.Length, flatStart, flatEnd, contactA, contactB) : Grade;
            var vertical = VerticalCurve.Crest(z, end, path.Length, initial,
                ByHeight ? z + Rise : (double?)null, out double sustained, flatStart, flatEnd, contactA, contactB);
            Grade = sustained;
            Rise = vertical.Height(.5 * path.Length) - z;
            return path.WithVertical(vertical);
        }

        private void ClearGrade()
        {
            Grade = Rise = 0;
            explicitGrade = ByHeight = false;
        }

        private void ClearLaneChanges()
        {
            BalanceCount = ChangeA = ChangeB = AfterA = AfterB = 0;
        }

        // An automatic fit can have a nonzero grade, lane changes, a large
        // radius or a left turn. Only explicit overrides need resetting.
        internal bool CanResetValues => HasBend || !AutoGrade || !AutomaticBalance || AfterA != 0 || AfterB != 0 ||
            LaneA != (A?.NearestLane ?? 0) || LaneB != (B?.NearestLane ?? 0) ||
            !AlignA || !AlignB || ReversedA || ReversedB || Over || Slide || explicitSide ||
            explicitClearance || !AutoRadius || CentreMoved || pendingLoop.HasValue ||
            alignment?.BendEdited(true) == true || alignment?.BendEdited(false) == true;

        private void ResetOverrides()
        {
            ReversedA = ReversedB = Slide = explicitSide = Over = explicitClearance = false;
            Right = AlignA = AlignB = AutomaticBalance = AutoRadius = true;
            alignment = null;
            Radius = 51;
            Bend = BendAlong = 0;
            Clearance = OnGrid(DeckHeight);
            ClearGrade();
        }

        internal void ResetValues()
        {
            // Keep the selected shape, network type and both map contacts.
            LaneA = A?.NearestLane ?? 0;
            LaneB = B?.NearestLane ?? 0;
            if (!AutomaticBalance) ClearLaneChanges();
            else AfterA = AfterB = 0;
            ResetOverrides();
            Refit();
        }

        // Balance each available mainline independently. Missing variants,
        // attached roads and a single remaining lane fall back to sharing.
        internal void SuggestBalance(int lanes, bool canDrop, bool canAdd)
        {
            if (!AutomaticBalance && BalanceCount == 0) return;
            int a = lanes > 0 && canDrop && A?.CanChangeLanes == true && A.Count > lanes ? -lanes : 0;
            int b = lanes > 0 && canAdd && B?.CanChangeLanes == true && B.Count + lanes <= DesignValue.MaxLanes ? lanes : 0;
            if (a != ChangeA) AfterA = 0;
            if (b != ChangeB) AfterB = 0;
            ChangeA = a;
            ChangeB = b;
            BalanceCount = a == 0 && b == 0 ? 0 : lanes;
        }

        // Explicit lane choices take precedence until reset.
        internal void ResizeLaneChanges(int lanes)
        {
            if (AutomaticBalance || A == null || A.Rail || A.Path) return;
            if (BalanceCount > 0) { Balance(lanes); return; }
            // Manual Add and Remove describe a whole connector group too.
            // Retain the choice of side when switching connector widths.
            int Resize(int change, int count) => change == 0 ? 0 :
                change < 0 ? -Math.Min(lanes, count - 1) : Math.Min(lanes, DesignValue.MaxLanes - count);
            int a = Resize(ChangeA, A.Count), b = Resize(ChangeB, B?.Count ?? 1);
            if (a != ChangeA) AfterA = 0;
            if (b != ChangeB) AfterB = 0;
            ChangeA = a;
            ChangeB = b;
        }

        internal void Balance(int lanes)
        {
            AutomaticBalance = false;
            UpdateBalance(lanes);
            Refit();
        }

        // The manual Balance button must be feasible at both selected ends.
        // Back can temporarily clear B while retaining A's lane choice.
        internal bool CanBalance(int lanes) => lanes > 0 && A != null && !A.Path && !A.Rail && (!A.CanChangeLanes || A.Count > lanes) &&
            (B == null || !B.CanChangeLanes || B.Count + lanes <= DesignValue.MaxLanes);

        private void UpdateBalance(int lanes)
        {
            if (!CanBalance(lanes))
            {
                ClearLaneChanges();
                return;
            }
            int a = A.CanChangeLanes ? -lanes : 0, b = B != null && B.CanChangeLanes ? lanes : 0;
            if (ChangeA != a) AfterA = 0;
            if (ChangeB != b) AfterB = 0;
            ChangeA = a;
            ChangeB = b;
            BalanceCount = lanes;
        }

        internal void Reposition(HighwayLanes road, bool first)
        {
            var prior = first ? A : B;
            // The map picker follows the connected road and stops at forks.
            if (prior == null || road == null || road.Track != prior.Track || road.Path != prior.Path || Overlaps(road, first ? B : A) ||
                prior.Edge == road.Edge && prior.JunctionNode == road.JunctionNode && prior.Transition?.Node == road.Transition?.Node &&
                prior.Reversed == road.Reversed && (first ? LaneA : LaneB) == road.NearestLane &&
                Math.Abs(prior.Station - road.Station) < .0005f) return;
            if (first)
            {
                A = road;
                LaneA = road.NearestLane;
                if (!A.CanChangeLanes || A.Reversed != prior.Reversed || A.Edge != prior.Edge) ChangeA = AfterA = 0;
            }
            else
            {
                B = road;
                LaneB = road.NearestLane;
                if (!B.CanChangeLanes || B.Reversed != prior.Reversed || B.Edge != prior.Edge) ChangeB = AfterB = 0;
            }
            if (BalanceCount > 0) UpdateBalance(BalanceCount);
            Refit();
        }

        // A road curve is fitted again at the actual fork mouths. Either
        // tangent can be flipped independently of the lane's travel direction.
        private bool RoadCurve => !Straight && !Loop && A != null && !A.Rail && !A.Path;
        internal bool CanAlign => B != null && (Path != null || Loop || RoadCurve);

        private bool CanJoinDirectly(LanePose a, LanePose b)
        {
            double x = b.X - a.X, y = b.Y - a.Y;
            return a.Tx * x + a.Ty * y > 0 && b.Tx * x + b.Ty * y > 0 ||
                (Straight ? ConnectSolver.Opposing(a, b) : ConnectSolver.ReturnTurn(a, b));
        }

        internal void Edit(string command, ConnectPath display = null)
        {
            if (command == "reset") { Reset(); return; }
            var measured = display ?? Path;
            if (DesignValue.GeometryEdit(command, Angle, Transition, Spiral, out string field, out double number))
            {
                if (field == "angle") JoinAngle = number;
                else if (field == "spiral") Spiral = (int)number;
                else Transition = (int)number;
            }
            else if (DesignValue.Read(command, out field, out number))
            {
                switch (field)
                {
                    case "clearance" when Loop: explicitClearance = true; Clearance = Math.Max(MinClearance, number); break;
                    case "radius" when Loop: SetRadius(number); return;
                    case "approachA" when Loop: SetApproach(true, number); return;
                    case "approachB" when Loop: SetApproach(false, number); return;
                    case "a" when A != null: LaneA = DesignValue.Whole(number, 1, A.Count); break;
                    case "b" when B != null: LaneB = DesignValue.Whole(number, 1, B.Count); break;
                    case "bend": Bend = number; break;
                    case "bendAlong": BendAlong = number; break;
                    case "grade": explicitGrade = true; ByHeight = false; Grade = number; break;
                    case "rise": ByHeight = true; Rise = number; break;
                    case "changeA" when A != null: AutomaticBalance = false; ChangeA = DesignValue.LaneChange(number); AfterA = BalanceCount = 0; break;
                    case "changeB" when B != null: AutomaticBalance = false; ChangeB = DesignValue.LaneChange(number); AfterB = BalanceCount = 0; break;
                    case "afterA": AfterA = DesignValue.Whole(number, 0, int.MaxValue); break;
                    case "afterB": AfterB = DesignValue.Whole(number, 0, int.MaxValue); break;
                    default: return;
                }
            }
            else if (command == "angleAuto") JoinAngle = null;
            else if (command == "gradeAuto") ClearGrade();
            else if (command == "reverseA" && !Straight && !Loop && A?.CurveBranch == true) ReversedA = !ReversedA;
            else if (command == "reverseB" && !Straight && !Loop && B?.CurveBranch == true) ReversedB = !ReversedB;
            else if (command == "alignA" && A?.Transition != null) AlignA = !AlignA;
            else if (command == "alignB" && B?.Transition != null) AlignB = !AlignB;
            else if (command == "straight" || command == "curve" || command == "loop" || command == "auto")
            {
                AutoFit = command == "auto";
                if (AutoFit) Bend = BendAlong = 0;
                explicitShape = true;
                Straight = command == "straight";
                Loop = command == "loop";
            }
            else if (Loop && (command == "left" || command == "right"))
            { Right = command == "right"; explicitSide = true; }
            else if (Loop && (command == "over" || command == "under")) Over = command == "over";
            else if (Loop && (command == "clearance+" || command == "clearance-"))
            {
                double value = DesignValue.Step(Clearance, command == "clearance+", ElevationStep);
                if (value >= MinClearance) { explicitClearance = true; Clearance = value; }
            }
            else if (Loop && command == "centreAuto") { pendingLoop = null; alignment = null; }
            else if (Loop && alignment != null && (command == "approachA+" || command == "approachA-" ||
                command == "approachB+" || command == "approachB-" || command == "approachAAuto" || command == "approachBAuto"))
            {
                bool first = command[8] == 'A';
                SetApproach(first, command.Length > 10 ? (double?)null :
                    DesignValue.Step(alignment.BendRadius(first), command[9] == '+', 1));
                return;
            }
            else if (Loop && (command == "autoRadius" || command == "fitGrade"))
            {
                if (command == "fitGrade") ClearGrade();
                AutoRadius = true;
                alignment = null;
                if (B == null) Radius = 51;
            }
            else if (Loop && (command == "slide" || command == "fixed")) Slide = command == "slide";
            else if (command == "g2" || command == "g3") Eased = command == "g3";
            else if (Loop && (command == "radius-" || command == "radius+" ||
                              command == "radius-5" || command == "radius+5"))
            {
                int step = command.Length == 8 ? 5 : 1;
                SetRadius(Radius + (command[6] == '+' ? step : -step));
                return;
            }
            else if (A == null) return;
            else if (command == "a-" || command == "a+")
                LaneA = Math.Max(1, Math.Min(A.Count, LaneA + (command == "a+" ? 1 : -1)));
            else if (B == null) return;
            else switch (command)
            {
                case "b-": LaneB = Math.Max(1, LaneB - 1); break;
                case "b+": LaneB = Math.Min(B.Count, LaneB + 1); break;
                case "bend-": Bend -= 2; break;
                case "bend+": Bend += 2; break;
                case "byGrade": explicitGrade = true; ByHeight = false; break;
                case "byHeight": ByHeight = true; break;
                case "grade-":
                case "grade+": explicitGrade = true; ByHeight = false; Grade = DesignValue.Step(Grade, command == "grade+", .5); break;
                case "rise-": case "rise+":
                    Rise = DesignValue.Step(Rise, command == "rise+", ElevationStep); ByHeight = true; break;
                case "mid-" when measured != null:
                case "mid+" when measured != null:
                    ByHeight = true;
                    Rise = DesignValue.Step(measured.At(measured.Length / 2).Z - measured.At(0).Z, command == "mid+", ElevationStep);
                    break;
                case "defaults":
                    ResetOverrides();
                    ClearLaneChanges();
                    AutoFit = Straight = Eased = false;
                    JoinAngle = null;
                    Spiral = DesignValue.DefaultSpiral; Transition = DesignValue.DefaultTransition; break;
                default: return;
            }
            Refit();
        }

        internal bool TryCurve(LanePose a, LanePose b, out ConnectPath path) =>
            TryCurve(a, b, out path, Bend, BendAlong);

        private bool TryCurve(LanePose a, LanePose b, out ConnectPath path, double bend, double along)
        {
            if (!AutoFit) return ConnectSolver.TrySolve(a, b, out path, Straight, Grade, bend, Eased, Transition * .01, along);
            if (!AlignmentSolver.TryConnect(a, b, out path, AlignmentSolver.Preference(A.Rail, A.Path),
                Grade, Eased, Transition * .01, AutoGradeLimit)) return false;
            return bend == 0 && along == 0 || path.TryMoveBend(bend, along, out path);
        }

        private void Refit(bool keepContacts = false)
        {
            if (AutoFit && B != null && !keepContacts && !HasBend)
                Loop = !CanJoinDirectly(JoinPose(true, true, CanReverseA), JoinPose(false, true, CanReverseB));
            if (!keepContacts && (!CentreMoved || !Loop || B == null || !(UseStockForkA || UseStockForkB) || JoinAngle.HasValue))
                branchRetries = 0;
            if (!keepContacts) { HoldingPicks = false; pendingLoop = null; supportRetries = 0; }
            ++Revision;
            Path = null;
            Error = "";
            if (!Loop || B == null)
            {
                alignment = null;
                pendingLoop = null;
                MinimumRadius = 0;
            }

            ShiftA = ShiftB = RoomA = RoomB = SlideSpan = 0;
            if (B == null) return;
            bool curve = !Straight && !Loop;
            LanePose a = JoinPose(true, curve, !Loop && CanReverseA), b = JoinPose(false, curve, !Loop && CanReverseB);
            if (Loop)
            {
                if (!fitAtContacts) FitLoop(a, b, A.Runway(LaneA, true), B.Runway(LaneB, false));
            }
            else if (!RoadCurve && !CanJoinDirectly(a, b))
                Error = "These lanes face away from the connection. Choose Loop to turn back.";
            else if (!TryCurve(a, b, out var path))
            {
                if (AutoFit && !HasBend)
                {
                    Loop = true;
                    if (!fitAtContacts) FitLoop(JoinPose(true, false, false), JoinPose(false, false, false),
                        A.Runway(LaneA, true), B.Runway(LaneB, false));
                }
                else if (!RoadCurve) Error = "No fit for these lanes. Reduce bend or change the picks.";
            }
            else
                Path = Profile(path);
        }

        internal void FitLoop(LanePose a, LanePose b, double roomA, double roomB,
            Func<double, LanePose> moveA = null, Func<double, LanePose> moveB = null,
            double turnA = 0, double turnB = 0, double halfWidth = 0, Func<ConnectPath, bool> accept = null,
            double flatStart = 0, double flatEnd = 0, Func<double> branchStart = null, Func<double> branchEnd = null,
            Func<double> gradeA = null, Func<double> gradeB = null)
        {
            Path = null;
            Error = "";
            ShiftA = ShiftB = 0;
            MinimumRadius = LoopSolver.RadiusFloor(halfWidth);
            RoomA = roomA;
            RoomB = roomB;

            // For close picks the climb can be much steeper than the turn
            // itself. Only when requested, spread the approaches along
            // available straights. Never shift an existing junction.
            double x = b.X - a.X, y = b.Y - a.Y, distance = Math.Sqrt(x * x + y * y);
            SlideSpan = distance;
            double ua = Math.Atan2(a.Ty, a.Tx) - turnA, ub = Math.Atan2(b.Ty, b.Tx) - turnB;
            if (Slide && !HoldingPicks && distance > .001)
            {
                double gainA = Math.Max(0, (x * Math.Cos(ua) + y * Math.Sin(ua)) / distance);
                double gainB = Math.Max(0, (x * Math.Cos(ub) + y * Math.Sin(ub)) / distance);
                double deficit = Math.Max(0, SlideTarget - distance);
                double shareA = Math.Min(gainA * roomA, Math.Max(deficit / 2, deficit - gainB * roomB));
                double shareB = Math.Min(gainB * roomB, Math.Max(0, deficit - shareA));
                if (gainA > .01 && shareA > .001) ShiftA = Math.Min(roomA, shareA / gainA);
                if (gainB > .01 && shareB > .001) ShiftB = Math.Min(roomB, shareB / gainB);
                LanePose Shift(LanePose p, double d, double angle) =>
                    new LanePose(p.X + d * Math.Cos(angle), p.Y + d * Math.Sin(angle), p.Z, p.Tx, p.Ty);
                if (ShiftA > 0) a = moveA != null ? moveA(ShiftA) : Shift(a, -ShiftA, ua);
                if (ShiftB > 0) b = moveB != null ? moveB(ShiftB) : Shift(b, ShiftB, ub);
            }

            // A crossover has no unique radius. Size the arc in proportion
            // to the picked span, allowing for both outside road edges.
            // The result is a starting value, never a limit on manual input.
            if (AutoRadius && !CentreMoved && supportRetries == 0)
                Radius = LoopSolver.SuggestRadius(distance, 2 * halfWidth);
            Radius = Math.Max(MinimumRadius, Radius);
            // Changing the height or swapping decks must not swing the
            // crossing sideways while Auto is selected. The solver checks
            // the actual contacts, width, turn and spirals before reuse.
            var previous = alignment;
            double limit = AutoRadius && !CentreMoved ? AutoGradeLimit : double.PositiveInfinity;
            // Evaluate after sliding, when both lane contacts are final.
            double tangentA = branchStart?.Invoke() ?? 0, tangentB = branchEnd?.Invoke() ?? 0;
            double contactA = gradeA?.Invoke() ?? 0, contactB = gradeB?.Invoke() ?? 0;
            flatStart = Math.Max(flatStart, tangentA);
            flatEnd = Math.Max(flatEnd, tangentB);
            bool Fit(double radius, bool? side, double gradeLimit, Func<ConnectPath, bool> check, out ConnectPath path) =>
                LoopSolver.TryCrossing(a, b, radius, side, Over, Clearance, explicitGrade ? Grade : 0,
                    ByHeight ? Rise : (double?)null, out path, Eased, Spiral * .01, halfWidth, check, previous,
                    clampToMinimum: true, flatStart: flatStart, flatEnd: flatEnd, gradeLimit: gradeLimit,
                    tangentStart: tangentA, tangentEnd: tangentB, contactGradeA: contactA, contactGradeB: contactB);
            ConnectPath result = null;
            if (pendingLoop.HasValue)
            {
                var edit = pendingLoop.Value;
                pendingLoop = null;
                if (edit.centre.HasValue)
                {
                    var target = edit.centre.Value;
                    var at = edit.origin;
                    DragWithin(target.x - at.X, target.y - at.Y, (dx, dy) =>
                    {
                        ConnectPath trial;
                        bool ok = edit.bend.HasValue ?
                            LoopSolver.TryMoveBend(previous, edit.bend.Value, at.X + dx, at.Y + dy, out trial, accept) :
                            LoopSolver.TryReposition(previous, at.X + dx, at.Y + dy, out trial, accept);
                        if (ok) result = trial;
                        return ok;
                    });
                }
                else if (!edit.bend.HasValue)
                {
                    double initial = previous.Radius;
                    DragWithin(edit.radius.Value - initial, 0, (change, _) =>
                    {
                        if (!Fit(Math.Max(MinimumRadius, initial + change), previous.Right, double.PositiveInfinity, accept, out var trial))
                            return false;
                        result = trial;
                        return true;
                    }, slide: false);
                    if (result != null) AutoRadius = false;
                }
                else LoopSolver.TryResizeBend(previous, edit.bend.Value, edit.radius, out result, accept);
            }
            bool? side = explicitSide ? Right : (bool?)null;
            if (result == null && !Fit(Radius, side, limit, accept, out result) &&
                (accept == null || !Fit(Radius, side, limit, null, out result)))
            {
                Error = Slide ? "Move either point farther along the road or reverse the loop." :
                    "Move either point farther along the road or allow the ends to slide.";
                return;
            }
            Path = result;
            alignment = result.Crossing;
            Radius = alignment.Radius;
            MinimumRadius = LoopSolver.RadiusFloor(halfWidth, result.Crossing.CrossingAngle, Spiral * .01, Eased);
            Right = result.Crossing.Right;
            Grade = result.Crossing.LowerGrade;
            Rise = result.Crossing.LowerRise;
        }
    }
}
