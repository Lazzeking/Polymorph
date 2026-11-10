using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

// A quern turns an item into its one grindingProps.groundStack. When mods add more results to an item,
// GrindingOverloads keeps them all, and each quern remembers which one it makes. The choice can change
// during the early part of grinding each item.
public static partial class QuernChoices
{
    public const string TreeKey = "polymorphGroundKey";

    // The quern patches are applied apart from the grid ones, so a failure here leaves the grid working.
    public const string PatchCategory = "polymorph-quern";

    // The handbook patches go apart again, so a handbook another mod changed does not cost the quern its choices.
    public const string HandbookPatchCategory = "polymorph-quern-handbook";

    private static ConditionalWeakTable<CollectibleObject, GrindingProperties[]> Extras = new();
    private static readonly ConditionalWeakTable<BlockEntityQuern, QuernState> States = new();

    // The results this item may grind into: the native one first, then the extra ones, without repeats or denied ones.
    public static List<GrindingProperties> Options(IWorldAccessor world, ItemStack? stack)
    {
        List<GrindingProperties> options = AllOptions(world, stack);
        PolymorphMod? mod = world.Api == null ? null : PolymorphMod.Of(world.Api);
        if (stack != null && mod != null)
        {
            options.RemoveAll(option => mod.IsDenied(stack.Collectible, option));

            // With quern choices turned off, the item grinds into its own result, as in vanilla.
            if (!mod.Settings.Quern && options.Count > 1)
            {
                options.RemoveRange(1, options.Count - 1);
            }
        }

        return options;
    }

    // Every result, denied or not.
    public static List<GrindingProperties> AllOptions(IWorldAccessor world, ItemStack? stack)
    {
        var options = new List<GrindingProperties>();
        if (stack == null)
        {
            return options;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        GrindingProperties? native = stack.Collectible.GetGrindingProperties(world, stack);
        if (native != null && seen.Add(Key(native)))
        {
            options.Add(native);
        }

        foreach (GrindingProperties extra in ExtrasFor(world, stack.Collectible))
        {
            if (seen.Add(Key(extra)))
            {
                options.Add(extra);
            }
        }

        return options;
    }

    // The results kept from mods that added over this item's result.
    public static GrindingProperties[] ExtrasFor(IWorldAccessor world, CollectibleObject collectible)
    {
        return Extras.GetValue(collectible, item => GrindingOverloads.Resolve(world, item).ToArray());
    }

    public static bool AnyExtras(IWorldAccessor world)
    {
        return world.Api != null && GrindingOverloads.For(world.Api).Count > 0;
    }

    // Forgets the resolved extra results, for example when the server sends the kept ones.
    public static void Reset()
    {
        Extras = new ConditionalWeakTable<CollectibleObject, GrindingProperties[]>();
    }

    public static ItemStack? Output(GrindingProperties props)
    {
        return props.GroundStack?.ResolvedItemstack;
    }

    public static string Key(GrindingProperties props)
    {
        ItemStack? stack = Output(props);
        return stack?.Collectible?.Code == null ? "" : stack.Collectible.Code + " x" + stack.StackSize;
    }

    public static string? ChoiceOf(BlockEntityQuern quern)
    {
        return States.TryGetValue(quern, out QuernState? state) ? state.Key : null;
    }

    public static void SetChoice(BlockEntityQuern quern, string? key)
    {
        States.GetOrCreateValue(quern).Key = key;
    }

    public static int ActiveIndex(List<GrindingProperties> options, string? key)
    {
        return key == null ? 0 : Math.Max(0, options.FindIndex(option => Key(option) == key));
    }

    // Past the early part of grinding the current item, its result is set.
    public static bool Locked(BlockEntityQuern quern)
    {
        return quern.inputGrindTime > quern.maxGrindingTime() * PolymorphMod.SettingsOf(quern.Api).QuernSwitchPercent / 100f;
    }

    public static void OnChoicePacket(IServerPlayer player, QuernChoicePacket packet)
    {
        BlockPos pos = packet.ToBlockPos();
        if (player.Entity?.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityQuern quern)
        {
            return;
        }

        // The server opens the quern inventory for a player only after checking that they may use it.
        if (!player.InventoryManager.HasInventory(quern.Inventory) || Locked(quern))
        {
            return;
        }

        List<GrindingProperties> options = Options(quern.Api.World, quern.InputSlot.Itemstack);
        if (!options.Any(option => Key(option) == packet.Key))
        {
            return;
        }

        SetChoice(quern, packet.Key);
        quern.MarkDirty(true);
    }

    private sealed class QuernState
    {
        public string? Key;
    }
}
