using System;
using System.Collections;
using System.Collections.Generic;

namespace Noodle.Mod
{
    // Work on the copy supplied by Road Builder. Section order includes
    // shoulders, medians, sidewalks and other non-driving sections.
    internal static class RoadBuilderLayout
    {
        // Deleted designs can still be present as discarded prefabs.
        internal static bool Discarded(object prefab) =>
            prefab?.GetType().GetProperty("Deleted")?.GetValue(prefab) is true;

        internal static bool Resize(IList sections, Func<object, bool> driving, int current, int back, int target,
            bool addReturn = false)
        {
            if (target < 1 || target == current && !addReturn || sections.Count == 0) return false;
            var type = sections[0].GetType();
            var invert = type.GetProperty("Invert");
            var group = type.GetProperty("GroupPrefabName");
            var forward = new List<int>();
            var reverse = new List<int>();
            for (int i = 0; i < sections.Count; i++)
                // A CarGroupPrefab is one driving lane, including when
                // its section has alternative public transport pieces.
                if (group?.GetValue(sections[i]) as string == "RoadBuilder.LaneGroups.CarGroupPrefab" ||
                    driving(sections[i]))
                    ((bool)invert.GetValue(sections[i]) ? reverse : forward).Add(i);

            // Catalog.Facing orients the resulting prefab on placement.
            // Either side of a symmetric road gives the same lane counts.
            int originalBack = addReturn ? 0 : back;
            var side = forward.Count == current && reverse.Count == originalBack ? forward :
                reverse.Count == current && forward.Count == originalBack ? reverse : null;
            if (side == null || side.Count == 0) return false;
            object Copy(int index)
            {
                var copy = Activator.CreateInstance(type);
                foreach (var property in type.GetProperties())
                {
                    if (!property.CanRead || !property.CanWrite) continue;
                    object value = property.GetValue(sections[index]);
                    if (value is Dictionary<string, string> options)
                        value = new Dictionary<string, string>(options);
                    property.SetValue(copy, value);
                }
                return copy;
            }
            // Merge of opposing one-way roads. Mirror only the driving
            // lanes and leave both original shoulders in place.
            if (addReturn)
            {
                bool inverted = side == reverse;
                int insert = inverted ? side[current - 1] + 1 : side[0];
                if (!inverted) side.Reverse();
                var returning = new object[back];
                for (int i = 0; i < back; i++)
                {
                    var copy = Copy(side[Math.Min(i, current - 1)]);
                    invert.SetValue(copy, !inverted);
                    returning[inverted ? back - 1 - i : i] = copy;
                }
                for (int i = 0; i < back; i++) sections.Insert(insert + i, returning[i]);
                return true;
            }
            // Change lanes nearest the median, leaving the outer lane
            // (which may have a transport option) against its shoulder.
            var opposite = side == forward ? reverse : forward;
            if (opposite.Count > 0 && side[0] < opposite[0]) side.Reverse();
            if (target < current)
            {
                var removed = side.GetRange(0, current - target);
                removed.Sort();
                for (int i = removed.Count - 1; i >= 0; i--) sections.RemoveAt(removed[i]);
                return true;
            }
            for (int i = current; i < target; i++)
                sections.Insert(side[0] + 1, Copy(side[0]));
            return true;
        }
    }
}
