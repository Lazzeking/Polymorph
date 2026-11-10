using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

// Cooking recipes that can cook the same pot, for /polymorph conflicts. A recipe takes a range of ingredients,
// so this tries a few real pots per recipe: its required ingredients at their minimum, one serving each, with
// the first valid item and then each other one in turn. It can miss conflicts between rarer combinations.
public static class CookingConflicts
{
    public const string DenyPrefix = "cooking:";

    private const int PotSlots = 4;
    private const int ItemsTriedPerIngredient = 6;

    // cooking:<recipe> denies the recipe in every pot.
    public static string DenyId(CookingRecipe recipe)
    {
        return DenyPrefix + CookingChoices.Key(recipe);
    }

    // cooking:<recipe>@<item>+<item> denies it only for a pot holding exactly those items, however many of each.
    // One recipe such as soup takes many ingredients, so this denies it for one combination and leaves the others.
    public static string DenyId(CookingRecipe recipe, ItemStack[] stacks)
    {
        return DenyId(recipe) + "@" + Ingredients(stacks);
    }

    // The different items in a pot, sorted, so the order they were put in never matters.
    public static string Ingredients(IEnumerable<ItemStack> stacks)
    {
        return string.Join("+", stacks
            .Where(stack => stack?.Collectible?.Code != null)
            .Select(stack => stack.Collectible.Code.ToString())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase));
    }

    // A whole-recipe line needs a loaded recipe; a combination line also needs every item it names to exist.
    public static bool IsKnown(ICoreServerAPI api, string entry)
    {
        return IsKnown(api, entry, RecipeCodes(api));
    }

    // With the recipe codes gathered once, for checking a whole denylist.
    public static bool IsKnown(ICoreServerAPI api, string entry, HashSet<string> recipeCodes)
    {
        string body = entry.Substring(DenyPrefix.Length);
        int at = body.IndexOf('@');
        string code = at < 0 ? body : body.Substring(0, at);
        if (!recipeCodes.Contains(code))
        {
            return false;
        }

        if (at < 0)
        {
            return true;
        }

        string[] items = body.Substring(at + 1).Split('+', StringSplitOptions.RemoveEmptyEntries);
        return items.Length > 0 && items.All(item =>
        {
            var location = new AssetLocation(item);
            return api.World.GetItem(location) != null || api.World.GetBlock(location) != null;
        });
    }

    // Every loaded cooking recipe's code, compared ignoring case as denylist lines are.
    public static HashSet<string> RecipeCodes(ICoreServerAPI api)
    {
        return new HashSet<string>(api.GetCookingRecipes()?.Select(CookingChoices.Key) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
    }

    // Each pot found, as a label and as the stacks it holds, with the recipes that can cook it.
    public static List<(string Pot, ItemStack[] Stacks, List<CookingRecipe> Recipes)> Groups(ICoreServerAPI api)
    {
        var groups = new List<(string, ItemStack[], List<CookingRecipe>)>();
        List<CookingRecipe> recipes = api.GetCookingRecipes()?.Where(recipe => recipe.Enabled && recipe.Ingredients != null).ToList() ?? new List<CookingRecipe>();
        var wildcards = new Dictionary<string, ItemStack?>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (CookingRecipe recipe in recipes)
        {
            foreach (ItemStack[] pot in Pots(api.World, recipe, wildcards))
            {
                List<CookingRecipe> hits = recipes.Where(other => Cooks(other, pot)).ToList();
                if (hits.Select(CookingChoices.Key).Distinct().Count() < 2)
                {
                    continue;
                }

                hits.Sort((left, right) => string.Compare(CookingChoices.Key(left), CookingChoices.Key(right), StringComparison.Ordinal));
                if (seen.Add(string.Join("|", hits.Select(CookingChoices.Key))))
                {
                    groups.Add((PotLabel(pot), pot, hits));
                }
            }
        }

        groups.Sort((left, right) => string.Compare(left.Item1, right.Item1, StringComparison.Ordinal));
        return groups;
    }

    public static string Report(List<(string Pot, ItemStack[] Stacks, List<CookingRecipe> Recipes)> groups, System.Func<CookingRecipe, ItemStack[], bool> isDenied)
    {
        string[] header =
        {
            "Cooking",
            "",
            "Each entry is one pot of ingredients that more than one cooking recipe can cook.",
            "The deny lines go in the same Deny list. Each one denies that recipe only for a pot of those ingredients; cooking:<recipe> without the @ part denies it in every pot.",
            "Only a few ingredient combinations per recipe are tried, so a conflict between rarer combinations can be missing."
        };
        return ConflictReportWriter.Write(header, "No pot can cook more than one recipe.", "This pot can cook:",
            groups.Select(group => new ReportGroup(group.Pot, null,
                group.Recipes.Select(recipe => new ReportResult(CookingChoices.Key(recipe) + " (" + OutputLabel(recipe) + ")",
                    DenyId(recipe, group.Stacks), isDenied(recipe, group.Stacks))))));
    }

    private static bool Cooks(CookingRecipe recipe, ItemStack[] pot)
    {
        try
        {
            int servings = 0;
            return recipe.Matches(pot, ref servings) && servings > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static IEnumerable<ItemStack[]> Pots(IWorldAccessor world, CookingRecipe recipe, Dictionary<string, ItemStack?> wildcards)
    {
        List<CookingRecipeIngredient> required = recipe.Ingredients!.Where(ingredient => ingredient.MinQuantity > 0).ToList();
        if (required.Count == 0)
        {
            required = recipe.Ingredients!.Take(1).ToList();
        }

        int[] counts = required.Select(ingredient => Math.Max(1, ingredient.MinQuantity)).ToArray();
        if (counts.Sum() > PotSlots)
        {
            yield break;
        }

        List<ItemStack>[] items = required.Select(ingredient => Servings(world, ingredient, wildcards)).ToArray();
        if (items.Any(options => options.Count == 0))
        {
            yield break;
        }

        int[] picks = new int[required.Count];
        yield return Pot(items, picks, counts);
        for (int changed = 0; changed < required.Count; changed++)
        {
            for (int pick = 1; pick < items[changed].Count; pick++)
            {
                picks[changed] = pick;
                yield return Pot(items, picks, counts);
            }

            picks[changed] = 0;
        }
    }

    private static ItemStack[] Pot(List<ItemStack>[] items, int[] picks, int[] counts)
    {
        var pot = new List<ItemStack>();
        for (int i = 0; i < items.Length; i++)
        {
            for (int copy = 0; copy < counts[i]; copy++)
            {
                pot.Add(items[i][picks[i]].Clone());
            }
        }

        return pot.ToArray();
    }

    // One serving of each item this ingredient takes, as many as it is worth trying.
    private static List<ItemStack> Servings(IWorldAccessor world, CookingRecipeIngredient ingredient, Dictionary<string, ItemStack?> wildcards)
    {
        var servings = new List<ItemStack>();
        foreach (CookingRecipeStack valid in ingredient.ValidStacks ?? Array.Empty<CookingRecipeStack>())
        {
            ItemStack? item = valid.Code.Path.Contains('*') ? Stacks.ForWildcard(world, valid.Code, wildcards) : valid.ResolvedItemstack?.Clone();
            if (item == null)
            {
                continue;
            }

            // The amount Matches counts as one serving: the valid stack's size, in litres for a liquid.
            WaterTightContainableProps? liquid = BlockLiquidContainerBase.GetContainableProps(item);
            item.StackSize = liquid == null
                ? Math.Max(1, valid.StackSize)
                : (int)Math.Round(Math.Max(1, valid.StackSize) * liquid.ItemsPerLitre * ingredient.PortionSizeLitres);
            servings.Add(item);
            if (servings.Count >= ItemsTriedPerIngredient)
            {
                break;
            }
        }

        return servings;
    }

    private static string PotLabel(ItemStack[] pot)
    {
        return string.Join(" + ", pot
            .GroupBy(stack => stack.Collectible.Code.ToString())
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Key + " x" + group.Sum(stack => stack.StackSize)));
    }

    private static string OutputLabel(CookingRecipe recipe)
    {
        ItemStack? output = recipe.CooksInto?.ResolvedItemstack;
        return output?.Collectible?.Code == null ? "meal" : "cooks into " + output.Collectible.Code + " x" + output.StackSize;
    }
}
