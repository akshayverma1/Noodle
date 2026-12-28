using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Buffer = Game.Rendering.OverlayRenderSystem.Buffer;

namespace Noodle.Mod
{
    public sealed partial class ConnectTool
    {
        private EntityQuery slopeNodes;
        private NativeParallelHashSet<Entity> nodeFilter;
        private JobHandle targetReader;
        private HighwayPick targetStart;
        private HighwayPick[] targetSelection;
        private WorkMode targetMode;

        private void ReleaseTargets()
        {
            targetReader.Complete();
            if (nodeFilter.IsCreated) nodeFilter.Dispose();
            targetStart = null;
            targetSelection = null;
        }

        private void UpdateTargets()
        {
            var start = Design.EditingRun ? Anchor : null;
            var selection = Design.Mode == WorkMode.Move && Design.Selection.Length > 0 ? Design.Selection : null;
            if (nodeFilter.IsCreated && targetStart == start && targetMode == Design.Mode && targetSelection == selection) return;
            targetReader.Complete();
            targetStart = start;
            targetSelection = selection;
            targetMode = Design.Mode;
            if (!nodeFilter.IsCreated) nodeFilter = new NativeParallelHashSet<Entity>(128, Allocator.Persistent);
            else nodeFilter.Clear();
            // Run tools include reachable nodes. Move already paints the selected
            // group in colour, so exclude those nodes from the grey background.
            if (selection != null)
                foreach (var pick in selection) nodeFilter.Add(pick.Node);
            if (targetStart == null) return;
            foreach (var node in Design.RouteFromAnchor(ReplacingStart).Targets(EntityManager))
                if (node != targetStart.Node) nodeFilter.Add(node);
        }

        internal bool CanEndRun(HighwayPick candidate)
        {
            if (!Design.EditingRun || Anchor == null) return true;
            if (candidate == null || candidate.Node == Anchor.Node ||
                Design.Mode != WorkMode.Slope && !candidate.First.SameNetwork(Anchor.First)) return false;
            UpdateTargets();
            return candidate.FollowEdge ? Design.RouteFromAnchor(ReplacingStart).FitsApproach(candidate) : nodeFilter.Contains(candidate.Node);
        }

