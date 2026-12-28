using System;
using static System.Math;

namespace Noodle.Core
{
    /// <summary>Two open carriageways meeting a shared stem.</summary>
    public sealed class MergeSolver
    {
        // Both arms are measured towards the shared junction. The caller
        // chooses the direction of traffic on each arm and the stem.
        public ConnectPath Approach { get; private set; }
        public ConnectPath Return { get; private set; }
        public ConnectPath Stem { get; private set; }
        public LanePose Junction => Stem.At(0);
        public double Grade { get; private set; }
        public double Rise { get; private set; }

        public static bool TryCreate(LanePose a, LanePose b, double forwardOffset, double reverseOffset,
            double taper, double run, double shift, double bearing, double grade, double? rise,
            out MergeSolver result, bool eased = false, bool clearJunction = false, bool sharedTrack = false)
        {
            result = null;
            if (!a.IsValid || !b.IsValid || !(a.DistanceTo(b) > .01) || !(taper > 0 && run > 0) ||
                !LanePose.Finite(shift) || !LanePose.Finite(bearing) || !LanePose.Finite(grade) ||
                !LanePose.Finite(rise ?? 0) || !LanePose.Finite(forwardOffset) || !LanePose.Finite(reverseOffset))
                return false;
            // Bisect the actual outward bearings, independent of pick order.
            // Use the perpendicular to the mouths when the directions cancel.
            double aa = Atan2(a.Ty, a.Tx), ab = Atan2(b.Ty, b.Tx);
            double x = Cos(aa) + Cos(ab), y = Sin(aa) + Sin(ab);
            double h = (Abs(x) + Abs(y) < 1e-7 ?
                Atan2(a.Y - b.Y, a.X - b.X) - Sign(forwardOffset - reverseOffset) * PI / 2 :
                Atan2(y, x)) + bearing * PI / 180;
            double tx = Cos(h), ty = Sin(h);
            double stagger = (a.X - b.X) * tx + (a.Y - b.Y) * ty;
            double reach = taper + Abs(stagger) * .5;
            double midX = (a.X + b.X) * .5, midY = (a.Y + b.Y) * .5;
            double baseZ = (a.Z + b.Z) * .5;
            double slope = rise.HasValue ? rise.Value / (.75 * run) : grade * .01;
            double lift = rise ?? .75 * slope * run;
            LanePose At(double d, double lateral, double angle = 0) =>
                new LanePose(midX + d * tx - (lateral + shift) * ty, midY + d * ty + (lateral + shift) * tx,
                    baseZ + (d > reach ? lift : 0), Cos(h + angle), Sin(h + angle));
            bool Arm(LanePose start, double offset, out ConnectPath arm)
            {
                double side = offset + shift + (start.X - midX) * ty - (start.Y - midY) * tx;
                // With overlap checks enabled the shoulders need to separate
                // before the first road node on either side of the fork.
                double aim = Atan2(side, taper);
                // Both rails of a bidirectional single track meet on one
                // centreline. Bring them together later than a pair of
                // offset lanes so the switch has room to clear both arms.
                double angle = sharedTrack ? Sign(aim) * Min(10 * PI / 180, 1.4 * Abs(aim)) :
                    clearJunction ? Sign(aim) * Min(7 * PI / 180, Abs(aim)) : .18 * aim;
                var end = At(reach, offset, angle);
                // The last spiral ends at the junction. A longer spiral keeps
                // its other node clear of the opposite arm's sidewalk.
                if (!ConnectSolver.TryBlend(start, end, out arm, eased, clearJunction && !sharedTrack ? .4 : .26)) return false;
                arm = arm.WithVertical(VerticalCurve.Between(start.Z, end.Z, arm.Length));
                return true;
            }
            if (!Arm(a, forwardOffset, out var approach) || !Arm(b, reverseOffset, out var departure) ||
                !ConnectSolver.TrySolve(At(reach, 0), At(reach + run, 0), out var stem, true, slope * 100))
                return false;
            stem = stem.WithVertical(VerticalCurve.Between(baseZ, baseZ + lift, stem.Length));
            result = new MergeSolver { Approach = approach, Return = departure, Stem = stem,
                Grade = slope * 100, Rise = lift };
            return true;
        }
    }
}
