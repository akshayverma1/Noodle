using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A snapshot in the order of the gesture. The game may store any
    // individual edge backwards. Do not change its traffic direction.
    internal sealed class MoveFrame
    {
        internal readonly Entity[] Ids, Nodes, Types;
        internal readonly float[] Widths;
        internal readonly int[] Degrees;
        internal readonly float3[] Positions;
        internal readonly bool[] Reverse, Corner;
        internal readonly Bezier4x3[] Axes;
        internal int Count => Ids.Length;

        private MoveFrame(int count)
        {
            Types = new Entity[count];
            Widths = new float[count];
            Degrees = new int[count + 1];
            Ids = new Entity[count];
            Nodes = new Entity[count + 1];
            Positions = new float3[count + 1];
            Reverse = new bool[count];
            Corner = new bool[count + 1];
            Axes = new Bezier4x3[count];
        }

        internal MoveFrame(EntityManager em, RoadRun run, HashSet<Entity> sharp)
            : this(run.Count)
        {
            for (int i = 0; i <= Count; i++)
            {
                Nodes[i] = run.NodeAt(i);
                Degrees[i] = HighwaySection.Degree(em, Nodes[i]);
                Positions[i] = em.GetComponentData<Node>(Nodes[i]).m_Position;
                Corner[i] = sharp.Contains(Nodes[i]);
                if (i == Count) break;
                Ids[i] = run.Sections[i].Id;
                Types[i] = run.Sections[i].Type;
                Widths[i] = run.Sections[i].Width;
                Reverse[i] = run.Reverse[i];
                Axes[i] = run.Axis(i);
            }
        }

        internal MoveFrame Copy(int insert = -1)
        {
            var copy = new MoveFrame(Count + (insert >= 0 ? 1 : 0));
            for (int i = 0; i <= Count; i++)
            {
                int j = insert >= 0 && i > insert ? i + 1 : i;
                copy.Nodes[j] = Nodes[i];
                copy.Degrees[j] = Degrees[i];
                copy.Positions[j] = Positions[i];
                copy.Corner[j] = Corner[i];
                if (i == Count) break;
                copy.Ids[j] = i == insert ? Entity.Null : Ids[i];
                copy.Types[j] = Types[i];
                copy.Widths[j] = Widths[i];
                copy.Reverse[j] = Reverse[i];
                if (i == insert)
                {
                    copy.Degrees[j + 1] = 2;
                    copy.Types[j + 1] = Types[i];
                    copy.Widths[j + 1] = Widths[i];
                    copy.Reverse[j + 1] = Reverse[i];
                }
                copy.Axes[j] = Axes[i];
            }
            return copy;
        }

        // One native section replaces the two on either side of the node.
        internal MoveFrame Joined(Bezier4x3 axis)
        {
            var result = new MoveFrame(1);
            for (int i = 0; i <= 1; ++i)
            {
                result.Nodes[i] = Nodes[2*i];
                result.Corner[i] = Corner[2*i];
                result.Positions[i] = Positions[2*i];
                result.Degrees[i] = Degrees[2*i];
            }
            result.Axes[0] = axis;
            result.Types[0] = Types[0];
            result.Widths[0] = Widths[0];
            result.Reverse[0] = Reverse[0];
            return result;
        }

        internal void ReplaceId(Entity old, Entity next)
        {
            if (old == Entity.Null || old == next) return;
            for (int i = 0; i < Count; i++) if (Ids[i] == old) Ids[i] = next;
            for (int i = 0; i <= Count; i++) if (Nodes[i] == old) Nodes[i] = next;
        }

        internal RoadRun Read(EntityManager em, int pivot, int newAt = -1, int created = 0, bool confirming = false)
        {
            var run = new RoadRun { Pivot = pivot, Degrees = Degrees };
            Entity at = Nodes[0];
            bool AtPosition(Entity node, int index) => HighwaySection.Degree(em, node) == Degrees[index] &&
                em.HasComponent<Node>(node) &&
                (confirming || math.distance(em.GetComponentData<Node>(node).m_Position, Positions[index]) <= .025f);
            if (!AtPosition(at, 0)) return null;
            for (int i = 0; i < Count; ++i)
            {
                bool fresh = i >= newAt && i < newAt + created;
                Entity id = Ids[i];
                bool Match(Entity edge)
                {
                    if (!em.HasComponent<Edge>(edge) || em.HasComponent<Deleted>(edge) ||
                        !em.HasComponent<PrefabRef>(edge) || em.GetComponentData<PrefabRef>(edge).m_Prefab != Types[i] ||
                        !em.HasComponent<Curve>(edge)) return false;
                    var ends = em.GetComponentData<Edge>(edge);
                    var curve = em.GetComponentData<Curve>(edge).m_Bezier;
                    if (Reverse[i]) curve = MathUtils.Invert(curve);
                    return (Reverse[i] ? ends.m_End : ends.m_Start) == at && JoinPoint.Same(curve, Axes[i]);
                }
                if (fresh)
                {
                    id = Entity.Null;
                    var adjacent = em.GetBuffer<ConnectedEdge>(at, true);
                    for (int j = 0; j < adjacent.Length; ++j)
                    {
                        var candidate = adjacent[j].m_Edge;
                        if (!Match(candidate)) continue;
                        if (id != Entity.Null) return null;
                        id = candidate;
                    }
                    if (id == Entity.Null) return null;
                }
                else if (!Match(id)) return null;
                var road = HighwaySection.ReadHeight(em, id);
                if (road == null || road.Width != Widths[i]) return null;
                run.Sections.Add(road);
                run.Reverse.Add(Reverse[i]);
                at = run.To(i);
                if (!AtPosition(at, i + 1)) return null;
                if (at != Nodes[i + 1] && !(fresh && i + 1 < newAt + created)) return null;
            }
            return run;
        }
    }

    // Only a drag initiated between nodes may split an edge. The two
    // replacement sections and that single split are also the only things
    // an Undo may combine. Validate both paths before native Apply.
    internal sealed class MoveEdit
    {
        internal readonly MoveFrame Source, Target;
        internal readonly MoveGesture Seed;
        internal int Pivot => Seed.Pivot;
        internal ConnectPath Path;
        internal readonly RoadRun Run;
        internal readonly int Cut, Removed, Added;
        internal Entity ReplacementSource { get; private set; }
        private int found;

        internal MoveEdit(MoveFrame source, MoveFrame target, RoadRun run, MoveGesture seed)
        {
            Source = source;
            Target = target;
            Run = run;
            Seed = seed;
            Cut = Pivot - 1;
            if (source.Count != target.Count)
            {
                Removed = source.Count < target.Count ? 1 : 2;
                Added = 3 - Removed;
            }
        }

        internal void BeginCheck() => found = 0;
        internal bool Complete => found == (1 << Removed) - 1;

        internal bool MatchesRemoval(EntityManager em, Entity entity, Temp temp, bool node)
        {
            if (Removed == 0 || temp.m_Original == Entity.Null ||
                (temp.m_Flags & (TempFlags.Delete | TempFlags.Combine | TempFlags.Cancel)) != TempFlags.Delete) return false;
            if (node)
                return Removed == 2 && temp.m_Original == Source.Nodes[Pivot] &&
                    HighwaySection.Degree(em, temp.m_Original) == 2;
            for (int j = 0; j < Removed; ++j)
            {
                var old = Run.Sections[Cut + j];
                if (temp.m_Original == old.Id && (found & (1 << j)) == 0 && old.Current(em) &&
                    em.HasComponent<Edge>(entity) && em.HasComponent<PrefabRef>(entity) &&
                    em.GetComponentData<PrefabRef>(entity).m_Prefab == old.Type)
                {
                    found |= 1 << j;
                    return true;
                }
            }
            return false;
        }

        internal void Submit(EntityCommandBuffer output)
        {
            for (int j = 0; j < Removed; j++)
            {
                var road = Run.Sections[Cut + j];
                RoadPlan.Define(output, RoadPlan.Course(road.Axis, road.Ends.m_Start, road.Ends.m_End, 0, 1),
                    Entity.Null, road.Id, CreationFlags.Delete);
            }
        }

        internal static string Prepare(EntityManager em, NetworkDesign design,
            MoveEdit[] edits, out RoadPlan plan, bool replay = false)
        {
            plan = null;
            int count = 0;
            foreach (var edit in edits) count += edit.Target.Count;
            var courses = new NetCourse[count];
            var originals = new Entity[count];
            var types = new Entity[count];
            int start = 0;
            foreach (var edit in edits)
            {
                string issue = edit.Append(em, start, courses, originals, types, replay);
                if (issue != null) return issue;
                start += edit.Target.Count;
            }
            design.MovePreview = edits;
            design.Path = edits[0].Path;
            plan = new RoadPlan(types[0], courses, types: types, originals: originals) { Design = design, Moves = edits };
            plan.Heights = HeightEdits.For(em, plan);
            return "Checking the move…";
        }

        private string Append(EntityManager em, int start,
            NetCourse[] courses, Entity[] originals, Entity[] types, bool replay)
        {
            // Only the first run supplies the optional chart. All arms are
            // checked individually and sent to the game in their native form.
            var curves = start == 0 ? new LanePose[Target.Count][] : null;
            for (int i = 0; i < Target.Count; ++i)
            {
                var c = Target.Axes[i];
                // Test each physical mouth, without bending the approach
                // through the logical node in the middle of a lane drop.
                float3 from = Target.Positions[i], to = Target.Positions[i + 1];
                if (!math.all(math.isfinite(from)) || !math.all(math.isfinite(to)) ||
                    !math.all(math.isfinite(c.x.abcd)) || !math.all(math.isfinite(c.y.abcd)) || !math.all(math.isfinite(c.z.abcd)))
                    return $"Section {start + i + 1} has an invalid position. Cancel the move and select it again.";
                var points = NetworkDesign.Points(c);
                if (curves != null) curves[i] = points;
                if (!replay && !Seed.NodeOnly && !Seed.Whole && ThroughSolver.IntroducesFold(Seed.Survey[i], points, Target.Widths[i]))
                    return "This drag would fold the inside edge of a bend. Move a nearby node too or shorten the drag.";
                bool fresh = i >= Cut && i < Cut + Added;
                Entity a = fresh && i > Cut ? Entity.Null : Target.Nodes[i];
                Entity b = fresh && i + 1 < Cut + Added ? Entity.Null : Target.Nodes[i + 1];
                if (Target.Reverse[i]) { c = MathUtils.Invert(c); (a, b) = (b, a); (from, to) = (to, from); }
                int index = start + i;
                courses[index] = RoadPlan.Course(c, a, b, 0, 1);
                courses[index].m_StartPosition.m_Position = from;
                courses[index].m_EndPosition.m_Position = to;
                originals[index] = fresh ? Entity.Null : Target.Ids[i];
                types[index] = Target.Types[i];
                if (fresh)
                {
                    ReplacementSource = Run.Sections[Cut].Id;
                    if (Removed == 2)
                    {
                        var other = Run.Sections[Cut + 1].Id;
                        if (!RoadAttachments.HasUpgrades(em, ReplacementSource) && RoadAttachments.HasUpgrades(em, other))
                            ReplacementSource = other;
                    }
                }
                ElevationProfile.KeepOffsets(em, ref courses[index], fresh ? ReplacementSource : originals[index]);
                if (fresh && Removed == 2 && RoadAttachments.Reversed(em, ReplacementSource, courses[index]))
                    courses[index].m_Elevation = courses[index].m_Elevation.yx;
            }
            if (curves != null) Path = ConnectPath.ExistingProfile(curves);
            return null;
        }
    }
}
