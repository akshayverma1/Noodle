using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class NetworkDesign
    {
        private bool RetargetSlope, positionedPeak;
        internal SlopeShape SlopeMode;
        internal SlopeProfile Slope;
        internal double[] Stations;
        internal bool FromEnd;
        internal double EaseIn = SlopeProfile.DefaultEase, EaseOut = SlopeProfile.DefaultEase;
        private bool? nodeChoice;
        internal bool HasNodeChoice => nodeChoice.HasValue;
        internal bool SlideNodes, LimitHeight;
        internal double HeightLimit, PeakMetres, LevelMetres;
        internal bool LimitActive => LimitHeight && !ByHeight && SlopeMode != SlopeShape.Between;
        internal double MinPeak => Math.Min(.1, Stations[Chain.Count] / 3);
        internal double MaxPeak => Stations[Chain.Count] - MinPeak;
        internal double DeckLimit => MaxPeak - (LimitActive ? MinPeak : PeakMetres);

        private double DefaultSlopeRise
        {
            get
            {
                // A replacement pick can arrive before the route is surveyed.
                double delta = Chain == null ? EndPick.Position.y - Pick.Position.y :
                    Chain.Axis(Chain.Count - 1).d.y - Chain.Axis(0).a.y;
                return SlopeMode == SlopeShape.Crest ? Math.Max(0, delta) + ConnectSession.DefaultClearance :
                    FromEnd ? -delta : delta;
            }
        }

        private bool SlopeValuesChanged => HasNodeChoice ||
            EaseIn != SlopeProfile.DefaultEase || EaseOut != SlopeProfile.DefaultEase ||
            SlopeMode != SlopeShape.Between && (LimitHeight || !ByHeight || Rise != DefaultSlopeRise ||
                SlopeMode == SlopeShape.Crest && (positionedPeak || LevelMetres > 0));

        private void ResetSlope()
        {
            Slope = null;
            SlopeMode = SlopeShape.Between;
            Stations = null;
            FromEnd = false;
            ResetSlopeValues();
        }

        private void ResetSlopeValues()
        {
            RetargetSlope = positionedPeak = false;
            EaseIn = EaseOut = SlopeProfile.DefaultEase;
            nodeChoice = null;
            PeakMetres = LevelMetres = 0;
            HeightLimit = ConnectSession.DefaultClearance;
            SlideNodes = LimitHeight = false;
            Grade = Rise = 0;
            ByHeight = false;
            if (SlopeMode != SlopeShape.Between) SetDefaultSlopeHeight();
        }

        private void SetDefaultSlopeHeight()
        {
            Rise = DefaultSlopeRise;
            ByHeight = true;
            if (SlopeMode != SlopeShape.Crest) return;
            positionedPeak = false;
            if (Chain != null && Stations != null) SetStops(Stations[Chain.Count] * .5, 0);
        }

        // Leave room to move freely between closely spaced nodes.
        private bool WithinSnap(double at, double station)
        {
            int i = Array.BinarySearch(Stations, station);
            double gap = at < station ? station - Stations[i - 1] : Stations[i + 1] - station;
            return Math.Abs(at - station) <= Math.Min(HighwayLanes.SnapMetres, gap * .2);
        }

        private void SetStops(double at, double deck, bool manual = false, bool snapInput = false)
        {
            PeakMetres = Math.Max(MinPeak, Math.Min(MaxPeak, at));
            LevelMetres = Math.Max(0, Math.Min(MaxPeak - PeakMetres, deck));
            if (Chain.Count == 1)
            {
                if (nodeChoice == false) nodeChoice = null;
                SlideNodes = true;
                return;
            }
            var snap = SlopeStations.SnapLevel(Stations, PeakMetres, PeakMetres + LevelMetres);
            if (SnapSlope && snapInput)
            {
                // Moving the crest carries the level run. Either the requested
                // end or its translated position may already be near a node.
                double end = PeakMetres + LevelMetres;
                if (!LimitActive && WithinSnap(PeakMetres, snap.Start))
                {
                    PeakMetres = snap.Start;
                    LevelMetres = Math.Min(LevelMetres, MaxPeak - PeakMetres);
                }
                if (LevelMetres > 0 && snap.End > PeakMetres &&
                    (WithinSnap(end, snap.End) || WithinSnap(PeakMetres + LevelMetres, snap.End)))
                    LevelMetres = snap.End - PeakMetres;
            }
            bool onNodes = Math.Abs(snap.Start - PeakMetres) < .005 &&
                Math.Abs(snap.End - (PeakMetres + LevelMetres)) < .005;
            // Leaving a node releases Keep. Only an explicit Change should
            // persist after the same drag comes back onto existing nodes.
            if (manual && !onNodes && nodeChoice == false) nodeChoice = null;
            if (nodeChoice == false || onNodes)
            {
                PeakMetres = snap.Start;
                LevelMetres = snap.End - snap.Start;
            }
            SlideNodes = nodeChoice ?? !onNodes;
        }

        internal double ProjectStation(float2 at)
        {
            double distance = double.PositiveInfinity, station = 0;
            for (int i = 0; i < Chain.Count; ++i)
            {
                var c = Chain.Axis(i);
                float d = MathUtils.Distance(c.xz, at, out float t);
                if (!(d < distance)) continue;
                distance = d;
                station = Stations[i] + MathUtils.Length(MathUtils.Cut(c, new float2(0, t)).xz);
            }
            return station;
        }

        // Commands can arrive together before the next preview. Keep the
        // requested stops in metres independent of the last rendered slope.
        // An end grade is always measured away from the held point.
        private bool EditSlope(string command)
        {
            if (command == "flipSlope" && EndPick != null)
            {
                (Pick, EndPick) = (EndPick, Pick);
                ClearRoutes();
                pickedStartLast = false;
                EndPick.FollowEdge = false;
                if (SlopeMode == SlopeShape.Between) (EaseIn, EaseOut) = (EaseOut, EaseIn);
                else if (SlopeMode == SlopeShape.End) FromEnd = !FromEnd;
                else if (Slope?.Shape == SlopeShape.Crest)
                {
                    PeakMetres = Slope.Length - Slope.LevelEnd;
                    Rise += Slope.Start - Slope.End;
                    ByHeight = positionedPeak = true;
                    RetargetSlope = true;
                }
                return true;
            }
            if (command == "slope-between") { SlopeMode = SlopeShape.Between; return true; }
            if (!DesignValue.Read(command, out string field, out double number))
            {
                switch (command)
                {
                    case "easeIn+": case "easeIn-":
                        field = "easeIn"; number = DesignValue.Step(EaseIn, command == "easeIn+", 5); break;
                    case "easeOut+": case "easeOut-":
                        field = "easeOut"; number = DesignValue.Step(EaseOut, command == "easeOut+", 5); break;
                    default: field = ""; break;
                }
            }
            if (field == "easeIn" || field == "easeOut")
            {
                if (field == "easeIn") EaseIn = Math.Max(0, Math.Min(100 - EaseOut, number));
                else EaseOut = Math.Max(0, Math.Min(100 - EaseIn, number));
                return true;
            }
            if (Slope == null || Stations == null || Chain == null) return false;
            int last = Chain.Count;
            if (command == "slope-crest")
            {
                if (SlopeMode != SlopeShape.Crest)
                {
                    SlopeMode = SlopeShape.Crest;
                    SetDefaultSlopeHeight();
                }
                return true;
            }
            if (command == "slope-end")
            {
                if (SlopeMode != SlopeShape.End)
                {
                    // Prefer moving the open end when only one is open.
                    FromEnd = Chain.Degrees[0] == 1 && Chain.Degrees[last] > 1;
                    SlopeMode = SlopeShape.End;
                    SetDefaultSlopeHeight();
                }
                return true;
            }
            if ((command == "hold-a" || command == "hold-b") && SlopeMode == SlopeShape.End)
            {
                FromEnd = command == "hold-b";
                return true;
            }
            if (command == "nodes-auto") { nodeChoice = null; return true; }
            if (command == "nodes-slide" || command == "nodes-keep")
            {
                nodeChoice = SlideNodes = command == "nodes-slide";
                if (SlopeMode == SlopeShape.Crest)
                {
                    if (LimitActive && nodeChoice == false) ByHeight = true;
                    SetStops(PeakMetres, LevelMetres);
                }
                return true;
            }
            if (command == "limit-on" || command == "limit-off")
            {
                LimitHeight = command == "limit-on";
                if (!LimitHeight && SlopeMode == SlopeShape.Crest) SetStops(PeakMetres, LevelMetres);
                return true;
            }
            if (command == "limit+" || command == "limit-")
            {
                HeightLimit = Math.Max(.01, DesignValue.Step(HeightLimit, command == "limit+", ElevationStep));
                return true;
            }
            if (field == "limit")
            {
                if (number > 0) HeightLimit = number;
                return true;
            }
            if (SlopeMode != SlopeShape.Crest) return false;
            if (command == "peak+" || command == "peak-" || field == "peak")
            {
                // A grade and a height limit already determine the crest
                // position. A manual drag keeps the attained rise instead.
                if (LimitActive) ByHeight = true;
                positionedPeak = true;
                SetStops(field == "peak" ? number : DesignValue.Step(PeakMetres, command == "peak+", 1),
                    LevelMetres, manual: true, snapInput: field == "peak");
                return true;
            }
            if (command == "deck+" || command == "deck-" || field == "deck")
            {
                double deck = field == "deck" ? number : DesignValue.Step(LevelMetres, command == "deck+", 1);
                deck = Math.Min(DeckLimit, Math.Max(0, deck));
                positionedPeak = true;
                // Under a height limit the solver chooses the start. Use the
                // displayed start to capture the end of the flat section.
                double at = LimitActive ? Math.Min(PeakMetres, (Stations[last] - deck) * .5) : PeakMetres;
                SetStops(at, deck, manual: true, snapInput: field == "deck");
                return true;
            }
            return false;
        }

        private string PrepareSlope(EntityManager em, out RoadPlan plan)
        {
            plan = null;
            Slope = null;
            Stations = null;
            Chain = SelectedRun(em);
            if (Chain == null) return "There’s no connected route between these nodes.";
            var start = Chain.Axis(0);
            int n = Chain.Count;
            var last = Chain.Axis(n - 1);
            var distances = new double[n + 1];
            for (int i = 0; i < n; ++i)
            {
                // Grade runs along the horizontal arc, not the chord or
                // the old three-dimensional length.
                float length = MathUtils.Length(Chain.Axis(i).xz);
                if (!(length > .001f)) return "One of these sections has no horizontal length.";
                distances[i + 1] = distances[i] + length;
            }
            Stations = distances;
            bool crest = SlopeMode == SlopeShape.Crest;
            if (crest && PeakMetres == 0) SetDefaultSlopeHeight();
            if (RetargetSlope)
            {
                RetargetSlope = false;
                if (crest) SetStops(PeakMetres, LevelMetres);
            }
            double entry = Chain.BoundaryGrade(em, true) ?? 0;
            double exit = Chain.BoundaryGrade(em, false) ?? 0;
            // Define the profile before choosing which nodes will carry it.
            // A single section can have both a crest and a level run.
            if (crest)
            {
                if (LimitActive && nodeChoice != false) SetStops((Stations[n] - LevelMetres) * .5, LevelMetres);
                distances = LevelMetres > 0
                    ? new[] { 0, PeakMetres, PeakMetres + LevelMetres, Stations[n] }
                    : new[] { 0, PeakMetres, Stations[n] };
            }
            List<double> junctions = null;
            if (nodeChoice != false && (LimitActive || crest && !positionedPeak))
                for (int i = 1; i < n; ++i)
                    if (Chain.Degrees[i] > 2) (junctions ??= new List<double>()).Add(Stations[i]);
            Slope = new SlopeProfile(distances, start.a.y, last.d.y, entry, exit, SlopeMode, null,
                ByHeight, ByHeight ? Rise : Grade, FromEnd, 1, distances.Length - 2,
                LimitActive ? HeightLimit : (double?)null, junctions, easeIn: EaseIn, easeOut: EaseOut);
            Grade = Slope.Grade;
            Rise = Slope.Rise;
            if (crest) PeakMetres = Slope.LevelStart;
            SlideNodes = nodeChoice ?? NeedsNodeChanges();
            if (!FitSlope(em, out distances, out var fitted, out var indices))
                return "The slope couldn’t follow this bend.";
            var positions = new Dictionary<Entity, float3>();
            for (int i = 0; i <= n; ++i)
            {
                var id = Chain.NodeAt(i);
                int j = indices?[i] ?? i;
                var pos = em.GetComponentData<Node>(id).m_Position;
                if (distances[j] != Stations[i]) pos = fitted[j].a;
                pos.y = (float)Slope.Height(distances[j]);
                positions.Add(id, pos);
            }
            if (SlideNodes)
            {
                var before = indices;
                bool Retain(int i)
                {
                    double x = distances[before[i]];
                    double at = Slope.FromEnd ? Slope.Length - x : x;
                    return Math.Abs(at - Slope.LevelStart) < .001 || Math.Abs(at - Slope.LevelEnd) < .001;
                }
                fitted = ReduceRun(em, fitted, ref indices, Retain, distances);
            }
            var curves = new LanePose[fitted.Length][];
            for (int i = 0; i < curves.Length; ++i) curves[i] = Points(fitted[i]);
            if (!ConnectPath.TrySurveyConnected(curves, out Path))
                return "The grade profile couldn’t be measured along this route.";

            plan = Relocate(em, positions, fitted, indices);
            if (plan == null) return "A connection at this junction can’t move with the slope.";
            return "Checking slope…";
        }

        private bool NeedsNodeChanges()
        {
            // An existing pair of stops is an intentional crest layout. Leave
            // those nodes in place unless the player explicitly chose Change.
            if (Slope.Shape == SlopeShape.Crest)
                return Array.BinarySearch(Stations, Slope.LevelStart) < 0 ||
                    Array.BinarySearch(Stations, Slope.LevelEnd) < 0;
            if (Slope.Limited && Array.BinarySearch(Stations, Slope.FromEnd ? Slope.Length - Slope.LevelStart : Slope.LevelStart) < 0)
                return true;
            for (int i = 0; i < Chain.Count; ++i)
            {
                double a = Stations[i], b = Stations[i + 1];
                if (MissesProfile(GradeCurve(Chain.Axis(i), a, b), a, b)) return true;
            }
            return false;
        }

        private Bezier4x3 GradeCurve(Bezier4x3 c, double a, double b)
        {
            c.a.y = (float)Slope.Height(a);
            c.d.y = (float)Slope.Height(b);
            c.b.y = c.a.y + (float)(Slope.GradeAt(a) * .01 * math.distance(c.b.xz, c.a.xz));
            c.c.y = c.d.y - (float)(Slope.GradeAt(b, false) * .01 * math.distance(c.d.xz, c.c.xz));
            if (!SlideNodes && Slope.Limited)
            {
                // A height limit may fall between fixed nodes.
                float level = (float)Slope.Height(Slope.FromEnd ? Slope.Length - Slope.LevelStart : Slope.LevelStart);
                float Cap(float y) => Grade > 0 ? math.min(y, level) : math.max(y, level);
                c.b.y = Cap(c.b.y);
                c.c.y = Cap(c.c.y);
            }
            return c;
        }

        private bool MissesProfile(Bezier4x3 c, double start, double end)
        {
            // A cubic can span two easing intervals. Measure its actual
            // height along the road instead of assuming linear parameter t.
            float length = MathUtils.Length(c.xz);
            if (!(length > 0)) return false;
            for (int i = 1; i < 8; ++i)
            {
                float t = i / 8f;
                double at = start + (end - start) * MathUtils.Length(MathUtils.Cut(c, new float2(0, t)).xz) / length;
                if (Math.Abs(MathUtils.Position(c, t).y - Slope.Height(at)) > NativeFit.HeightTolerance) return true;
            }
            return false;
        }

        private bool FitSlope(EntityManager em, out double[] distances, out Bezier4x3[] fitted, out int[] indices)
        {
            int n = Chain.Count;
            if (!SlideNodes)
            {
                indices = null;
                distances = Stations;
                fitted = new Bezier4x3[n];
                for (int i = 0; i < n; ++i) fitted[i] = GradeCurve(Chain.Axis(i), Stations[i], Stations[i+1]);
                return true;
            }

            var pins = new List<int>();
            for (int i = 1; i < n; ++i)
            {
                var incoming = Chain.Axis(i - 1);
                var outgoing = Chain.Axis(i);
                float2 a = math.normalizesafe(incoming.d.xz - incoming.c.xz);
                float2 b = math.normalizesafe(outgoing.b.xz - outgoing.a.xz);
                if (Chain.Degrees[i] != 2 || Chain.Sections[i - 1].Type != Chain.Sections[i].Type ||
                    !ElevationProfile.SameStructure(em, Chain.Sections[i - 1].Id, Chain.Sections[i].Id,
                        Chain.Reverse[i - 1] != Chain.Reverse[i]) ||
                    math.dot(a, b) < .9999f || math.distance(incoming.d.xz, outgoing.a.xz) > .01f)
                    pins.Add(i);
            }
            // Reuse movable nodes first. Require an extra easing point only
            // when the resulting section actually misses the profile.
            var extra = new HashSet<double>();
            var easing = new List<double>(SlopeStations.EasingPoints(Slope));
            while (true)
            {
                distances = SlopeStations.Change(Stations, Slope, pins, out indices, extra);
                fitted = new Bezier4x3[distances.Length - 1];
                bool retry = false;
                for (int i = 0; i < fitted.Length; ++i)
                {
                    double a = distances[i], b = distances[i+1];
                    if (!StationCurve.TryFit(Chain, Stations, a, b, out var c))
                    {
                        // Keep the original alignment where a longer cubic
                        // cannot reproduce the bend, splitting it in place.
                        if (pins.Count == n - 1) return false;
                        pins.Clear();
                        for (int k = 1; k < n; ++k) pins.Add(k);
                        retry = true;
                        break;
                    }
                    fitted[i] = GradeCurve(c, a, b);
                    if (easing.Count == 0 || !MissesProfile(fitted[i], a, b)) continue;
                    foreach (double at in easing)
                        if (at > a + 1e-6 && at < b - 1e-6 && extra.Add(at)) retry = true;
                }
                if (!retry) return true;
            }
        }
    }
}
