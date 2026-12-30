using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // The game renders every mouth at the logical node height even where
    // the saved Curve ends are far apart. Fit one common grade across these
    // mouths after native geometry and before lanes. Only derived geometry
    // changes. No custom component, player save data or prefab modification.
    public sealed partial class JunctionGradeSystem : GameSystemBase
    {
        private EntityQuery updated, all;
        private bool loaded;

        protected override void OnCreate()
        {
            base.OnCreate();
            EntityQuery Query(bool changesOnly)
            {
                var filter = new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(),
                        ComponentType.ReadWrite<EdgeGeometry>(), ComponentType.ReadWrite<StartNodeGeometry>(),
                        ComponentType.ReadWrite<EndNodeGeometry>() },
                    None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
                    Any = changesOnly ? new[] { ComponentType.ReadOnly<Updated>() } : new ComponentType[0]
                };
                return GetEntityQuery(filter);
            }
            all = Query(false);
            updated = Query(true);
        }

        protected override void OnGameLoaded(Context context) => loaded = true;

        protected override void OnUpdate()
        {
            var query = loaded ? all : updated;
            loaded = false;
            if (query.IsEmptyIgnoreFilter) return;
            Dependency = new FitGrade
            {
                Entities = GetEntityTypeHandle(),
                Edges = GetComponentLookup<Edge>(true),
                Curves = GetComponentLookup<Curve>(true),
                Nodes = GetComponentLookup<Node>(true),
                Links = GetBufferLookup<ConnectedEdge>(true),
                Roads = GetComponentLookup<Road>(true),
                Shapes = GetComponentTypeHandle<EdgeGeometry>(),
                Starts = GetComponentTypeHandle<StartNodeGeometry>(),
                Ends = GetComponentTypeHandle<EndNodeGeometry>()
            }.ScheduleParallel(query, Dependency);
        }

        private struct Plane
        {
            internal float3 Origin;
            internal float2 Slope;
            internal float Height(float3 p) => Origin.y + math.dot(p.xz - Origin.xz, Slope);

            private void Apply(ref Bezier4x3 c, ref Bounds3 bounds)
            {
                if (math.all(c.a == 0) && math.all(c.d == 0)) return;
                c.a.y = Height(c.a);
                c.b.y = Height(c.b);
                c.c.y = Height(c.c);
                c.d.y = Height(c.d);
                Enclose(ref bounds, c);
            }

            private void Apply(ref Segment s, ref Bounds3 bounds)
            {
                Apply(ref s.m_Left, ref bounds);
                Apply(ref s.m_Right, ref bounds);
                Lengths(ref s);
            }

            internal void Fit(ref EdgeNodeGeometry g)
            {
                Apply(ref g.m_Left, ref g.m_Bounds);
                Apply(ref g.m_Right, ref g.m_Bounds);
                Apply(ref g.m_Middle, ref g.m_Bounds);
            }
        }

        private static void Lengths(ref Segment s) =>
            s.m_Length = new float2(MathUtils.Length(s.m_Left), MathUtils.Length(s.m_Right));

        private static void Enclose(ref Bounds3 box, Bezier4x3 c)
        {
            box.min.y = math.min(box.min.y, math.cmin(c.y.abcd));
            box.max.y = math.max(box.max.y, math.cmax(c.y.abcd));
        }

        [BurstCompile]
        private struct FitGrade : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle Entities;
            [ReadOnly] public ComponentLookup<Edge> Edges;
            [ReadOnly] public ComponentLookup<Curve> Curves;
            [ReadOnly] public ComponentLookup<Node> Nodes;
            [ReadOnly] public ComponentLookup<Road> Roads;
            [ReadOnly] public BufferLookup<ConnectedEdge> Links;
            public ComponentTypeHandle<EdgeGeometry> Shapes;
            public ComponentTypeHandle<StartNodeGeometry> Starts;
            public ComponentTypeHandle<EndNodeGeometry> Ends;

            private bool Pitch(Entity node, out Plane plane)
            {
                plane = default;
                if (!Links.TryGetBuffer(node, out var arms) || arms.Length < 2 ||
                    !Nodes.TryGetComponent(node, out var joint)) return false;
                float3 origin = joint.m_Position;
                float3 sum = 0;
                float2 xy = 0;
                float xx = 0, zz = 0, xz = 0;
                float low = float.MaxValue, high = float.MinValue;
                bool offset = false;
                for (int i = 0; i < arms.Length; ++i)
                {
                    var id = arms[i].m_Edge;
                    if (!Roads.HasComponent(id) || !Curves.TryGetComponent(id, out var curve)) return false;
                    var c = curve.m_Bezier;
                    float3 p = (Edges[id].m_Start == node ? c.a : c.d) - origin;
                    offset |= math.lengthsq(p.xz) > .75f * .75f && math.abs(p.y) > .001f;
                    low = math.min(low, p.y);
                    high = math.max(high, p.y);
                    sum += p;
                    xy += p.xz * p.y;
                    xx += p.x * p.x;
                    zz += p.z * p.z;
                    xz += p.x * p.z;
                }
                if (!offset || high - low < .002f) return false;
                // Least squares around the mean. A ridge term gives two
                // collinear approaches a longitudinal slope with no bank.
                float3 mean = sum / arms.Length;
                xy -= sum.xz * mean.y;
                xx -= sum.x * mean.x;
                zz -= sum.z * mean.z;
                xz -= sum.x * mean.z;
                if (xx + zz < 1f) return false;
                float ridge = .0001f * (xx + zz);
                xx += ridge;
                zz += ridge;
                float determinant = xx * zz - xz * xz;
                plane.Origin = origin + mean;
                plane.Slope = new float2(zz * xy.x - xz * xy.y, xx * xy.y - xz * xy.x) / determinant;
                return math.all(math.isfinite(plane.Slope));
            }

            // Leave the opposite native junction untouched. Blend each side
            // to the requested centreline height and derivative at midspan.
            private static void Side(ref Bezier4x3 a, ref Bezier4x3 b, Bezier4x3 c,
                bool start, Plane from, bool end, Plane to, ref Bounds3 bounds)
            {
                if (start)
                {
                    a.a.y = from.Height(a.a);
                    a.b.y = from.Height(a.b);
                }
                if (end)
                {
                    b.d.y = to.Height(b.d);
                    b.c.y = to.Height(b.c);
                }
                MathUtils.Distance(c.xz, a.d.xz, out float t);
                var tangent = MathUtils.Tangent(c, t);
                float rise = tangent.y / math.max(.001f, math.length(tangent.xz));
                a.d.y = b.a.y = MathUtils.Position(c, t).y;
                a.c.y = a.d.y - rise * math.distance(a.c.xz, a.d.xz);
                b.b.y = b.a.y + rise * math.distance(b.a.xz, b.b.xz);
                Enclose(ref bounds, a);
                Enclose(ref bounds, b);
            }

            public void Execute(in ArchetypeChunk chunk, int index, bool useEnabledMask, in v128 mask)
            {
                var ids = chunk.GetNativeArray(Entities);
                var shapes = chunk.GetNativeArray(ref Shapes);
                var starts = chunk.GetNativeArray(ref Starts);
                var ends = chunk.GetNativeArray(ref Ends);
                for (int i = 0; i < ids.Length; i++)
                {
                    if (!Roads.HasComponent(ids[i])) continue;
                    var edge = Edges[ids[i]];
                    bool first = Pitch(edge.m_Start, out var from);
                    bool last = Pitch(edge.m_End, out var to);
                    if (!first && !last) continue;
                    var shape = shapes[i];
                    var axis = Curves[ids[i]].m_Bezier;
                    if (first)
                    {
                        var start = starts[i];
                        from.Fit(ref start.m_Geometry);
                        starts[i] = start;
                    }
                    if (last)
                    {
                        var end = ends[i];
                        to.Fit(ref end.m_Geometry);
                        ends[i] = end;
                    }
                    Side(ref shape.m_Start.m_Left, ref shape.m_End.m_Left, axis, first, from, last, to, ref shape.m_Bounds);
                    Side(ref shape.m_Start.m_Right, ref shape.m_End.m_Right, axis, first, from, last, to, ref shape.m_Bounds);
                    Lengths(ref shape.m_Start);
                    Lengths(ref shape.m_End);
                    shapes[i] = shape;
                }
            }
        }
    }
}
