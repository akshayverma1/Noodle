using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Noodle.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    internal sealed partial class NetworkDesign
    {
        internal bool FollowRamp { get; private set; }
        internal bool FollowHeight { get; private set; }
        internal bool CanFollow => Mode == WorkMode.Split && Pick != null && (Pick.Interior || Pick.Second != null);

        private void SetFollow(bool follow)
        {
            if (Mode != WorkMode.Split || follow && !CanFollow || follow == FollowRamp) return;
            FollowRamp = follow;
            FollowHeight = follow && !ByHeight && Grade == 0;
            EndPick = null;
            Path = Other = null;
            ClearRoutes();
            if (follow) TangentRamp = false;
            Message = "";
        }

        private void PrepareFollowSearch()
        {
            if (CanFollow) fromA ??= new SlopeRoute(Pick, WorkMode.Split);
        }

        // B may be in the middle of the same section as A, several full
        // sections away, or exactly on a junction. It is a reference only.
        internal bool TryFollowPoint(EntityManager em, Entity entity, float3 hit, bool snap,
            out HighwayPick pick, out string hint)
        {
            hint = "Pick B farther along the same road, track or path.";
            pick = null;
            if (!CanFollow || !HighwayPick.TryPick(em, entity, hit, WorkMode.Smooth, false, out var target,
                out _, track: Pick.First.Track, path: Pick.First.Path)) return false;
            if (!em.HasComponent<Node>(entity))
            {
                var axis = target.First.Axis;
                MathUtils.Distance(axis.xz, hit.xz, out float t);
                var point = MathUtils.Position(axis, t);
                float radius = snap ? math.min(HighwayLanes.SnapMetres, MathUtils.Length(axis.xz) * .2f) : .01f;
                if (math.distance(axis.a.xz, point.xz) > radius && math.distance(axis.d.xz, point.xz) > radius)
                {
                    target.Position = point;
                    target.T = t;
                    target.Interior = true;
                    target.Node = Entity.Null;
                }
            }
            pick = target;
            hint = "Click to end the parallel stretch at B.";
            return true;
        }

        private string Follow(EntityManager em, double start, double approach, bool clearJunction, double? lift,
            out ParallelFork ramp)
        {
            ramp = null;
            if (!CanFollow || EndPick == null) return "Pick B along the main road, track or path.";
            const string ahead = "Pick B ahead of the branch on the same road, track or path.";
            var first = Pick.Second ?? Pick.First;
            bool forward = Pick.Interior ? Pick.FromEnd : first.Ends.m_Start == Pick.Node;
            var node = forward ? first.Ends.m_End : first.Ends.m_Start;
            var axis = forward ? first.Axis : MathUtils.Invert(first.Axis);
            float a = Pick.Interior ? forward ? Pick.T : 1 - Pick.T : 0;
            float b = 1;
            var guide = new List<LanePose[]>();
            bool onFirst = EndPick.Interior ? EndPick.First.Id == first.Id : EndPick.Node == node;
            if (onFirst && EndPick.Interior) b = forward ? EndPick.T : 1 - EndPick.T;
            if (b <= a) return ahead;
            var initial = MathUtils.Cut(axis, new float2(a, b));
            guide.Add(Points(initial));
            double finalOffset = SecondOffset;
            if (!onFirst)
            {
                PrepareFollowSearch();
                var end = EndPick;
                if (end.Interior)
                {
                    var next = fromA.Across(em, end.First.Ends, end.T > .5f ? end.First.Ends.m_End : end.First.Ends.m_Start);
                    if (next == Entity.Null) return ahead;
                    end = new HighwayPick { Node = next, First = end.First, FollowEdge = true };
                }
                var run = fromA.Between(em, end);
                if (run == null || run.Count >= NativeFit.MaxSegments) return ahead;
                for (int i = 0; i < run.Count; ++i)
                {
                    var c = run.Axis(i);
                    if (i == run.Count - 1 && EndPick.Interior)
                        c = MathUtils.Cut(c, new float2(0, run.Reverse[i] ? 1 - EndPick.T : EndPick.T));
                    guide.Add(Points(c));
                }
                finalOffset = (Right != Entry ? 1 : -1) * (.5 * (run.Sections[run.Count - 1].Width + Second.Width) + Gap);
            }
            double shift = math.dot(initial.a.xz - Pick.Position.xz, MathUtils.Right(Pick.Direction));
            if (onFirst) finalOffset -= shift;
            // Keep the existing logical contact on a staggered junction.
            double height = initial.a.y - Pick.Position.y;
            if (Math.Abs(height) > .0001)
                foreach (var curve in guide)
                    for (int i = 0; i < curve.Length; ++i)
                    {
                        var q = curve[i];
                        curve[i] = new LanePose(q.X, q.Y, q.Z - height, q.Tx, q.Ty);
                    }
            if (!ParallelFork.TryFollow(guide, start - shift, finalOffset, Taper, Second.Width * .5,
                out ramp, approach, clearJunction, FollowHeight ? (double?)null : Grade, lift))
                return "Try a shorter stretch, a smaller gap or more room beyond the taper.";
            return null;
        }
    }
}
