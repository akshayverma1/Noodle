using System;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Noodle.Mod;
using Unity.Entities;
using Unity.Mathematics;
using static Noodle.AdapterTests.Program;

namespace Noodle.AdapterTests
{
    internal static class StructureTests
    {
        internal static void Run()
        {
            var geometry = new NetGeometryData { m_ElevationLimit = 4 };
            CompositionFlags Flags(float2 start, float2 middle, float2 end) =>
                NetCompositionHelpers.GetElevationFlags(new Elevation(start), new Elevation(middle),
                    new Elevation(end), geometry);

            int count = 0;
            foreach (var source in new[]
            {
                new StructureProfile(0, 0, 0),
                new StructureProfile(0, 0, 12),
                new StructureProfile(12, 12, 0),
                new StructureProfile(12, 12, 12),
                new StructureProfile(0, new float2(7, 0), 0),
                new StructureProfile(0, new float2(0, -9), 0),
                new StructureProfile(0, new float2(8, -8), 0),
                new StructureProfile(5, 0, 0),
                new StructureProfile(0, -15, -15),
                new StructureProfile(-10, -10, -15),
            })
            foreach (bool flip in new[] { false, true })
            foreach (bool a in new[] { false, true })
            foreach (bool b in new[] { false, true })
            {
                var copy = default(NetCourse);
                copy.m_StartPosition.m_Position.y = -24;
                copy.m_EndPosition.m_Position.y = 130;
                source.Apply(ref copy, geometry, a, b, flip);
                var wanted = Flags(source.Start, source.Middle, source.End);
                var actual = Flags(copy.m_StartPosition.m_Elevation, copy.m_Elevation, copy.m_EndPosition.m_Elevation);
                if (!StructureProfile.Matches(wanted, actual, flip) ||
                    !math.all(copy.m_Elevation == (flip ? source.Middle.yx : source.Middle)) ||
                    copy.m_StartPosition.m_Position.y != -24 || copy.m_EndPosition.m_Position.y != 130)
                    throw new Exception($"Changed structure {source.Start}, {source.Middle}, {source.End}, cuts {a}/{b}, flip {flip}");
                ++count;
            }
            Check(count == 80, "Ground, bridge, tunnel, quay and retaining wall structures across cuts in both directions");
            var quay = Flags(0, new float2(5, 0), 0);
            Check(!StructureProfile.Matches(quay, quay, true) && !StructureProfile.Matches(default, quay, false) &&
                !StructureProfile.Matches(Flags(10, 10, 10), Flags(0, 5, 0), false) &&
                !StructureProfile.Matches(Flags(-14, -14, -14), Flags(0, -14, 0), false),
                "Reject swapped walls and automatic ground, bridge or tunnel changes");

            var point = new CoursePos { m_Flags = CoursePosFlags.FreeHeight | CoursePosFlags.LeftTransition };
            Check(StructureProfile.TerrainCut(point), "Recognize native terrain-only split");
            point.m_Entity = new Entity { Index = 1 };
            Check(!StructureProfile.TerrainCut(point) &&
                !StructureProfile.TerrainCut(new CoursePos { m_Flags = CoursePosFlags.FreeHeight }),
                "Keep junctions and length cuts separate from automatic terrain transitions");
        }
    }
}
