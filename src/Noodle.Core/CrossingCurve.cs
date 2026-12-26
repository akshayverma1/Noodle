using static System.Math;

namespace Noodle.Core
{
    /// <summary>
    /// Conservative vertical separation between two cubic road centrelines.
    /// A pair can meet more than once, even when they share a junction.
    /// </summary>
    public readonly struct CrossingCurve
    {
        private readonly NativePoint a, b, c, d, low, high;
        private readonly double span;

        public CrossingCurve(NativePoint a, NativePoint b, NativePoint c, NativePoint d)
        {
            this.a = a;
            this.b = b;
            this.c = c;
            this.d = d;
            low = new NativePoint(Min(Min(a.X, b.X), Min(c.X, d.X)),
                Min(Min(a.Y, b.Y), Min(c.Y, d.Y)), Min(Min(a.Z, b.Z), Min(c.Z, d.Z)));
            high = new NativePoint(Max(Max(a.X, b.X), Max(c.X, d.X)),
                Max(Max(a.Y, b.Y), Max(c.Y, d.Y)), Max(Max(a.Z, b.Z), Max(c.Z, d.Z)));
            span = Max(high.X - low.X, high.Y - low.Y);
        }

        private static NativePoint Mid(NativePoint x, NativePoint y) =>
            new NativePoint((x.X + y.X) * .5, (x.Y + y.Y) * .5, (x.Z + y.Z) * .5);

        private void Split(out CrossingCurve left, out CrossingCurve right)
        {
            var ab = Mid(a, b);
            var bc = Mid(b, c);
            var cd = Mid(c, d);
            var abc = Mid(ab, bc);
            var bcd = Mid(bc, cd);
            var m = Mid(abc, bcd);
            left = new CrossingCurve(a, ab, abc, m);
            right = new CrossingCurve(m, bcd, cd, d);
        }

        // Exempt only the actual point of attachment, never the whole parent.
        private bool At(NativePoint point) => low.X >= point.X - .2 && high.X <= point.X + .2 &&
            low.Y >= point.Y - .2 && high.Y <= point.Y + .2;

        public double Separation(in CrossingCurve other, bool sharedStart = false, bool sharedEnd = false)
        {
            // Refuse unverified geometry before subdividing a malformed
            // curve. Comparisons with NaN would defeat every pruning test.
            if (!Finite || !other.Finite) return 0;
            double minimum = double.PositiveInfinity;
            Check(this, other, sharedStart, sharedEnd, false, 0, ref minimum);
            return minimum;
        }

        // This curve must pass below the other. A reversed or at-grade
        // contact gives zero. Disjoint curves still give positive infinity.
        internal double Below(in CrossingCurve other)
        {
            if (!Finite || !other.Finite) return 0;
            double minimum = double.PositiveInfinity;
            Check(this, other, false, false, true, 0, ref minimum);
            return minimum;
        }

        private bool Finite => span >= 0 && span < double.PositiveInfinity &&
            low.Z > double.NegativeInfinity && high.Z < double.PositiveInfinity;

        private void Check(in CrossingCurve x, in CrossingCurve y, bool start, bool end, bool below, int depth,
            ref double minimum)
        {
            // Control boxes contain each entire subcurve. Prune only when
            // no closer crossing is possible. This also catches tangencies.
            if (minimum <= 0 || x.high.X < y.low.X || x.low.X > y.high.X ||
                x.high.Y < y.low.Y || x.low.Y > y.high.Y) return;
            double gap = below ? Max(0, y.low.Z - x.high.Z) : Max(0, Max(x.low.Z - y.high.Z, y.low.Z - x.high.Z));
            if (gap >= minimum || start && x.At(a) || end && x.At(d)) return;
            if (Max(x.span, y.span) <= .003 || depth == 48)
            {
                minimum = gap;
                return;
            }
            if (x.span > y.span)
            {
                x.Split(out var l, out var r);
                Check(l, y, start, end, below, depth + 1, ref minimum);
                Check(r, y, start, end, below, depth + 1, ref minimum);
            }
            else
            {
                y.Split(out var l, out var r);
                Check(x, l, start, end, below, depth + 1, ref minimum);
                Check(x, r, start, end, below, depth + 1, ref minimum);
            }
        }
    }
}
