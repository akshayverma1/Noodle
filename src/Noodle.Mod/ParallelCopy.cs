using Colossal.Mathematics;
using Game.Prefabs;
using Game.Tools;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class NetworkDesign
    {
        internal bool CopyBeside => Mode == WorkMode.Parallel;
        internal bool FlipCopy;
        internal bool[] CopyReverse;

        // Use the same selection as Smooth. The existing chain is only a
        // survey, never a relocation or a target for implicit end snaps.
        private string PrepareCopy(EntityManager em, out RoadPlan plan)
        {
            plan = null;
            CopyReverse = null;
            Chain = SelectedRun(em);
            if (Chain == null) return "Choose both ends of one continuous road, path or track.";
            // Maintain a constant offset and leave the requested clearance
            // at the widest point, regardless of the order of the picks.
            double width = 0;
            var halfWidths = new double[Chain.Count];
            var survey = new LanePose[Chain.Count][];
            var staggered = new bool[Chain.Count];
            for (int i = 1; i < Chain.Count; ++i)
                staggered[i] = RoadRun.KeepCopyOffset(Chain.Sections[i - 1], Chain.Sections[i],
                    Chain.Degrees[i], Chain.Axis(i - 1), Chain.Axis(i));
            for (int i = 0; i < survey.Length; ++i)
            {
                width = math.max(width, Chain.Sections[i].Width);
                halfWidths[i] = Chain.Sections[i].Width * .5;
                survey[i] = Points(Chain.CopyAxis(em, i, staggered));
            }
            GapFloor = -width;
            Gap = math.max(GapFloor, Gap);
            double shift = (Right ? 1 : -1) * (width + Gap);
            switch (ParallelFit.TryFit(survey, shift, halfWidths, out var spans,
                ChangeNodes ? i => CanCombine(em, i) : null, staggered))
            {
                case ParallelFit.Problem.Fold: return "The inside edge would fold over. Reduce the gap or switch sides.";
                case ParallelFit.Problem.Fit: return "Try a shorter stretch or a smaller gap.";
            }

            var types = new Entity[spans.Length];
            var sources = new Entity[spans.Length];
            var courses = new NetCourse[spans.Length];
            var curves = new LanePose[spans.Length][];
            CopyReverse = new bool[spans.Length];
            for (int i = 0; i < spans.Length; ++i)
            {
                // ParallelFit tags every circular join with the preceding
                // edge, even when the join itself requires several cubics.
                int index = spans[i].Source;
                var source = Chain.Sections[index];
                sources[i] = source.Id;
                types[i] = source.Type;
                bool reverse = Chain.Reverse[index];
                CopyReverse[i] = reverse != FlipCopy;
                var c = RoadPlan.Cubic(spans[i].Curve, false);
                curves[i] = Points(c);
                courses[i] = RoadPlan.Course(CopyReverse[i] ? MathUtils.Invert(c) : c, Entity.Null, Entity.Null, 0, 1);
                int last = spans[i].LastSource;
                bool before = i > 0 && spans[i - 1].LastSource == index;
                bool after = i + 1 < spans.Length && spans[i + 1].Source == last;
                if (!before && staggered[index])
                {
                    // Translate the original node with its incoming road. Keep
                    // the offset physical curves intact in either traffic direction.
                    var node = em.GetComponentData<Game.Net.Node>(Chain.NodeAt(index)).m_Position;
                    ref var previous = ref courses[i - 1];
                    var end = CopyReverse[i - 1] ? previous.m_Curve.a : previous.m_Curve.d;
                    node += end - Chain.Axis(index - 1).d;
                    if (CopyReverse[i - 1]) previous.m_StartPosition.m_Position = node;
                    else previous.m_EndPosition.m_Position = node;
                    if (CopyReverse[i]) courses[i].m_EndPosition.m_Position = node;
                    else courses[i].m_StartPosition.m_Position = node;
                }
                var profile = ElevationProfile.Read(em, source.Id);
                if (last != index)
                {
                    // Retain the original hints at both ends of a merged bridge or tunnel.
                    var far = ElevationProfile.Read(em, Chain.Sections[last].Id);
                    profile = reverse ? new StructureProfile(far.Start, profile.Middle, profile.End) :
                        new StructureProfile(profile.Start, profile.Middle, far.End);
                }
                profile.Apply(ref courses[i], em.GetComponentData<NetGeometryData>(source.Type),
                    reverse ? after : before, reverse ? before : after, FlipCopy);
            }
            if (!ConnectPath.TrySurveyConnected(curves, out Path)) return "Choose a shorter stretch to copy.";
            plan = new RoadPlan(types[0], courses, types: types)
                { Design = this, CopySources = sources, CopyFlipped = FlipCopy };
            return "Checking parallel copy…";
        }
    }
}