        private void CreateSlopeOverlay()
        {
            slopeNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Fixed>() }
            });
        }

        // Adapted from Network Tools, OverlaySystem.DrawNodesJob.cs.
        // Copyright (c) 2025 Luca Rager, MIT license in NOTICE.txt.
        // The vanilla overlay buffer is a single writer. Cull in clip space
        // before looking up any of the incident geometry.
        [BurstCompile]
        private struct DrawSlopeNodes : IJobChunk
        {
            public Buffer Output;
            public float4x4 Clip;
            public bool Underground, ExcludeSelection;
            public Entity Held, Other, Hover;
            [ReadOnly] public NativeParallelHashSet<Entity> Targets;
            [ReadOnly] public EntityTypeHandle Entities;
            [ReadOnly] public ComponentTypeHandle<Node> Nodes;
            [ReadOnly] public BufferTypeHandle<ConnectedEdge> Connected;
            [ReadOnly] public ComponentLookup<Edge> Edges;
            [ReadOnly] public ComponentLookup<EdgeGeometry> Geometry;
            [ReadOnly] public ComponentLookup<Road> Roads;
            [ReadOnly] public ComponentLookup<PrefabRef> Types;
            [ReadOnly] public ComponentLookup<TrackData> Tracks;
            [ReadOnly] public ComponentLookup<PathwayData> Paths;
            [ReadOnly] public ComponentLookup<Composition> Compositions;
            [ReadOnly] public ComponentLookup<NetCompositionData> Shapes;
            [ReadOnly] public ComponentLookup<Owner> Owners;
            [ReadOnly] public ComponentLookup<Fixed> FixedEdges;

            private bool Visible(Entity id)
            {
                if (!Edges.HasComponent(id) || !Geometry.HasComponent(id) ||
                    Owners.HasComponent(id) || FixedEdges.HasComponent(id)) return false;
                if (!Roads.HasComponent(id))
                {
                    if (!Types.HasComponent(id)) return false;
                    var type = Types[id].m_Prefab;
                    if (!Paths.HasComponent(type) &&
                        (!Tracks.HasComponent(type) || !TrackGeometry.Supported(Tracks[type].m_TrackType))) return false;
                }
                if (!Compositions.HasComponent(id)) return !Underground;
                var shape = Compositions[id].m_Edge;
                bool tunnel = Shapes.HasComponent(shape) &&
                    (Shapes[shape].m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;
                return tunnel == Underground;
            }

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                var entities = chunk.GetNativeArray(Entities);
                var nodes = chunk.GetNativeArray(ref Nodes);
                var edges = chunk.GetBufferAccessor(ref Connected);
                for (int i = 0; i < chunk.Count; i++)
                {
                    var position = nodes[i].m_Position;
                    var point = math.mul(Clip, new float4(position, 1));
                    if (point.w <= 0 || math.cmax(math.abs(point.xy)) > point.w * 1.06f) continue;
                    var node = entities[i];
                    if (node == Held || node == Other || node == Hover) continue;
                    if (ExcludeSelection && Targets.Contains(node)) continue;
                    if (Held != Entity.Null && !Targets.Contains(node)) continue;
                    var attached = edges[i];
                    float sum = 0;
                    int count = 0;
                    for (int j = 0; j < attached.Length; j++)
                    {
                        Entity edge = attached[j].m_Edge;
                        if (!Visible(edge)) continue;
                        var shape = Geometry[edge];
                        var end = Edges[edge].m_Start == node ? shape.m_Start : shape.m_End;
                        sum += math.distance(end.m_Left.a, end.m_Right.a);
                        ++count;
                    }
                    if (count == 0) continue;
                    float diameter = math.clamp(.5f * sum / count, 4f, 16f);
                    Output.DrawCircle(new Color(.84f, .86f, .88f, .62f), new Color(.57f, .60f, .64f, .32f),
                        .45f, 0, new float2(0, 1), position + new float3(0, .45f, 0), diameter);
                }
            }
        }

        private JobHandle ShowSlopeNodes(Buffer buffer, JobHandle deps, HighwayPick hover)
        {
            if (!cameras.TryGetViewer(out var viewer)) return deps;
            var camera = viewer.camera;
            UpdateTargets();
            var draw = new DrawSlopeNodes
            {
                Output = buffer,
                Clip = camera.projectionMatrix * camera.worldToCameraMatrix,
                Underground = Underground,
                ExcludeSelection = targetSelection != null,
                Held = targetStart?.Node ?? Entity.Null,
                Other = Replacing == Repick.None ? Design.EndPick?.Node ?? Entity.Null : Entity.Null,
                Hover = hover?.Node ?? Entity.Null,
                Targets = nodeFilter,
                Entities = GetEntityTypeHandle(),
                Nodes = GetComponentTypeHandle<Node>(true),
                Connected = GetBufferTypeHandle<ConnectedEdge>(true),
                Edges = GetComponentLookup<Edge>(true),
                Geometry = GetComponentLookup<EdgeGeometry>(true),
                Roads = GetComponentLookup<Road>(true),
                Types = GetComponentLookup<PrefabRef>(true),
                Tracks = GetComponentLookup<TrackData>(true),
                Paths = GetComponentLookup<PathwayData>(true),
                Compositions = GetComponentLookup<Composition>(true),
                Shapes = GetComponentLookup<NetCompositionData>(true),
                Owners = GetComponentLookup<Owner>(true),
                FixedEdges = GetComponentLookup<Fixed>(true)
            }.Schedule(slopeNodes, deps);
            targetReader = draw;
            overlay.AddBufferWriter(draw);
            return draw;
        }

        // A direct node hit always wins. Once one end is fixed, hovering anywhere
        // on an edge extends the selection through that edge to its far node.
        internal HighwayPick SlopeEnd(Entity hit, HighwayPick nearest)
        {
            if (Anchor == null || !EntityManager.HasComponent<Edge>(hit)) return nearest;
            var ends = EntityManager.GetComponentData<Edge>(hit);
            var target = Design.RouteFromAnchor(ReplacingStart).Across(EntityManager, ends, nearest.Node);
            if (target == Entity.Null) return null;
            if (target != nearest.Node || nearest.First.Id != hit)
            {
                var c = EntityManager.GetComponentData<Curve>(hit).m_Bezier;
                var position = target == ends.m_Start ? c.a : c.d;
                if (!HighwayPick.TryPick(EntityManager, hit, position, Design.Mode,
                    config.leftHandTraffic, out var other, out _)) return nearest;
                nearest = other;
            }
            nearest.FollowEdge = true;
            return nearest;
        }
    }
}
