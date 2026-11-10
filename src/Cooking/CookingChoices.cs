using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

// A cooking pot cooks the first cooking recipe that matches its ingredients. When several match, each firepit
// remembers which one it cooks. The choice can change during the early part of cooking, like on the quern.
public static class CookingChoices
{
    public const string TreeKey = "polymorphCookingRecipe";

    // The cooking patches are applied apart from the others, so a failure here leaves the rest working.
    public const string PatchCategory = "polymorph-cooking";

    private static readonly ConditionalWeakTable<BlockEntityFirepit, FirepitState> States = new();

    // The firepit whose pot the game is asking about, set while it checks, cooks or describes the pot.
    [ThreadStatic] private static BlockEntityFirepit? _firepit;

    // Every recipe that fully matches these ingredients in this pot and is not denied, in the game's order.
    public static List<(CookingRecipe Recipe, int Servings)> Matches(IWorldAccessor world, BlockCookingContainer pot, ItemStack[] stacks)
    {
        var matches = new List<(CookingRecipe, int)>();
        List<CookingRecipe>? recipes = world.Api.GetCookingRecipes();
        if (recipes == null || stacks.Length == 0)
        {
            return matches;
        }

        PolymorphMod? mod = PolymorphMod.Of(world.Api);

        // A dirty pot only cooks recipes that make something other than food, as in GetMatchingCookingRecipe.
        bool dirty = pot.Attributes?["isDirtyPot"].AsBool() == true;
        foreach (CookingRecipe recipe in recipes)
        {
            if ((dirty && (recipe.CooksInto == null || recipe.IsFood)) || mod?.IsDenied(recipe, stacks) == true)
            {
                continue;
            }

            int servings = 0;
            if (recipe.Matches(stacks, ref servings) && servings > 0)
            {
                matches.Add((recipe, servings));
            }
        }

        // With cooking choices turned off, the pot cooks its first match, as in vanilla.
        if (mod != null && !mod.Settings.CookingPot && matches.Count > 1)
        {
            matches.RemoveRange(1, matches.Count - 1);
        }

        return matches;
    }

    public static List<(CookingRecipe Recipe, int Servings)> Matches(BlockEntityFirepit firepit)
    {
        if (firepit.Api == null || firepit.inputSlot.Itemstack?.Collectible is not BlockCookingContainer pot || firepit.Inventory is not ISlotProvider slots)
        {
            return new List<(CookingRecipe, int)>();
        }

        return Matches(firepit.Api.World, pot, pot.GetCookingStacks(slots, clone: false));
    }

    public static string Key(CookingRecipe recipe)
    {
        return recipe.Code ?? "";
    }

    public static string? ChoiceOf(BlockEntityFirepit firepit)
    {
        return States.TryGetValue(firepit, out FirepitState? state) ? state.Key : null;
    }

    public static void SetChoice(BlockEntityFirepit firepit, string? key)
    {
        States.GetOrCreateValue(firepit).Key = key;
    }

    public static int ActiveIndex(List<(CookingRecipe Recipe, int Servings)> matches, string? key)
    {
        return key == null ? 0 : Math.Max(0, matches.FindIndex(match => Key(match.Recipe) == key));
    }

    // Past the early part of cooking, the recipe is set.
    public static bool Locked(BlockEntityFirepit firepit)
    {
        return firepit.inputStackCookingTime > firepit.maxCookingTime() * PolymorphMod.SettingsOf(firepit.Api).CookingSwitchPercent / 100f;
    }

    // What the pot would hold after cooking this recipe, to show in the result panel: a pot of the meal, or the item it cooks into.
    public static ItemStack? Preview(IWorldAccessor world, BlockCookingContainer pot, ItemStack[] stacks, CookingRecipe recipe, int servings)
    {
        if (recipe.CooksInto != null)
        {
            ItemStack? cooked = recipe.CooksInto.ResolvedItemstack?.Clone();
            if (cooked != null)
            {
                cooked.StackSize *= servings;
            }

            return cooked;
        }

        if (world.GetBlock(pot.CodeWithVariant("type", "cooked")) is not BlockCookedContainer meal)
        {
            return null;
        }

        // The same contents DoSmelt puts in the pot: one serving of each ingredient, cooked where the recipe says so.
        ItemStack[] contents = stacks.Select(stack => stack.Clone()).ToArray();
        for (int i = 0; i < contents.Length; i++)
        {
            contents[i].StackSize /= servings;
            ItemStack? cooked = recipe.GetIngrendientFor(contents[i])?.GetMatchingStack(contents[i])?.CookedStack?.ResolvedItemstack?.Clone();
            if (cooked != null)
            {
                contents[i] = cooked;
            }
        }

        var preview = new ItemStack(meal);
        meal.SetContents(recipe.Code, servings, preview, contents);
        return preview;
    }

