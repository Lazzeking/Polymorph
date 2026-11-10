using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace Polymorph;

internal static class Stacks
{
    // One of the item or block, for a slot or a probe.
    public static ItemStack Of(CollectibleObject collectible)
    {
        return collectible is Block block ? new ItemStack(block) : new ItemStack((Item)collectible);
    }

    // One real item for a wildcard code such as game:flour-*, to try a recipe with. The first loaded item that matches
    // is used, and remembered in cache by code; null when none does. Each call gets its own copy.
    public static ItemStack? ForWildcard(IWorldAccessor world, AssetLocation code, Dictionary<string, ItemStack?> cache)
    {
        string key = code.ToString();
        if (!cache.TryGetValue(key, out ItemStack? item))
        {
            CollectibleObject? match = world.Collectibles.FirstOrDefault(collectible => collectible?.Code != null && collectible.WildCardMatch(code));
            item = match == null ? null : Of(match);
            cache[key] = item;
        }

        return item?.Clone();
    }
}
