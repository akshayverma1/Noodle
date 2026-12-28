using Colossal.Mathematics;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class RoadPlan
    {
        internal static NetCourse Course(Bezier4x3 curve, Entity start, Entity end, float from, float to)
        {
            CoursePos Position(bool first)
            {
                float t = first ? 0 : 1;
                var flags = CoursePosFlags.IsLeft | CoursePosFlags.IsRight;
                if (first && from == 0) flags |= CoursePosFlags.IsFirst;
                if (!first && to == 1) flags |= CoursePosFlags.IsLast;
                return new CoursePos
                {
                    m_Position = first ? curve.a : curve.d,
                    m_Entity = first ? start : end,
                    // Each definition carries one cubic. This is its local
                    // trim interval, never station along the composite path.
                    m_CourseDelta = t,
                    m_Flags = flags,
                    m_ParentMesh = -1,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.Tangent(curve, t))
                };
            }
            return new NetCourse
            {
                m_Curve = curve, m_Length = MathUtils.Length(curve), m_FixedIndex = -1,
                m_StartPosition = Position(true), m_EndPosition = Position(false)
            };
        }

        // Both ends of a road or track get the same lateral offset, even
        // when a node is shared. A one-ended offset would introduce an
        // S-bend. On a curve scale each handle by the local curvature so
        // the offset follows the original path and keeps both tangents.
        internal static Bezier4x3 OffsetAxis(Bezier4x3 c, float amount)
        {
            if (amount == 0) return c;
            void Shift(float2 tangent, float2 second, ref float3 point, ref float3 control)
            {
                if (math.lengthsq(tangent) < 1e-10f) return;
                var normal = MathUtils.Right(math.normalize(tangent));
                float k = (2f / 3f) * math.dot(second, normal) / math.lengthsq(tangent);
                var correction = normal * amount;
                control.xz = point.xz + correction + (control.xz - point.xz) * math.max(.1f, 1 - k * amount);
                point.xz += correction;
            }
            var result = c;
            Shift(c.b.xz - c.a.xz, c.a.xz - 2 * c.b.xz + c.c.xz, ref result.a, ref result.b);
            Shift(c.d.xz - c.c.xz, c.d.xz - 2 * c.c.xz + c.b.xz, ref result.d, ref result.c);
            return result;
        }

        // Don't split the connector or either half of a cut at incidental
        // overlaps. PreviewAnchorSystem keeps the original end nodes in
        // place during the game's separate node reduction pass.
        internal static void PreserveJunctions(ref NetCourse course)
        {
            course.m_StartPosition.m_Flags |= CoursePosFlags.DisableMerge;
            course.m_EndPosition.m_Flags |= CoursePosFlags.DisableMerge;
        }

        // Preserve both ends and the original cubic. Only the selected
        // portion changes type. Each prefab may run in either storage order.
        internal static void Cut(Bezier4x3 centre, Edge ends, float t, float3 junction, bool reverse, bool afterReverse,
            out NetCourse incoming, out NetCourse outgoing)
        {
            var start = MathUtils.Cut(centre, new float2(0, t));
            var end = MathUtils.Cut(centre, new float2(t, 1));
            // GenerateNodesSystem hashes an unanchored junction using all
            // three float coordinates, with exact equality. De Casteljau
            // subdivision and Position() can differ by a single float step.
            // Share the picked position with the connector before applying
            // physical lane offsets. Preserve each road's own tangent.
            start.d = end.a = junction;
            incoming = reverse ? Course(end, Entity.Null, ends.m_End, 0, 1)
                : Course(start, ends.m_Start, Entity.Null, 0, 1);
            var next = reverse ? start : end;
            var far = reverse ? ends.m_Start : ends.m_End;
            outgoing = Course(reverse == afterReverse ? next : MathUtils.Invert(next),
                afterReverse ? far : Entity.Null, afterReverse ? Entity.Null : far, 0, 1);
            PreserveJunctions(ref incoming);
            PreserveJunctions(ref outgoing);
        }
    }
}
