using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // A node provides one shared hint to all approaches. The edge carries
    // the independent left and right values that distinguish a quay from
    // a bridge or a retaining wall from a tunnel.
    internal readonly struct StructureProfile
    {
        internal readonly float2 Start, Middle, End;

        internal StructureProfile(float2 start, float2 middle, float2 end)
        {
            Start = start;
            Middle = middle;
            End = end;
        }

        // An extra node in a graded approach cannot borrow just one end.
        // Ask the game's own selector which structure the whole edge uses.
        // Keep one-sided treatments on the edge so a new node cannot spread
        // a wall from one side to the other.
        internal float2 Interior(NetGeometryData geometry)
        {
            var flags = NetCompositionHelpers.GetElevationFlags(new Elevation(Start),
                new Elevation(Middle), new Elevation(End), geometry);
            float limit = geometry.m_ElevationLimit;
            if ((flags.m_General & CompositionFlags.General.Elevated) != 0)
                return math.max(Middle, 2 * limit);
            if ((flags.m_General & CompositionFlags.General.Tunnel) != 0)
                return math.min(Middle, -3 * limit);
            var both = flags.m_Left & flags.m_Right;
            if ((both & CompositionFlags.Side.Raised) != 0) return limit;
            if ((both & CompositionFlags.Side.Lowered) != 0) return -limit;
            return default;
        }

        // The caller identifies cuts in the original storage direction.
        // A reversed copy keeps the wall on the same physical side.
        internal void Apply(ref NetCourse course, NetGeometryData geometry,
            bool cutStart, bool cutEnd, bool flip = false)
        {
            var interior = cutStart || cutEnd ? Interior(geometry) : default;
            var start = cutStart ? interior : Start;
            var end = cutEnd ? interior : End;
            course.m_StartPosition.m_Elevation = flip ? end.yx : start;
            course.m_Elevation = flip ? Middle.yx : Middle;
            course.m_EndPosition.m_Elevation = flip ? start.yx : end;
        }

        internal static bool Matches(CompositionFlags source, CompositionFlags preview, bool flip)
        {
            const CompositionFlags.General general = CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel;
            const CompositionFlags.Side side = CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered;
            if (flip) source = NetCompositionHelpers.InvertCompositionFlags(source);
            return ((source.m_General ^ preview.m_General) & general) == 0 &&
                ((source.m_Left ^ preview.m_Left) & side) == 0 &&
                ((source.m_Right ^ preview.m_Right) & side) == 0;
        }

        internal static bool TerrainCut(CoursePos point) =>
            point.m_Entity == Entity.Null && (point.m_Flags & CoursePosFlags.FreeHeight) != 0 &&
            (point.m_Flags & (CoursePosFlags.LeftTransition | CoursePosFlags.RightTransition)) != 0;
    }
}
