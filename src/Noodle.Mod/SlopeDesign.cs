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
        internal double? Ease;
        internal int Peak, FlatTo;
        internal bool SlideNodes, LimitHeight;
        internal double HeightLimit, PeakMetres, LevelMetres;
        internal bool LimitActive => LimitHeight && !ByHeight && SlopeMode != SlopeShape.Between;
        internal double MinPeak => SlideNodes ? .1 : Stations[1];
        internal double MaxPeak => SlideNodes ? Stations[Chain.Count] - .1 : Stations[Chain.Count - 1];
        internal double DeckLimit => Chain.Count < 3 ? 0 : LimitActive ? MaxPeak - MinPeak : Math.Max(0, MaxPeak - PeakMetres);

        private void ResetSlope()
        {
            Slope = null;
            RetargetSlope = positionedPeak = false;
            SlopeMode = SlopeShape.Between;
            Ease = null;
            Stations = null;
            FromEnd = false;
            Peak = FlatTo = 0;
            PeakMetres = LevelMetres = 0;
            HeightLimit = ConnectSession.DefaultClearance;
            SlideNodes = LimitHeight = false;
        }

        private int NearestStation(double distance, int first)
        {
            int index = first;
            for (int i = first + 1; i < Stations.Length - 1; ++i)
                if (Math.Abs(Stations[i] - distance) < Math.Abs(Stations[index] - distance))
                    index = i;
            return index;
        }

        private void SetStops(double at, double deck)
        {
            if (Chain.Count <= 1) return;
            PeakMetres = Math.Max(MinPeak, Math.Min(MaxPeak, at));
            LevelMetres = Chain.Count < 3 ? 0 : Math.Max(0, Math.Min(MaxPeak - PeakMetres, deck));
            Peak = NearestStation(PeakMetres, 1);
            FlatTo = NearestStation(PeakMetres + LevelMetres, Peak);
            if (!SlideNodes)
            {
                PeakMetres = Stations[Peak];
                LevelMetres = Stations[FlatTo] - PeakMetres;
            }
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

        // The exact mode moves interior nodes along the surveyed route.
        // An end grade is always measured away from the held point.
        private bool EditSlope(string command)
        {
            if (command == "flipSlope" && EndPick != null)
            {
                (Pick, EndPick) = (EndPick, Pick);
                ClearRoutes();
                pickedStartLast = false;
                EndPick.FollowEdge = false;
                if (SlopeMode == SlopeShape.End) FromEnd = !FromEnd;
                if (Slope?.Shape == SlopeShape.Crest)
                {
                    PeakMetres = Slope.Length - Slope.LevelEnd;
                    Rise += Slope.Start - Slope.End;
                    ByHeight = positionedPeak = true;
                    RetargetSlope = true;
                }
                return true;
            }
            if (command == "slope-between") { SlopeMode = SlopeShape.Between; return true; }
            if (command == "easeAuto") { Ease = null; return true; }
            if (Slope == null || Stations == null || Chain == null) return false;
            int last = Chain.Count;
            double delta = Chain.Axis(last - 1).d.y - Chain.Axis(0).a.y;
            if (command == "slope-crest" && last > 1)
            {
                if (SlopeMode != SlopeShape.Crest)
                {
                    positionedPeak = false;
                    SetStops(Stations[last] * .5, 0);
                    Rise = Math.Max(0, delta) + ConnectSession.DefaultClearance;
                    ByHeight = true;
                }
                SlopeMode = SlopeShape.Crest;
                return true;
            }
            if (command == "slope-end")
            {
                if (SlopeMode != SlopeShape.End)
                {
                    // Prefer moving the open end when only one is open.
                    FromEnd = Chain.Degrees[0] == 1 && Chain.Degrees[last] > 1;
                    Rise = FromEnd ? -delta : delta;
                    ByHeight = true;
                }
                SlopeMode = SlopeShape.End;
                return true;
            }
            if ((command == "hold-a" || command == "hold-b") && SlopeMode == SlopeShape.End)
            {
                FromEnd = command == "hold-b";
                return true;
            }
            if (command == "nodes-slide" || command == "nodes-keep")
            {
                SlideNodes = command == "nodes-slide";
                if (SlopeMode == SlopeShape.Crest) SetStops(PeakMetres, LevelMetres);
                return true;
            }
            if (command == "limit-on" || command == "limit-off")
            {
                LimitHeight = command == "limit-on";
                if (!LimitHeight && SlopeMode == SlopeShape.Crest) SetStops(Slope.LevelStart, LevelMetres);
                return true;
            }
            if (command == "limit+" || command == "limit-")
            {
                HeightLimit = Math.Max(.01, DesignValue.Step(HeightLimit, command == "limit+", ElevationStep));
                return true;
            }
            if (command == "ease+" || command == "ease-")
            {
                Ease = Math.Max(0, Math.Min(Slope.MaxEase, DesignValue.Step(Slope.Ease, command == "ease+", 5)));
                return true;
            }
            if (DesignValue.Read(command, out string field, out double number) && field == "ease")
            {
                Ease = Math.Max(0, Math.Min(Slope.MaxEase, number));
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
            }
            if (SlideNodes)
            {
                if (command == "peak+" || command == "peak-" || field == "peak")
                {
                    SetStops(field == "peak" ? number : DesignValue.Step(PeakMetres, command == "peak+", 1), LevelMetres);
                    return true;
                }
                if (command == "deck+" || command == "deck-" || field == "deck")
                {
                    double deck = field == "deck" ? number : DesignValue.Step(LevelMetres, command == "deck+", 1);
                    deck = Math.Min(DeckLimit, Math.Max(0, deck));
                    SetStops(LimitActive ? (Stations[last] - deck) * .5 : PeakMetres, deck);
                    return true;
                }
                return false;
            }
            int count = FlatTo - Peak;
            if (command == "peak+" || command == "peak-" || field == "peak")
            {
                Peak = field == "peak" ? NearestStation(number, 1) :
                    Math.Max(1, Math.Min(last - 1, Peak + (command == "peak+" ? 1 : -1)));
                FlatTo = Math.Min(last - 1, Peak + count);
                SetStops(Stations[Peak], Stations[FlatTo] - Stations[Peak]);
                return true;
            }
            if (command == "deck+" || command == "deck-" || field == "deck")
            {
                FlatTo = field == "deck" ? NearestStation(Stations[Peak] + number, Peak) :
                    Math.Max(Peak, Math.Min(last - 1, FlatTo + (command == "deck+" ? 1 : -1)));
                SetStops(Stations[Peak], Stations[FlatTo] - Stations[Peak]);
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
            if (RetargetSlope)
            {
                RetargetSlope = false;
                if (SlopeMode == SlopeShape.Crest && n < 2) SlopeMode = SlopeShape.Between;
                if (SlopeMode == SlopeShape.Crest) SetStops(PeakMetres, LevelMetres);
            }
            if (SlopeMode == SlopeShape.Crest && n < 2)
                return "Choose a stretch with a node between the ends for the high or low point.";
            double entry = Chain.BoundaryGrade(em, true) ?? 0;
            double exit = Chain.BoundaryGrade(em, false) ?? 0;
            if (SlideNodes && SlopeMode == SlopeShape.Crest)
            {
                // With a grade and a limit the climb length is determined.
                // Reserve room to return if the route is too short to reach it.
                if (LimitActive) SetStops((distances[n] - LevelMetres) * .5, LevelMetres);
                distances = SlopeStations.Place(Stations, new[] { PeakMetres, PeakMetres + LevelMetres });
                if (distances == null) return "Include another node for the level section.";
                Peak = Array.IndexOf(distances, PeakMetres);
                FlatTo = Array.IndexOf(distances, PeakMetres + LevelMetres);
            }
            List<double> junctions = null;
            if (SlideNodes && (LimitActive || SlopeMode == SlopeShape.Crest && !positionedPeak))
                for (int i = 1; i < n; i++)
                    if (Chain.Degrees[i] > 2) (junctions ??= new List<double>()).Add(Stations[i]);
            Slope = new SlopeProfile(distances, start.a.y, last.d.y, entry, exit, SlopeMode, Ease,
                ByHeight, ByHeight ? Rise : Grade, FromEnd, Peak, FlatTo, LimitActive ? HeightLimit : (double?)null, junctions);
            Grade = Slope.Grade;
            Rise = Slope.Rise;
            if (SlideNodes)
            {
                var pins = new List<int>();
                for (int i = 1; i < n; i++)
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
                distances = SlopeStations.Fit(Stations, Slope, fixedNodes: pins);
                if (distances == null)
                    return "There’s no free node here for the level section. Move it along the route or choose Keep.";
            }
            var fitted = new Bezier4x3[n];
            if (SlideNodes)
            {
                // Easing stations are optional. If a span cannot follow
                // the bend, keep the survey for that stretch between pins.
                int first = 0;
                for (int i = 0; i < n; ++i)
                {
                    if (!StationCurve.TryFit(Chain, Stations, distances[i], distances[i + 1], out fitted[i],
                        bestFit: Slope.Shape == SlopeShape.Crest || Slope.Limited))
                    {
                        int stop = i + 1;
                        while (stop < n && distances[stop] != Stations[stop]) ++stop;
                        for (int j = first; j < stop; ++j)
                        {
                            distances[j] = Stations[j];
                            fitted[j] = Chain.Axis(j);
                        }
                        i = stop - 1;
                    }
                    if (distances[i + 1] == Stations[i + 1]) first = i + 1;
                }
            }
            var curves = new LanePose[n][];
            var positions = new Dictionary<Entity, float3>();
            for (int i = 0; i <= n; ++i)
            {
                var id = Chain.NodeAt(i);
                var pos = em.GetComponentData<Node>(id).m_Position;
                pos.y = (float)Slope.Height(distances[i]);
                positions.Add(id, pos);
            }

            for (int i = 0; i < n; ++i)
            {
                var c = SlideNodes ? fitted[i] : Chain.Axis(i);
                c.a.y = positions[Chain.NodeAt(i)].y;
                c.d.y = positions[Chain.NodeAt(i + 1)].y;
                c.b.y = c.a.y + (float)(Slope.GradeAt(distances[i]) * .01 * math.distance(c.b.xz, c.a.xz));
                c.c.y = c.d.y - (float)(Slope.GradeAt(distances[i+1], false) * .01 * math.distance(c.d.xz, c.c.xz));
                if (!SlideNodes && Slope.Limited)
                {
                    // The limit can fall between fixed nodes. Keep the
                    // tangent handles from carrying the curve past it.
                    float level = (float)Slope.Height(Slope.FromEnd ? Slope.Length - Slope.LevelStart : Slope.LevelStart);
                    float Cap(float y) => Grade > 0 ? math.min(y, level) : math.max(y, level);
                    c.b.y = Cap(c.b.y);
                    c.c.y = Cap(c.c.y);
                }
                if (distances[i] != Stations[i]) positions[Chain.NodeAt(i)] = c.a;
                if (distances[i + 1] != Stations[i + 1]) positions[Chain.NodeAt(i + 1)] = c.d;
                curves[i] = Points(c);
                fitted[i] = c;
            }
            if (!ConnectPath.TrySurveyConnected(curves, out Path))
                return "The grade profile couldn’t be measured along this route.";

            plan = Relocate(em, positions, fitted);
            if (plan == null) return "A connection at this junction can’t move with the slope.";
            return "Checking slope…";
        }
    }
}