    internal static void Begin(IWorldAccessor world, ISlotProvider provider)
    {
        _firepit = provider is InventorySmelting { pos: not null } inventory
            ? world.BlockAccessor.GetBlockEntity(inventory.pos) as BlockEntityFirepit
            : null;
    }

    internal static void End()
    {
        _firepit = null;
    }

    // Swaps the game's first match for the firepit's chosen recipe, when that one matches too. A denied first match
    // gives way to the next allowed one, or to nothing, wherever the game asks.
    internal static void Choose(BlockCookingContainer pot, IWorldAccessor world, ItemStack[] stacks, ref CookingRecipe? result, ref int servings)
    {
        if (result == null)
        {
            return;
        }

        bool denied = PolymorphMod.Of(world.Api)?.IsDenied(result, stacks) == true;
        BlockEntityFirepit? firepit = _firepit;
        string? key = firepit == null ? null : ChoiceOf(firepit);
        if (!denied && (key == null || servings <= 0 || Key(result) == key))
        {
            return;
        }

        List<(CookingRecipe Recipe, int Servings)> matches = Matches(world, pot, stacks);
        int index = key == null ? -1 : matches.FindIndex(match => Key(match.Recipe) == key);
        if (index < 0 && denied && matches.Count > 0)
        {
            index = 0;
        }

        if (index >= 0)
        {
            result = matches[index].Recipe;
            servings = matches[index].Servings;
        }
        else if (denied)
        {
            result = null;
            servings = 0;
        }
    }

    private static readonly MethodInfo? SetupDialogMethod = AccessTools.Method(typeof(GuiDialogBlockEntityFirepit), "SetupDialog");
    private static readonly MethodInfo? SetDialogValuesMethod = AccessTools.Method(typeof(BlockEntityFirepit), "SetDialogValues");

    // The firepit window only shows a new output text when a slot changes, so a new choice redraws it the same way.
    public static void Redraw(ICoreClientAPI capi, GuiDialogBlockEntityFirepit dialog)
    {
        if (SetupDialogMethod != null)
        {
            capi.Event.EnqueueMainThreadTask(() => SetupDialogMethod.Invoke(dialog, Array.Empty<object>()), "polymorph-firepit-text");
        }
    }

    // Works the output text of every open firepit window out again and shows it, for example after the denylist changed.
    public static void RedrawOpenDialogs(ICoreClientAPI capi)
    {
        foreach (GuiDialog dialog in capi.Gui.OpenedGuis.ToList())
        {
            if (dialog is GuiDialogBlockEntityFirepit firepitDialog
                && capi.World.BlockAccessor.GetBlockEntity(firepitDialog.BlockEntityPosition) is BlockEntityFirepit firepit)
            {
                SetDialogValuesMethod?.Invoke(firepit, new object[] { firepitDialog.Attributes });
                Redraw(capi, firepitDialog);
                CookingChoiceSource.Refresh(firepit);
            }
        }
    }

    public static void OnChoicePacket(IServerPlayer player, CookingChoicePacket packet)
    {
        BlockPos pos = packet.ToBlockPos();
        if (player.Entity?.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityFirepit firepit)
        {
            return;
        }

        // The server opens the firepit inventory for a player only after checking that they may use it.
        if (!player.InventoryManager.HasInventory(firepit.Inventory) || Locked(firepit))
        {
            return;
        }

        if (!Matches(firepit).Any(match => Key(match.Recipe) == packet.Key))
        {
            return;
        }

        SetChoice(firepit, packet.Key);
        firepit.MarkDirty(true);
    }

    private sealed class FirepitState
    {
        public string? Key;
    }
}
