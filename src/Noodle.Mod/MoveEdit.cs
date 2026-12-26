using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using ConnectedBuilding = Game.Buildings.ConnectedBuilding;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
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
        internal readonly Entity Type;
        internal readonly int Forward, Backward;
        internal readonly bool Rail;
        internal readonly Entity[] Ids, Nodes;
        internal readonly float3[] Positions;
        internal readonly bool[] Reverse, Corner;
        internal readonly Bezier4x3[] Axes;
        internal int Count => Ids.Length;

        private MoveFrame(Entity type, int forward, int backward, bool rail, int count)
        {
            Type = type;
            Forward = forward;
            Backward = backward;
            Rail = rail;
            Ids = new Entity[count];
            Nodes = new Entity[count + 1];
            Positions = new float3[count + 1];
            Reverse = new bool[count];
            Corner = new bool[count + 1];
            Axes = new Bezier4x3[count];
        }

        internal MoveFrame(EntityManager em, RoadRun run, HashSet<Entity> sharp)
            : this(run.Sections[0].Type, run.Forward, run.Backward, run.Sections[0].Rail, run.Count)
        {
            for (int i = 0; i <= Count; i++)
            {
                Nodes[i] = run.NodeAt(i);
                Positions[i] = em.GetComponentData<Node>(Nodes[i]).m_Position;
                Corner[i] = sharp.Contains(Nodes[i]);
                if (i == Count) break;
                Ids[i] = run.Sections[i].Id;
                Reverse[i] = run.Reverse[i];
                Axes[i] = run.Axis(i);
            }
        }

        internal MoveFrame Copy(int insert = -1)
        {
            var copy = new MoveFrame(Type, Forward, Backward, Rail, Count + (insert >= 0 ? 1 : 0));
            for (int i = 0; i <= Count; i++)
            {
                int j = insert >= 0 && i > insert ? i + 1 : i;
                copy.Nodes[j] = Nodes[i];
                copy.Positions[j] = Positions[i];
                copy.Corner[j] = Corner[i];
                if (i == Count) break;
                copy.Ids[j] = i == insert ? Entity.Null : Ids[i];
                copy.Reverse[j] = Reverse[i];
                if (i == insert) copy.Reverse[j + 1] = Reverse[i];
                copy.Axes[j] = Axes[i];
            }
            return copy;
        }

        internal void ReplaceId(Entity old, Entity next)
        {
            if (old == Entity.Null || old == next) return;
            for (int i = 0; i < Count; i++) if (Ids[i] == old) Ids[i] = next;
            for (int i = 0; i <= Count; i++) if (Nodes[i] == old) Nodes[i] = next;
        }

        internal RoadRun Read(EntityManager em, int pivot, int newAt = -1, int created = 0)
        {
            var run = new RoadRun { Pivot = pivot, Forward = Forward, Backward = Backward };
            Entity at = Nodes[0];
            bool AtPosition(Entity node, int index) => em.HasComponent<Node>(node) &&
                math.distance(em.GetComponentData<Node>(node).m_Position, Positions[index]) <= .025f;
            if (!AtPosition(at, 0)) return null;
            for (int i = 0; i < Count; ++i)
            {
                int degree = HighwaySection.Degree(em, at);
                if (degree < 1 || i != 0 && degree != 2) return null;
                bool fresh = i >= newAt && i < newAt + created;
                Entity id = Ids[i];
                bool Match(Entity edge)
                {
                    if (!em.HasComponent<Edge>(edge) || em.HasComponent<Deleted>(edge) ||
                        !em.HasComponent<PrefabRef>(edge) || em.GetComponentData<PrefabRef>(edge).m_Prefab != Type ||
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
                var road = HighwaySection.Read(em, id, Rail);
                if (road == null || (Reverse[i] ? road.Backward : road.Forward) != Forward ||
                    (Reverse[i] ? road.Forward : road.Backward) != Backward) return null;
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

        internal bool Removes(Entity edge)
        {
            for (int j = 0; j < Removed; j++) if (Source.Ids[Cut + j] == edge) return true;
            return false;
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
                    em.GetComponentData<PrefabRef>(entity).m_Prefab == old.Type && CanCut(em, old.Id))
                {
                    found |= 1 << j;
                    return true;
                }
            }
            return false;
        }

        private static bool CanCut(EntityManager em, Entity edge) =>
            !em.HasComponent<Upgraded>(edge) && !em.HasBuffer<SubReplacement>(edge) &&
            (!em.HasBuffer<ConnectedNode>(edge) || em.GetBuffer<ConnectedNode>(edge, true).Length == 0) &&
            (!em.HasBuffer<ConnectedBuilding>(edge) || em.GetBuffer<ConnectedBuilding>(edge, true).Length == 0);

        internal void Submit(EntityCommandBuffer output)
        {
            for (int j = 0; j < Removed; j++)
            {
                var road = Run.Sections[Cut + j];
                RoadPlan.Define(output, RoadPlan.Course(road.Axis, road.Ends.m_Start, road.Ends.m_End, 0, 1),
                    Entity.Null, road.Id, CreationFlags.Delete);
            }
        }

        internal static string Prepare(EntityManager em, TerrainSystem terrain, NetworkDesign design,
            MoveEdit[] edits, out RoadPlan plan)
        {
            plan = null;
            int count = 0;
            foreach (var edit in edits) count += edit.Target.Count;
            if (count > NativeFit.MaxSegments)
                return "Select fewer nodes or shorten Move reach. A move can change up to 128 sections.";
            var courses = new NetCourse[count];
            var originals = new Entity[count];
            var types = new Entity[count];
            int start = 0;
            foreach (var edit in edits)
            {
                string issue = edit.Append(em, terrain, design, start, courses, originals, types);
                if (issue != null) return issue;
                start += edit.Target.Count;
            }
            design.MovePreview = edits;
            design.Path = edits[0].Path;
            plan = new RoadPlan(types[0], courses, types: types, originals: originals) { Design = design, Moves = edits };
            string problem = ElevationProfile.Check(em, terrain, plan, out plan.Separation, design.Anarchy);
            if (problem != null) { plan = null; return problem; }
            return "Checking the move…";
        }

        private string Append(EntityManager em, TerrainSystem terrain, NetworkDesign design, int start,
            NetCourse[] courses, Entity[] originals, Entity[] types)
        {
            for (int j = 0; j < Removed; ++j)
                if (!CanCut(em, Run.Sections[Cut + j].Id))
                    return "This section has attachments. Drag one of its nodes instead.";
            var curves = new LanePose[Target.Count][];
            float threshold = em.GetComponentData<NetGeometryData>(Target.Type).m_ElevationLimit;
            var heights = terrain.GetHeightData(true);
            for (int i = 0; i < Target.Count; ++i)
            {
                var c = Target.Axes[i];
                // A lane transition may have two offset physical mouths at
                // one logical node. Survey a continuous path for the panel,
                // but replay the exact original cubics and node positions.
                float3 from = Target.Positions[i], to = Target.Positions[i + 1];
                curves[i] = NetworkDesign.Points(new Bezier4x3(from, c.b + (from - c.a), c.c + (to - c.d), to));
                bool fresh = i >= Cut && i < Cut + Added;
                Entity a = fresh && i > Cut ? Entity.Null : Target.Nodes[i];
                Entity b = fresh && i + 1 < Cut + Added ? Entity.Null : Target.Nodes[i + 1];
                if (Target.Reverse[i]) { c = MathUtils.Invert(c); (a, b) = (b, a); (from, to) = (to, from); }
                int index = start + i;
                courses[index] = RoadPlan.Course(c, a, b, 0, 1);
                courses[index].m_StartPosition.m_Position = from;
                courses[index].m_EndPosition.m_Position = to;
                originals[index] = fresh ? Entity.Null : Target.Ids[i];
                types[index] = Target.Type;
                ElevationProfile.SetOffsets(ref heights, ref courses[index], threshold);
            }
            if (!ConnectPath.TrySurvey(curves, out Path)) return "The road would fold back on itself. Shorten the drag.";
            var range = em.GetComponentData<PlaceableNetData>(Target.Type).m_ElevationRange;
            foreach (var p in Path.Points)
            {
                if (Math.Abs(p.Curvature) * Run.Sections[0].Width * .5 >= 1)
                    return "This bend is tighter than the road. Reduce stiffness or shorten the drag.";
                if (design.Anarchy) continue;
                var pos = new float3((float)p.X, (float)p.Z, -(float)p.Y);
                float h = pos.y - TerrainUtils.SampleHeight(ref heights, pos);
                if (h < range.min - .05f || h > range.max + .05f)
                    return "This puts part of the road outside its height range. Reduce the height change.";
            }
            return null;
        }
    }
}
