using System;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        internal double GradeStation { get; private set; } = -1;
        internal double Steepest { get; private set; }
        internal bool ExceedsGrade { get; private set; }
        private float saveSettingsAt;
        private float lastDefaultStep;
        private (bool enabled, bool roads, float road, bool rail, float track) lastLimits;
        private (bool eased, float reach, bool auto, float angle, int transition, int spiral) lastGeometry;
#if NOODLE_SMOKE
        // Practice fixtures deliberately include steep, short ramps and a
        // 2.5% rail test. Test custom limits without touching player settings.
        internal bool TestLimits;
        internal double TestRoadLimit = NoodleSettings.RoadDefault, TestRailLimit = NoodleSettings.RailDefault;
#endif

        private void FlushSettings()
        {
            if (saveSettingsAt == 0) return;
            saveSettingsAt = 0;
            Mod.SaveSettings();
        }

        private static (bool, float, bool, float, int, int) Geometry(NoodleSettings s) =>
            (s.Bloss, s.MoveReach, s.AutoAngle, s.RampAngle, s.EndTransitions, s.SpiralLength);

        private double DefaultElevationStep => lastDefaultStep >= .001f ? Math.Round(lastDefaultStep, 3) : 10;

        private void ApplyPreferences()
        {
#if NOODLE_SMOKE
            if (PreparingTestMap) return;
#endif
            var s = Mod.Settings;
            if (s == null) return;
            lastGeometry = Geometry(s);
            if (lastDefaultStep != s.DefaultStep || lastDefaultStep == 0)
            {
                lastDefaultStep = s.DefaultStep;
                Draft.Step = Session.ElevationStep = Design.ElevationStep = DefaultElevationStep;
            }
            // Restore the exact upper stop after float storage in Cities II.
            double angle = s.RampAngle >= (float)DesignValue.MaxAngle ? DesignValue.MaxAngle : Math.Max(0, s.RampAngle);
            Session.ApplySettings(s.Bloss, s.AutoAngle ? (double?)null : angle,
                DesignValue.Transition(s.EndTransitions), DesignValue.Spiral(s.SpiralLength));
            Draft.Eased = Design.Eased = s.Bloss;
            Design.Reach = math.max(0, s.MoveReach);
        }

        private bool autoCreateRoads;
        private void CheckSettings()
        {
            if (saveSettingsAt > 0 && UnityEngine.Time.realtimeSinceStartup >= saveSettingsAt) FlushSettings();
#if NOODLE_SMOKE
            if (PreparingTestMap) return;
#endif
            var s = Mod.Settings;
            if (s == null) return;
            var now = (s.UseGradeLimits, s.LimitRoads, s.RoadGrade, s.LimitRail, s.RailGrade);
            if (autoCreateRoads != s.AutoCreateRoads)
            {
                autoCreateRoads = s.AutoCreateRoads;
                roadChanged = true;
            }
            if (now.Equals(lastLimits) && lastGeometry.Equals(Geometry(s)) && lastDefaultStep == s.DefaultStep) return;
            lastLimits = now;
            if (Design.Mode == WorkMode.Move && Design.Reach != s.MoveReach)
            {
                if (Design.Adjusting) Design.DiscardMove();
                retuneLast = false;
            }
            ApplyPreferences();
            RefreshDesign();
        }

        // Edit the shared model even if the relevant tool has no picks or
        // is closed. Do not route a reach change through a slope or Draw.
        private bool EditPreferences(string command)
        {
#if NOODLE_SMOKE
            if (PreparingTestMap) return false;
#endif
            var s = Mod.Settings;
            if (s == null) return false;
            if (command == "settingsDefaults") { s.ResetGeometry(); lastDefaultStep = 0; }
            else if (command.StartsWith("favourite-", StringComparison.Ordinal) &&
                int.TryParse(command.Substring("favourite-".Length), out int index))
                s.FavouriteOverrides = Highways.ToggleFavourite(s.FavouriteOverrides, index);
            else if (command == "autoCreateRoads" && Builder.Available) s.AutoCreateRoads = !s.AutoCreateRoads;
            else if (DesignValue.EditStep(command, "defaultStep", s.DefaultStep, out double step))
                s.DefaultStep = (float)step;
            else if (command == "g2" || command == "g3") s.Bloss = command == "g3";
            else if (command == "angleAuto") s.AutoAngle = true;
            else if (DesignValue.GeometryEdit(command, Session.Angle, s.EndTransitions, s.SpiralLength,
                out var field, out var number))
            {
                if (field == "angle") { s.RampAngle = (float)number; s.AutoAngle = false; }
                else if (field == "spiral") s.SpiralLength = (int)number;
                else s.EndTransitions = (int)number;
            }
            else if (command == "reachFull") s.FullStretch = true;
            else if (command == "reach-" && s.FullStretch) s.FullStretch = false;
            else if (command == "reach+" || command == "reach-")
                s.MoveReach = (float)DesignValue.StepReach(s.MoveReach, command == "reach+");
            else if (DesignValue.Read(command, out field, out number) && field == "reach" && number >= DesignValue.MinReach)
                s.MoveReach = (float)number;
            else return false;
            saveSettingsAt = UnityEngine.Time.realtimeSinceStartup + .65f;
            CheckSettings();
            return true;
        }

        private bool EditGrades(string command)
        {
            var s = Mod.Settings;
            if (s == null) return false;
            bool set = DesignValue.Read(command, out string field, out double n);
            double Value(double old) => set ? n : DesignValue.Step(old, command.EndsWith("+"), NoodleSettings.GradeStep);
            float Clamp(double value) => (float)Math.Round(Math.Max(0, Math.Min(NoodleSettings.MaxPercent, value)), 2);
            if (command == "gradeLimits") s.UseGradeLimits = !s.UseGradeLimits;
            else if (command == "limitRoads") s.LimitRoads = !s.LimitRoads;
            else if (command == "limitRail") s.LimitRail = !s.LimitRail;
            else if (command == "gradeDefaults") s.ResetGrades();
            else if (set && field == "maxRoad" || command == "maxRoad+" || command == "maxRoad-")
                s.RoadGrade = Clamp(Value(s.RoadGrade));
            else if (set && field == "maxRail" || command == "maxRail+" || command == "maxRail-")
                s.RailGrade = Clamp(Value(s.RailGrade));
            else return false;
            // Live typing and slider drags update validation immediately.
            // Coalesce disk writes and flush when the user closes the tool.
            saveSettingsAt = UnityEngine.Time.realtimeSinceStartup + .65f;
            CheckSettings();
            return true;
        }

        private void ResetGradeCheck()
        {
            GradeStation = -1;
            ExceedsGrade = false;
            Steepest = 0;
        }

        private double GradeLimit(bool rail)
        {
#if NOODLE_SMOKE
            if (PreparingTestMap)
                return !TestLimits ? double.PositiveInfinity : rail ? TestRailLimit : TestRoadLimit;
#endif
            var s = Mod.Settings;
            if (s == null || !s.UseGradeLimits || !(rail ? s.LimitRail : s.LimitRoads)) return double.PositiveInfinity;
            return Math.Round(rail ? s.RailGrade : s.RoadGrade, 2);
        }

        private static double ClosestStation(ConnectPath path, float3 point)
        {
            if (path == null || path.Length <= 0) return -1;
            float3 At(LanePose p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
            double station = 0, best = double.PositiveInfinity, location = -1;
            for (int j = 1; j < path.Points.Count; ++j)
            {
                var a = At(path.Points[j - 1]);
                var d = At(path.Points[j]) - a;
                float t = math.saturate(math.dot(point - a, d) / math.max(.000001f, math.lengthsq(d)));
                double distance = math.distancesq(a + d * t, point);
                double length = math.length(d.xz);
                if (distance < best)
                {
                    best = distance;
                    location = station + t * length;
                }
                station += length;
            }
            return best < 4 ? Math.Min(location, path.Length) : -1;
        }

        // Test the complete cubic, including changes in horizontal speed.
        // The plotted centres and the typed grade alone cannot certify a
        // ramp, a loop, both sides of a fork or a terrain-following road.
        private bool CheckGrades(bool native, out string reason)
        {
            reason = "";
            // History only submits a previously verified snapshot. Changes to
            // the player's optional ceiling must not trap them in an edit.
            if (replay != null) return true;
            double excess = 0, ceiling = 0;
            bool railway = false;
            float3 point = default;
            int count = native ? geometry.Count : plan.Courses.Length;
            var em = EntityManager;
            NativePoint P(float3 p) => new NativePoint(p.x, -p.z, p.y);
            for (int i = 0; i < count; ++i)
            {
                var prefab = native ? em.GetComponentData<PrefabRef>(geometry.Roads[i]).m_Prefab : plan.TypeAt(i);
                if (em.HasComponent<PathwayData>(prefab)) continue;
                bool track = em.HasComponent<TrackData>(prefab) && !em.HasComponent<RoadData>(prefab);
                double limit = GradeLimit(track);
                if (double.IsPositiveInfinity(limit)) continue;
                var c = native ? em.GetComponentData<Curve>(geometry.Roads[i]).m_Bezier : plan.Courses[i].m_Curve;
                var peak = GradeExtrema.Measure(P(c.a), P(c.b), P(c.c), P(c.d));
                // Coordinates in the native data are single precision.
                if (peak.Magnitude <= limit + .0005 || peak.Magnitude - limit <= excess) continue;
                int part = native ? geometry.PartIndex(i) : i;
                var original = plan.OriginalAt(part);
                if (original == Entity.Null && plan.RunCuts != null) original = plan.SplitSource(part);
                if (em.HasComponent<Curve>(original) && !double.IsInfinity(peak.Magnitude))
                {
                    var old = em.GetComponentData<Curve>(original).m_Bezier;
                    double existing = GradeExtrema.Measure(P(old.a), P(old.b), P(old.c), P(old.d)).Magnitude;
                    if (peak.Magnitude <= existing + .0005) continue;
                }
                excess = peak.Magnitude - limit;
                ceiling = limit;
                point = MathUtils.Position(c, (float)peak.Parameter);
                railway = track;
            }
            if (excess <= 0) return true;
            ExceedsGrade = true;
            GradeStation = ClosestStation(plan.Reference ?? plan.Design?.Path, point);
            string where = GradeStation >= 0 ? $" at {GradeStation:0.#} m" : "";
            string type = railway ? "Rail" : "Road";
            if (double.IsInfinity(excess)) { reason = "This section turns vertical. Spread the change over a longer distance."; return false; }
            Steepest = ceiling + excess;
            // Ignore float noise on an exact 2.50% by avoiding round-up.
            // Show a third decimal only if two would hide the violation.
            string grade = Steepest.ToString(Math.Round(Steepest, 2) > ceiling ? "0.##" : "0.###");
            reason = $"{type} reaches {grade}%{where}. Limit {ceiling:0.##}%. Lengthen the slope or reduce the height change.";
            return false;
        }
    }
}
