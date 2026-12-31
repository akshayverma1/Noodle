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
        internal bool Junction;
        internal DrawPlan Drawing;
        internal MoveEdit[] Moves;
        internal RunCuts RunCuts;
        internal System.Collections.Generic.List<TopologyRecord.Section> Restore, Remove;
        internal bool Deletes(Entity id) => Remove != null && id != Entity.Null &&
            (Remove.Exists(part => part.Id == id) || Remove.Exists(part => part.Start == id || part.End == id) &&
                !Array.Exists(Courses, kept => kept.m_StartPosition.m_Entity == id || kept.m_EndPosition.m_Entity == id));
        internal MoveEdit Move => Moves?[0];
        internal HighwaySection Replaced;
        internal Entity ParentPreview, OtherParentPreview;
        internal readonly Entity[] Types;
        internal readonly Entity[] Originals;
        // A parallel copy has sources for structure and upgrades only. They
        // must never become relocation targets on the game's definitions.
        internal Entity[] CopySources;
        internal bool CopyFlipped;
        internal HeightEdits Heights;
        internal int NativeCount;
        internal bool Layout;
        internal static void SetJunctions(ref NetCourse course, float3 start, float3 end)
        {
            course.m_StartPosition.m_Position = start;
            course.m_EndPosition.m_Position = end;
            PreserveJunctions(ref course);
        }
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

        internal Entity SplitSource(int index)
        {
            if (RunCuts != null && index < RunCuts.Count && OriginalAt(index) == Entity.Null)
                return Design.Chain.Sections[RunCuts.Source(index)].Id;
            if (Replaced != null && index < Design.SecondPart) return Replaced.Id;
            if (Move != null && index >= Move.Cut && index < Move.Cut + Move.Added)
                return Move.ReplacementSource;
            return Entity.Null;
        }

        internal bool StructureMatches(EntityManager em, int index, Entity preview)
        {
            var mode = Design?.Mode;
            if (mode != WorkMode.Move && mode != WorkMode.Slope && mode != WorkMode.Smooth &&
                mode != WorkMode.Parallel) return true;
            // Removing a node intentionally replaces two potentially
            // different structures with a single continuous section.
            if (Move?.Removed == 2 && index == Move.Cut) return true;
            var source = CopySources?[index] ?? OriginalAt(index);
            if (source == Entity.Null) source = SplitSource(index);
            return em.HasComponent<PrefabRef>(source) &&
                em.GetComponentData<PrefabRef>(source).m_Prefab == TypeAt(index) &&
                ElevationProfile.SameStructure(em, source, preview, CopyFlipped);
        }

        internal void Submit(EntityManager em, EntityCommandBuffer output)
        {
            Move?.Submit(output);
            if (Remove != null)
                foreach (var part in Remove)
                    Define(output, part.Course, Entity.Null, part.Id, CreationFlags.Delete);
            Start?.SubmitTrim(em, output);
            End?.SubmitTrim(em, output);
            // An interior lane drop replaces one straight edge atomically.
            // Let the native tool account for both original and proposed costs.
            if (Replaced != null)
                Define(output, Course(Replaced.Axis, Replaced.Ends.m_Start, Replaced.Ends.m_End, 0, 1),
                    Entity.Null, Replaced.Id, CreationFlags.Delete);
            for (int i = 0; i < Courses.Length; ++i)
            {
                Entity original = OriginalAt(i);
                var course = Courses[i];
                if (Start != null || Drawing != null || Design != null || Restore != null)
                    PreserveJunctions(ref course);
                var flags = original == Entity.Null ? 0 : CreationFlags.Relocate;
                if (original != Entity.Null && Design?.Mode == WorkMode.Split)
                {
                    var section = original == Design.Pick.First.Id ? Design.Pick.First : Design.Pick.Second;
                    if (section != null && section.Id == original && course.m_StartPosition.m_Entity == section.Ends.m_End)
                        flags |= CreationFlags.Invert;
                }
                var definition = Define(output, course, TypeAt(i), original, flags, i);
                if (Restore != null && original == Entity.Null) Restore[i]?.Restore(output, definition);
                else if (CopySources != null)
                    RoadAttachments.Copy(em, output, definition, CopySources[i], TypeAt(i), course, CopyFlipped);
                else
                {
                    var source = SplitSource(i);
                    if (source != Entity.Null) RoadAttachments.Copy(em, output, definition, source, TypeAt(i), course);
                }
            }
        }

        internal static Entity Define(EntityCommandBuffer output, NetCourse course, Entity prefab,
            Entity original = default, CreationFlags flags = 0, int index = -1)
        {
            var definition = output.CreateEntity();
            output.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = prefab, m_Original = original,
                m_RandomSeed = (int)math.hash(course.m_Curve.a),
                m_Flags = CreationFlags.SubElevation | flags
            });
            output.AddComponent(definition, course);
            output.AddComponent(definition, new PlannedCurve { Curve = course.m_Curve, Index = index });
            output.AddComponent(definition, new Updated());
            return definition;
        }

        private static float3 World(NativePoint p) => new float3((float)p.X, (float)p.Z, -(float)p.Y);
        internal static Bezier4x3 Cubic(NativeSegment part, bool reverse) => reverse
            ? new Bezier4x3(World(part.D), World(part.C), World(part.B), World(part.A))
            : new Bezier4x3(World(part.A), World(part.B), World(part.C), World(part.D));

        internal static void BalanceLanes(EntityManager em, ConnectSession s, HighwayCatalog highways,
            HighwayCatalog.Entry build)
        {
            if (!s.AutomaticBalance && s.BalanceCount == 0) return;
            int lanes = s.RequestedChange(build, true);
            bool CanAdd(HighwayLanes source, bool atA, int choice)
            {
                if (!source.CanChangeLanes || lanes <= 0) return false;
                var prefab = source.RoadArm(HighwayLanes.ChangeApproach(atA, lanes))?.Type ??
                    em.GetComponentData<PrefabRef>(source.Edge).m_Prefab;
                var variant = highways.Variant(prefab, source.Count + lanes, source.Opposite, choice);
                return variant != null && HighwayCatalog.Available(em, variant.Prefab);
            }
            s.SuggestBalance(lanes, CanAdd(s.A, true, s.ChangeA == lanes ? s.AfterA : 0),
                CanAdd(s.B, false, s.ChangeB == lanes ? s.AfterB : 0));
        }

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
            if ((s.A.Path || s.B.Path || build?.Path == true) && (!s.A.Path || !s.B.Path || build?.Path != true ||
                s.A.Opposite != build.Back || s.B.Opposite != build.Back))
                return "Choose two path points with matching travel directions and an unlocked path.";
            if (s.A.Rail || s.B.Rail || build?.Rail == true)
            {
                if (sourceA == null || sourceB == null || build == null || !s.A.Rail ||
                    s.A.Track != s.B.Track || s.A.Track != build.Track)
                    return "Choose two points and a connector on the same kind of track.";
            }
            if (build == null || !HighwayCatalog.Available(em, build.Prefab, build.Rail))
                return s.A.Rail ? "Choose an unlocked track to build." : "Choose an unlocked road to build.";
            // Resolve each actual lane change before reading the fork angles.
            // If a variant is unavailable, that end falls back to Keep.
            BalanceLanes(em, s, highways, build);
            var error = JoinPoint.Read(em, s, true, build, out from);
            if (error != null) return error;
            error = JoinPoint.Read(em, s, false, build, out to);
            if (error != null) return error;
            if (!build.Road && build.Back > 0 && (!from.Interior && s.A.Opposite == 0 || !to.Interior && s.B.Opposite == 0))
                return "One end only carries traffic one way. Choose a one-way connector.";
            // On two-way tracks the branch bearing determines which arm
            // changes. Road bearings instead depend on the aligned contacts.
            void Aim(JoinPoint a, JoinPoint b)
            {
                var approach = a.Pose;
                a.AimBranch(s, b.Pose);
                b.AimBranch(s, approach);
            }
            if (build.Rail) Aim(from, to);
            error = from.AlignLanes(em, highways, s.ChangeA, s.AfterA, build, s.AlignA) ??
                to.AlignLanes(em, highways, s.ChangeB, s.AfterB, build, s.AlignB);
            if (error != null) return error;
            if (!build.Rail) Aim(from, to);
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
                bool Accept(ConnectPath candidate)
                {
                    // A drag can test several points just beyond its last
                    // valid position. Retain the fit for that position.
                    bool ok = FitRoute(candidate, entry, exit, width, out var fitCandidate) ||
                        (entry.TrackSwitch || exit.TrackSwitch || !s.UseStockForkA && !s.UseStockForkB) &&
                        NativeFit.TryFit(candidate, out fitCandidate, NativeFit.MinimumSpan) ||
                        NativeFit.TryTightLoop(candidate, out fitCandidate);
                    if (ok) match = fitCandidate;
                    return ok;
                }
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
            else if (!s.TryCurve(start, end, out path))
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
                    from.TrackSwitch || to.TrackSwitch || from.Moved || to.Moved ? AllowNode : null;
                return NativeFit.TryFitWithFallback(path, out candidate, NativeFit.PreferredSpan(width), allow);
            }
            bool clear = path.IsLoop && (!from.Interior || !to.Interior);
            return Fit(clear, out result) || clear && Fit(false, out result);
        }

        internal static NetCourse[] Fitted(EntityManager em, ref TerrainHeightData data, Entity prefab,
            ConnectPath path, NativeFit fit, bool reverse, bool ground = false)
        {
            var geometry = em.GetComponentData<NetGeometryData>(prefab);
            var courses = new NetCourse[fit.Segments.Count];
            for (int i = 0; i < courses.Length; i++)
            {
                var part = fit.Segments[reverse ? courses.Length - 1 - i : i];
                var cubic = Cubic(part, reverse);
                if (ground)
                {
                    cubic.a.y = (float)path.Vertical.Height(reverse ? part.End : part.Start);
                    cubic.d.y = (float)path.Vertical.Height(reverse ? part.Start : part.End);
                    cubic.b.y = math.lerp(cubic.a.y, cubic.d.y, 1f / 3);
                    cubic.c.y = math.lerp(cubic.a.y, cubic.d.y, 2f / 3);
                }
                courses[i] = Course(cubic, Entity.Null, Entity.Null,
                    (float)((reverse ? path.Length - part.End : part.Start) / path.Length),
                    (float)((reverse ? path.Length - part.Start : part.End) / path.Length));
                if (!ground) ElevationProfile.SetOffsets(ref data, ref courses[i], geometry.m_ElevationLimit);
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
            var data = terrain.GetHeightData(true);
            var geometry = em.GetComponentData<NetGeometryData>(prefab);
            var width = geometry.m_DefaultWidth;

            // The first pass keeps nodes clear of both original footprints.
            // When a road tapers or two tracks share a junction, the native
            // cut can fit closer. Retry the same curve with normal subdivision
            // and let the game check the actual geometry in either ruleset.
            bool insetA = !from.TrackSwitch && s.UseStockForkA && !path.IsLoop && (from.Interior || from.SharedTaper);
            bool insetB = !to.TrackSwitch && s.UseStockForkB && !path.IsLoop && (to.Interior || to.SharedTaper);
            if (fit == null && !FitRoute(path, from, to, width, out fit, insetA, insetB) &&
                (!(insetA || insetB) || !FitRoute(path, from, to, width, out fit)) &&
                !NativeFit.TryFit(path, out fit, NativeFit.MinimumSpan))
                return "The bend is too tight at the join. Move an end farther away or adjust the angle.";
            var courses = Fitted(em, ref data, prefab, path, fit, build.Reverse);
            from.PrepareCuts(em, ref data);
            to.PrepareCuts(em, ref data);
            (build.Reverse ? to : from).Attach(ref courses[0].m_StartPosition);
            (build.Reverse ? from : to).Attach(ref courses[courses.Length - 1].m_EndPosition);
            plan = new RoadPlan(prefab, courses, path) { Start = from, End = to, BuildType = build };
            var problem = ElevationProfile.PrepareLoop(em, terrain, plan);
            if (problem != null) { plan = null; return problem; }
            return build.Path ? "Checking path…" : build.Rail ? "Checking track…" : "Checking road…";
        }
    }
}
