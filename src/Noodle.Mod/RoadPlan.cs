using System;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A native course goes between node centres. Its lanes are offset from that
    // centre and stop short of the node. Never use a trimmed lane end as a node.
    internal sealed partial class RoadPlan
    {
        internal readonly Entity Prefab;
        internal readonly NetCourse[] Courses;
        internal readonly ConnectPath Reference;
        internal JoinPoint Start, End;
        internal HighwayCatalog.Entry BuildType, SecondType;
        internal NetworkDesign Design;
        internal DrawPlan Drawing;
        // Only an individual, between-node pick can insert or remove a node.
        internal MoveEdit[] Moves;
        internal MoveEdit Move => Moves?[0];
        internal HighwaySection Replaced;
        internal Entity ParentPreview, OtherParentPreview;
        internal readonly Entity[] Types;
        internal readonly Entity[] Originals;
        internal HeightEdits Heights;
        internal float Separation = float.PositiveInfinity;
        internal float RailSeparation = float.PositiveInfinity;
        internal int Upper = -1, Lower = -1;
        internal int NativeCount;
        internal Entity TypeAt(int i) => Types == null ? Prefab : Types[i];
        internal Entity OriginalAt(int i) => Originals == null ? Entity.Null : Originals[i];

        internal RoadPlan(Entity prefab, NetCourse[] courses, ConnectPath reference = null,
            Entity[] types = null, Entity[] originals = null)
        {
            Prefab = prefab;
            Courses = courses;
            Reference = reference;
            Types = types;
            Originals = originals;
        }

        internal void Submit(EntityCommandBuffer output)
        {
            Move?.Submit(output);
            Start?.SubmitTrim(output);
            End?.SubmitTrim(output);
            // An interior lane drop replaces one straight edge atomically.
            // Let the native tool account for both original and proposed costs.
            if (Replaced != null)
                Define(output, Course(Replaced.Axis, Replaced.Ends.m_Start, Replaced.Ends.m_End, 0, 1),
                    Entity.Null, Replaced.Id, CreationFlags.Delete);
            for (int i = 0; i < Courses.Length; ++i)
            {
                Entity original = OriginalAt(i);
                var course = Courses[i];
                if (Start != null || Drawing != null || Design != null)
                {
                    // Noodle specifies every junction explicitly. An incidental
                    // overlap must never cut another road or move the chosen join
                    // to the next subdivision of a shallow ramp.
                    course.m_StartPosition.m_Flags |= CoursePosFlags.DisableMerge;
                    course.m_EndPosition.m_Flags |= CoursePosFlags.DisableMerge;
                }
                var flags = original == Entity.Null ? 0 : CreationFlags.Relocate;
                if (original != Entity.Null && Design?.Mode == WorkMode.Split)
                {
                    var section = original == Design.Pick.First.Id ? Design.Pick.First : Design.Pick.Second;
                    if (section != null && section.Id == original && course.m_StartPosition.m_Entity == section.Ends.m_End)
                        flags |= CreationFlags.Invert;
                }
                Define(output, course, TypeAt(i), original, flags);
            }
        }

        internal static void Define(EntityCommandBuffer output, NetCourse course, Entity prefab,
            Entity original = default, CreationFlags flags = 0)
        {
            var definition = output.CreateEntity();
            output.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = prefab, m_Original = original,
                m_RandomSeed = (int)math.hash(course.m_Curve.a),
                m_Flags = CreationFlags.SubElevation | flags
            });
            output.AddComponent(definition, course);
            output.AddComponent(definition, new PlannedCurve { Curve = course.m_Curve });
            output.AddComponent(definition, new Updated());
        }

        private static float3 World(NativePoint p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
        internal static Bezier4x3 Cubic(NativeSegment part, bool reverse) => reverse
            ? new Bezier4x3(World(part.D), World(part.C), World(part.B), World(part.A))
            : new Bezier4x3(World(part.A), World(part.B), World(part.C), World(part.D));

        // Also used for the transient, dashed guide while aiming at B. The
        // guide issues no definitions and never enables construction.
        internal static string Align(EntityManager em, ConnectSession s, HighwayCatalog highways,
            out HighwayCatalog.Entry build, out JoinPoint from, out JoinPoint to, out ConnectPath path)
            => Align(em, s, highways, out build, out from, out to, out path, false, out _);

        private static string Align(EntityManager em, ConnectSession s, HighwayCatalog highways,
            out HighwayCatalog.Entry build, out JoinPoint from, out JoinPoint to, out ConnectPath path,
            bool fitLoop, out NativeFit fit)
        {
            fit = null;
            from = to = null;
            path = null;
            var sourceA = highways.Find(em.GetComponentData<PrefabRef>(s.A.Edge).m_Prefab);
            var sourceB = highways.Find(em.GetComponentData<PrefabRef>(s.B.Edge).m_Prefab);
            build = highways.Connector(s, sourceA, sourceB);
            if (s.A.Rail || s.B.Rail || build?.Rail == true)
            {
                if (sourceA == null || sourceB == null || build == null || !s.A.Rail ||
                    s.A.Track != s.B.Track || s.A.Track != build.Track)
                    return "Choose two open ends and a connector of the same track type.";
                if (s.A.Opposite != build.Back || s.B.Opposite != build.Back ||
                    s.A.Count != build.Lanes || s.B.Count != build.Lanes)
                    return "Match one-way tracks with one-way tracks and two-way tracks with two-way tracks.";
            }
            if (build == null || !HighwayCatalog.Available(em, build.Prefab, build.Rail))
                return s.A.Rail ? "Choose an unlocked track to build." : "Choose an unlocked road to build.";
            // Resolve each actual lane change before reading the fork angles.
            // If a variant is unavailable, that end falls back to Keep.
            if (s.AutomaticBalance)
            {
                bool CanChange(HighwayLanes source, int lanes)
                {
                    if (!source.Along || source.Transition != null || lanes < 1 || !JoinPoint.CanReplace(em, source.Edge))
                        return false;
                    var prefab = em.GetComponentData<PrefabRef>(source.Edge).m_Prefab;
                    var variant = highways.Variant(prefab, lanes, source.Opposite);
                    return variant != null && HighwayCatalog.Available(em, variant.Prefab);
                }
                s.SuggestBalance(build.Back == 0 ? build.Lanes : 0,
                    CanChange(s.A, s.A.Count - build.Lanes), CanChange(s.B, s.B.Count + build.Lanes));
            }
            var error = JoinPoint.Read(em, s.A, s.LaneA, true, build, s.B.Pose(s.LaneB), s.Loop, s.AngleA, out from);
            if (error != null) return error;
            error = JoinPoint.Read(em, s.B, s.LaneB, false, build, s.A.Pose(s.LaneA), s.Loop, s.AngleB, out to);
            if (error != null) return error;
            if (build.Back > 0 && (!from.Interior && s.A.Opposite == 0 || !to.Interior && s.B.Opposite == 0))
                return "One end only carries traffic one way. Choose a one-way connector.";
            error = from.AlignLanes(em, highways, s.ChangeA, s.AfterA, build, s.AlignA) ??
                to.AlignLanes(em, highways, s.ChangeB, s.AfterB, build, s.AlignB);
            if (error != null) return error;
            var start = from.Pose;
            var end = to.Pose;
            if (s.Loop)
            {
                // A tangent may be too short for the game's node cut.
                // Try other entry/exit angles at this exact main radius,
                // using the same error budget and the same two joins.
                var entry = from;
                var exit = to;
                var shape = em.GetComponentData<NetGeometryData>(build.Prefab);
                float envelope = shape.m_DefaultHeightRange.max - shape.m_ElevatedHeightRange.min;
                s.MatchDeck(shape.m_ElevationLimit, build.Rail ? math.max(ElevationProfile.RailClearance, envelope) : envelope);
                double width = build.Width;
                // Even with the player's grade limits off, aim for a loop
                // the native tool can accept. Manual radii stay untouched.
                if ((s.UseStockForkA || s.UseStockForkB) && shape.m_MaxSlopeSteepness > 0)
                    s.AutoGradeLimit = Math.Min(s.AutoGradeLimit, shape.m_MaxSlopeSteepness * 100.0);
                NativeFit match = null;
                bool Accept(ConnectPath candidate) =>
                    FitRoute(candidate, entry, exit, width, out match) ||
                    !s.UseStockForkA && !s.UseStockForkB && NativeFit.TryFit(candidate, out match, 3) ||
                    NativeFit.TryTightLoop(candidate, out match);
                s.FitLoop(start, end, from.Room, to.Room, from.Move, to.Move, from.Turn, to.Turn,
                    width * .5, fitLoop ? Accept : null, from.LevelRun, to.LevelRun,
                    s.UseStockForkA ? (Func<double>)from.LoopTangent : null, s.UseStockForkB ? (Func<double>)to.LoopTangent : null,
                    from.ContactGrade, to.ContactGrade);
                fit = match;
                if (s.Path == null) return s.Error;
                if (fitLoop && match == null) return "This loop is too tight to build. Increase the radius.";
                path = s.Path;
                start = from.Pose;
                end = to.Pose;
            }
            else if (!ConnectSolver.TrySolve(start, end, out path, s.Straight, s.Grade, s.Bend,
                s.Eased, s.Transition * .01))
                return "The curve cannot reach both ends. Adjust the bend or try a loop.";
            else path = s.Profile(path, from.LevelRun, to.LevelRun, from.AllowsLevelNode, to.AllowsLevelNode,
                from.ContactGrade(), to.ContactGrade());
            if (s.Straight && !ConnectSolver.Opposing(start, end))
            {
                var dir = path.At(0);
                if (dir.Tx * start.Tx + dir.Ty * start.Ty < .999 ||
                    dir.Tx * end.Tx + dir.Ty * end.Ty < .999)
                    return "Choose Curve for angled joins.";
            }
            return null;
        }

        private static bool FitRoute(ConnectPath path, JoinPoint from, JoinPoint to, double width,
            out NativeFit result, bool insetA = false, bool insetB = false)
        {
            bool Fit(bool clearOpenEnds, out NativeFit candidate)
            {
                bool AllowNode(LanePose p) => from.AllowsNode(p, clearOpenEnds, insetA) &&
                    to.AllowsNode(p, clearOpenEnds, insetB);
                Func<LanePose, bool> allow = clearOpenEnds || from.Interior || to.Interior || from.Existing || to.Existing ||
                    from.Moved || to.Moved ? AllowNode : null;
                return NativeFit.TryFit(path, out candidate, Math.Min(20, Math.Max(5, width * .625)), allow)
                    || NativeFit.TryFit(path, out candidate, 3, allow);
            }
            bool clear = path.IsLoop && (!from.Interior || !to.Interior);
            return Fit(clear, out result) || clear && Fit(false, out result);
        }

        internal static NetCourse[] Fitted(EntityManager em, ref TerrainHeightData data, Entity prefab,
            ConnectPath path, NativeFit fit, bool reverse)
        {
            var geometry = em.GetComponentData<NetGeometryData>(prefab);
            var courses = new NetCourse[fit.Segments.Count];
            for (int i = 0; i < courses.Length; i++)
            {
                var part = fit.Segments[reverse ? courses.Length - 1 - i : i];
                var cubic = Cubic(part, reverse);
                courses[i] = Course(cubic, Entity.Null, Entity.Null,
                    (float)((reverse ? path.Length - part.End : part.Start) / path.Length),
                    (float)((reverse ? path.Length - part.Start : part.End) / path.Length));
                ElevationProfile.SetOffsets(ref data, ref courses[i], geometry.m_ElevationLimit);
            }
            return courses;
        }

        internal static string Prepare(EntityManager em, TerrainSystem terrain, ConnectSession s,
            HighwayCatalog highways, out RoadPlan plan)
        {
            plan = null;
            var error = Align(em, s, highways, out var build, out var from, out var to, out var path, true, out var fit);
            if (error != null) return error;
            var prefab = build.Prefab;
            var start = from.Pose;
            var end = to.Pose;
            var data = terrain.GetHeightData(true);
            var geometry = em.GetComponentData<NetGeometryData>(prefab);
            var range = em.GetComponentData<PlaceableNetData>(prefab).m_ElevationRange;
            var width = geometry.m_DefaultWidth;
            double dx = end.X - start.X, dy = end.Y - start.Y;
            bool mustAdvance = !s.Loop && !ConnectSolver.Opposing(start, end);
            foreach (var p in path.Points)
            {
                if (mustAdvance && p.Tx * dx + p.Ty * dy <= 0)
                    return "Bend doubles back. Reduce the offset.";
                if (Math.Abs(p.Curvature) * width * .5 >= 1)
                    return "The inside edge folds over. Widen the turn.";
                var point = new float3((float)p.X, (float)p.Z, -(float)p.Y);
                float above = point.y - TerrainUtils.SampleHeight(ref data, point);
                if (!s.Anarchy && (above < range.min - .05f || above > range.max + .05f))
                    return $"Keep the route between {range.min:F0} and {range.max:F0} m from the ground.";
            }

            // The first pass keeps nodes clear of both original footprints.
            // A narrowing can free space inside that footprint. Try the same
            // curve with the usual subdivision and let the preview check the
            // replacement lanes and shoulders before enabling Build.
            bool insetA = s.UseStockForkA && !path.IsLoop && (from.Interior || from.SharedTaper);
            bool insetB = s.UseStockForkB && !path.IsLoop && (to.Interior || to.SharedTaper);
            if (fit == null && !FitRoute(path, from, to, width, out fit, insetA, insetB) &&
                (!(insetA || insetB) || !FitRoute(path, from, to, width, out fit)) &&
                !NativeFit.TryFit(path, out fit, 3))
                return "The bend is too tight at the join. Move an end farther away or adjust the angle.";
            var courses = Fitted(em, ref data, prefab, path, fit, build.Reverse);
            from.PrepareCuts(em, ref data);
            to.PrepareCuts(em, ref data);
            (build.Reverse ? to : from).Attach(ref courses[0].m_StartPosition);
            (build.Reverse ? from : to).Attach(ref courses[courses.Length - 1].m_EndPosition);
            plan = new RoadPlan(prefab, courses, path) { Start = from, End = to, BuildType = build };
            var problem = ElevationProfile.Check(em, terrain, plan, out plan.Separation, s.Anarchy);
            if (problem != null) { plan = null; return problem; }
            return build.Rail ? "Checking track…" : "Checking road…";
        }
    }
}
