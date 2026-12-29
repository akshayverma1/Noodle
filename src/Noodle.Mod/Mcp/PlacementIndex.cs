using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace Noodle.Mod
{
    // One-to-one preview readback. A section or prop can match only once,
    // even if the game has allowed two placements in the same spot.
    internal sealed class PlacementIndex
    {
        private readonly Dictionary<int2, List<Entity>> cells = new Dictionary<int2, List<Entity>>();
        private static int2 Key(float2 position) => (int2)math.floor(position / 4);

        internal void Add(float2 position, Entity entity)
        {
            var key = Key(position);
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Entity>();
            list.Add(entity);
        }

        internal Entity Take(float2 position, Predicate<Entity> matches)
        {
            var key = Key(position);
            for (int x = -1; x <= 1; ++x)
            for (int z = -1; z <= 1; ++z)
            {
                if (!cells.TryGetValue(key + new int2(x, z), out var list)) continue;
                int index = list.FindIndex(matches);
                if (index < 0) continue;
                var entity = list[index];
                list.RemoveAt(index);
                return entity;
            }
            return Entity.Null;
        }
    }
}
