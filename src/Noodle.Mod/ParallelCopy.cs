using Colossal.Mathematics;
using Game.Prefabs;
using Game.Simulation;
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
        private string PrepareCopy(EntityManager em, TerrainSystem terrain, out RoadPlan plan)
        {
            plan = null;
            CopyReverse = null;
            Chain = RoadRun.Between(em, Pick, EndPick, allowSingle: true);
            if (Chain == null) return "Choose both ends of one continuous road or track.";
            var source = Chain.Sections[0];
            var type = source.Type;
            if (!HighwayCatalog.Available(em, type, source.Rail)) return "Choose an unlocked road or track.";
            double half = source.Width * .5;
            double shift = (Right ? 1 : -1) * (source.Width + Gap);
            var survey = new LanePose[Chain.Count][];
            for (int i = 0; i < survey.Length; ++i) survey[i] = Points(Chain.Axis(i));
            switch (ParallelFit.TryFit(survey, shift, half, out var spans))
            {
                case ParallelFit.Problem.Fold: return "The inside edge would fold over. Reduce the gap or switch sides.";
                case ParallelFit.Problem.Corner: return "This stretch has a sharp corner. Smooth it first or stop at the corner.";
                case ParallelFit.Problem.Fit: return "Try a shorter stretch or a smaller gap.";
            }

            var axes = new Bezier4x3[spans.Length];
            for (int i = 0; i < axes.Length; i++)
            {
                axes[i] = RoadPlan.Cubic(spans[i].Curve, false);
                if (i == 0) continue;
                // Share the exact float coordinates on both sides of the
                // node, including small differences in native tangents.
                var p = (axes[i - 1].d + axes[i].a) * .5f;
                axes[i - 1].c += p - axes[i - 1].d;
                axes[i].b += p - axes[i].a;
                axes[i - 1].d = axes[i].a = p;
            }
            var heights = terrain.GetHeightData(true);
            var limit = em.GetComponentData<NetGeometryData>(type).m_ElevationLimit;
            var courses = new NetCourse[axes.Length];
            var curves = new LanePose[axes.Length][];
            CopyReverse = new bool[axes.Length];
            for (int i = 0; i < axes.Length; ++i)
            {
                CopyReverse[i] = Chain.Reverse[spans[i].Source] != FlipCopy;
                var c = axes[i];
                curves[i] = Points(c);
                courses[i] = RoadPlan.Course(CopyReverse[i] ? MathUtils.Invert(c) : c, Entity.Null, Entity.Null, 0, 1);
                ElevationProfile.SetOffsets(ref heights, ref courses[i], limit);
            }
            if (!ConnectPath.TryFromBeziers(curves, out Path)) return "Choose a shorter stretch to copy.";
            plan = new RoadPlan(type, courses) { Design = this };
            string problem = ElevationProfile.Check(em, terrain, plan, out plan.Separation, Anarchy);
            if (problem != null) { plan = null; return problem; }
            return "Checking parallel copy…";
        }
    }
}
