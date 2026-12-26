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
            public bool Underground;
            public Entity SelectedA, SelectedB, Hover;
            [ReadOnly] public EntityTypeHandle Entities;
            [ReadOnly] public ComponentTypeHandle<Node> Nodes;
            [ReadOnly] public BufferTypeHandle<ConnectedEdge> Connected;
            [ReadOnly] public ComponentLookup<Edge> Edges;
            [ReadOnly] public ComponentLookup<EdgeGeometry> Geometry;
            [ReadOnly] public ComponentLookup<Road> Roads;
            [ReadOnly] public ComponentLookup<PrefabRef> Types;
            [ReadOnly] public ComponentLookup<TrackData> Tracks;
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
                    if (!Tracks.HasComponent(type) || !TrackGeometry.Supported(Tracks[type].m_TrackType)) return false;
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
                    if (node == SelectedA || node == SelectedB || node == Hover) continue;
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
            var draw = new DrawSlopeNodes
            {
                Output = buffer,
                Clip = camera.projectionMatrix * camera.worldToCameraMatrix,
                Underground = Underground,
                SelectedA = Design.Pick?.Node ?? Entity.Null,
                SelectedB = Design.EndPick?.Node ?? Entity.Null,
                Hover = hover?.Node ?? Entity.Null,
                Entities = GetEntityTypeHandle(),
                Nodes = GetComponentTypeHandle<Node>(true),
                Connected = GetBufferTypeHandle<ConnectedEdge>(true),
                Edges = GetComponentLookup<Edge>(true),
                Geometry = GetComponentLookup<EdgeGeometry>(true),
                Roads = GetComponentLookup<Road>(true),
                Types = GetComponentLookup<PrefabRef>(true),
                Tracks = GetComponentLookup<TrackData>(true),
                Compositions = GetComponentLookup<Composition>(true),
                Shapes = GetComponentLookup<NetCompositionData>(true),
                Owners = GetComponentLookup<Owner>(true),
                FixedEdges = GetComponentLookup<Fixed>(true)
            }.Schedule(slopeNodes, deps);
            overlay.AddBufferWriter(draw);
            return draw;
        }

        // A direct node hit always wins. Once A is picked, hovering anywhere
        // on an edge extends the selection through that edge to its far node.
        internal HighwayPick SlopeEnd(Entity hit, HighwayPick nearest)
        {
            if (!Design.AwaitingEnd || !EntityManager.HasComponent<Edge>(hit)) return nearest;
            var ends = EntityManager.GetComponentData<Edge>(hit);
            var target = Design.Route.Across(EntityManager, ends, nearest.Node);
            if (target == Entity.Null) return nearest;
            if (target != nearest.Node || nearest.First.Id != hit)
            {
                var c = EntityManager.GetComponentData<Curve>(hit).m_Bezier;
                var position = target == ends.m_Start ? c.a : c.d;
                if (!HighwayPick.TryPick(EntityManager, hit, position, WorkMode.Slope,
                    config.leftHandTraffic, out var other, out _)) return nearest;
                nearest = other;
            }
            nearest.FollowEdge = true;
            return nearest;
        }
    }
}
