using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

// Barrel recipes that match the same contents, for /polymorph conflicts. Each recipe's ingredients are put in a test
// barrel the way a real one holds them, items in the input slot and liquids in the liquid slot, and every recipe is
// tried on them. A wildcard or tag ingredient is tried with one real item, so a conflict between rarer items can be missing.
public static class BarrelConflicts
{
    public const string DenyPrefix = "barrel:";

    public static string DenyId(BarrelRecipe recipe)
    {
        return DenyPrefix + BarrelChoices.Key(recipe);
    }

    public static bool IsKnown(ICoreServerAPI api, string entry)
    {
        return DenyIds(api).Contains(entry);
    }

    // The deny line of every loaded barrel recipe, compared ignoring case as denylist lines are.
    public static HashSet<string> DenyIds(ICoreServerAPI api)
    {
        return new HashSet<string>(api.GetBarrelRecipes()?.Select(DenyId) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
    }

    // Each barrel content found, as a label and as its two slots (items, liquid), with the recipes it fits.
    public static List<(string Contents, ItemStack?[] Slots, List<BarrelRecipe> Recipes)> Groups(ICoreServerAPI api)
    {
        var groups = new List<(string, ItemStack?[], List<BarrelRecipe>)>();
        List<BarrelRecipe> recipes = api.GetBarrelRecipes()?.Where(recipe => recipe.Enabled && recipe.Ingredients != null).ToList() ?? new List<BarrelRecipe>();
        var inventory = new InventoryGeneric(2, "polymorph-barrel-probe", api);
        ItemSlot[] slots = { inventory[0], inventory[1] };
        var wildcards = new Dictionary<string, ItemStack?>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (BarrelRecipe recipe in recipes)
        {
            if (!Fill(api.World, recipe, slots, wildcards))
            {
                continue;
            }

            List<BarrelRecipe> hits = recipes.Where(other => Fits(other, slots)).ToList();
            if (hits.Select(BarrelChoices.Key).Distinct().Count() >= 2)
            {
                hits.Sort((left, right) => string.Compare(BarrelChoices.Key(left), BarrelChoices.Key(right), StringComparison.Ordinal));
                if (seen.Add(string.Join("|", hits.Select(BarrelChoices.Key))))
                {
                    groups.Add((Label(slots), new[] { slots[0].Itemstack?.Clone(), slots[1].Itemstack?.Clone() }, hits));
                }
            }
        }

        slots[0].Itemstack = null;
        slots[1].Itemstack = null;
        groups.Sort((left, right) => string.Compare(left.Item1, right.Item1, StringComparison.Ordinal));
        return groups;
    }

    public static string Report(List<(string Contents, ItemStack?[] Slots, List<BarrelRecipe> Recipes)> groups, System.Func<BarrelRecipe, bool> isDenied)
    {
        string[] header =
        {
            "Barrel",
            "",
            "Each entry is one barrel of contents that more than one barrel recipe can make something from.",
            "The deny lines go in the same Deny list. A denied recipe never makes anything and does not show in the choices.",
            "Wildcard and tag ingredients are tried with one item each, so a conflict between rarer items can be missing."
        };
        return ConflictReportWriter.Write(header, "No barrel contents fit more than one recipe.", "These contents can make:",
            groups.Select(group => new ReportGroup(group.Contents, null,
                group.Recipes.Select(recipe => new ReportResult(ResultLabel(recipe), DenyId(recipe), isDenied(recipe))))));
    }

    // The recipe, what it makes, and when.
    private static string ResultLabel(BarrelRecipe recipe)
    {
        ItemStack? output = recipe.RecipeOutput.ResolvedItemStack;
        return BarrelChoices.Key(recipe) + " (" + (output?.Collectible?.Code?.ToString() ?? "?") + ", "
            + (recipe.SealHours > 0 ? recipe.SealHours + " hours sealed" : "instant") + ")";
    }

    private static bool Fits(BarrelRecipe recipe, ItemSlot[] slots)
    {
        try
        {
            return recipe.Matches(slots, out _);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Puts one batch of the recipe's ingredients in the test barrel. False when they cannot all be placed.
    private static bool Fill(IWorldAccessor world, BarrelRecipe recipe, ItemSlot[] slots, Dictionary<string, ItemStack?> wildcards)
    {
        slots[0].Itemstack = null;
        slots[1].Itemstack = null;
        foreach (BarrelRecipeIngredient ingredient in recipe.Ingredients!)
        {
            ItemStack? stack = ingredient.Code != null && ingredient.Code.Path.Contains('*')
                ? Stacks.ForWildcard(world, ingredient.Code, wildcards)
                : ingredient.ResolvedItemStack?.Clone();
            if (stack == null)
            {
                return false;
            }

            WaterTightContainableProps? liquid = BlockLiquidContainerBase.GetContainableProps(stack);
            stack.StackSize = liquid != null && ingredient.Litres > 0
                ? Math.Max(1, (int)Math.Round(ingredient.Litres * liquid.ItemsPerLitre))
                : Math.Max(1, ingredient.Quantity);
            ItemSlot slot = liquid != null ? slots[1] : slots[0];
            if (slot.Itemstack != null)
            {
                return false;
            }

            slot.Itemstack = stack;
        }

        return true;
    }

    private static string Label(ItemSlot[] slots)
    {
        return string.Join(" + ", slots
            .Where(slot => slot.Itemstack != null)
            .Select(slot => slot.Itemstack!.Collectible.Code + " x" + slot.Itemstack.StackSize));
    }
}
