using System;

namespace Noodle.Mod
{
    // Lateral offsets in path coordinates. The catalogue stores each
    // carriageway in its own driver's frame, including in left-hand cities.
    internal readonly struct PreviewArrows
    {
        internal readonly bool Reverse, Both;
        internal readonly float Outward, Return, Stagger, Scale;

        internal PreviewArrows(HighwayCatalog.Entry type, bool reverse = false)
        {
            Reverse = reverse;
            Both = type != null && type.Lanes > 0 && type.Back > 0;
            Outward = Return = Stagger = 0;
            Scale = type == null ? 0 : 1;
            if (!Both) return;

            float Centre(float[] offsets) => (offsets[0] + offsets[offsets.Length - 1]) * .5f;
            bool flip = type.Reverse != reverse;
            Outward = Centre(flip ? type.BackwardOffsets : type.ForwardOffsets);
            Return = -Centre(flip ? type.ForwardOffsets : type.BackwardOffsets);
            // On shared single track the arrows would otherwise form a
            // diamond. Stagger them along the track and point them apart.
            float gap = Math.Abs(Outward - Return);
            if (gap < 3.5f) Stagger = 2.7f;
            Scale = Stagger > 0 ? .72f : Math.Min(1, gap * .18f);
        }
    }
}
