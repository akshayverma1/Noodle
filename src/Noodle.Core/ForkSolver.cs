using static System.Math;

namespace Noodle.Core
{
    public static class ForkSolver
    {
        // Positive offset is to the driver's right.
        public static LanePose Offset(LanePose p, double offset, double turn = 0, bool straight = false)
        {
            double scale = Max(.2, 1 - offset * p.Curvature);
            return new LanePose(p.X - p.Ty * offset, p.Y + p.Tx * offset, p.Z,
                p.Tx * Cos(turn) - p.Ty * Sin(turn), p.Ty * Cos(turn) + p.Tx * Sin(turn),
                straight ? 0 : p.Curvature / scale, straight ? 0 : p.CurvatureRate / (scale * scale * scale));
        }
    }
}
