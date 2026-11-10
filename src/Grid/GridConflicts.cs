using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Polymorph;

public partial class PolymorphMod
{
    private static IEnumerable<string> DenyKeys(GridRecipe recipe)
    {
        AssetLocation? name = recipe.Name;
        if (name == null)
        {
            yield break;
        }

        string full = name.ToString();
        string path = name.Path;
        string output = OutputLabel(recipe);
        string? code = OutputCode(recipe);
        yield return full;
        yield return path;
        yield return full + "@" + output;
        yield return path + "@" + output;
        if (code == null)
        {
            yield break;
        }

        yield return full + "@" + code;
        yield return path + "@" + code;
    }

    private static List<ConflictGroup> ConflictGroups(ICoreServerAPI api)
    {
        var scans = new List<RecipeScan>();
        var buckets = new Dictionary<(int Count, int Quantity), List<RecipeScan>>();
        foreach (GridRecipe recipe in api.World.GridRecipes)
        {
            if (!recipe.Enabled || !TryScan(recipe, out RecipeScan? scan) || scan == null)
            {
                continue;
            }

            scans.Add(scan);
            if (!buckets.TryGetValue((scan.Count, scan.Quantity), out List<RecipeScan>? bucket))
            {
                bucket = new List<RecipeScan>();
                buckets[(scan.Count, scan.Quantity)] = bucket;
            }

            bucket.Add(scan);
        }

        var inventory = new InventoryGeneric(9, "polymorph-conflicts", api);
        var slots = new ItemSlot[9];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = inventory[i];
        }

        var groups = new List<ConflictGroup>();
        var seen = new HashSet<string>();
        var checkedGrids = new HashSet<string>(StringComparer.Ordinal);
        var candidatesByItem = new Dictionary<string, List<GridRecipe>>(StringComparer.Ordinal);
        foreach (RecipeScan probe in scans)
        {
            if (!probe.CanProbe || !TryFillGrid(probe, slots))
            {
                ClearSlots(slots);
                continue;
            }

            var gridCodes = new HashSet<string>(StringComparer.Ordinal);
            int filled = 0;
            int quantity = 0;
            foreach (ItemSlot slot in slots)
            {
                ItemStack? stack = slot.Itemstack;
                string? code = stack?.Collectible?.Code?.ToString();
                if (code == null || stack == null || stack.StackSize <= 0)
                {
                    continue;
                }

                filled++;
                quantity += stack.StackSize;
                gridCodes.Add(code);
            }

            if (filled != probe.Count || quantity != probe.Quantity || !buckets.TryGetValue((filled, quantity), out List<RecipeScan>? bucket))
            {
                ClearSlots(slots);
                continue;
            }

            var hits = new List<GridRecipe>();
            var outputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecipeScan candidate in bucket)
            {
                if (!CouldMatch(candidate, gridCodes))
                {
                    continue;
                }

                try
                {
                    if (!GridMatches(candidate.Recipe, slots, api.World, null))
                    {
                        continue;
                    }
                }
                catch (Exception)
                {
                    continue;
                }

                string? output = OutputCode(candidate.Recipe);
                if (output != null && outputs.Add(output))
                {
                    hits.Add(candidate.Recipe);
                }
            }

            // Most grids make one thing. Only real candidates get the costlier checks below, and each grid only once.
            string layout = GridLayout(slots);
            if (hits.Count < 2 || !checkedGrids.Add(layout))
            {
                ClearSlots(slots);
                continue;
            }

            // The list keeps one recipe per output, so the game's pick is protected through the entry with its output.
            GridRecipe? gamePick = GamePick(api.World, slots, candidatesByItem);
            string? pickOutput = gamePick == null ? null : OutputCode(gamePick);
            DropReachableElsewhere(hits, slots, hits.FirstOrDefault(hit => pickOutput != null && OutputCode(hit) == pickOutput), api.World, null);
            string grid = GridLabel(slots);
            ItemStack?[] cells = slots.Select(slot => slot.Itemstack?.Clone()).ToArray();
            ClearSlots(slots);
            if (hits.Count < 2)
            {
                continue;
            }

            hits.Sort((left, right) => string.Compare(RecipeKey(left), RecipeKey(right), StringComparison.Ordinal));
            if (seen.Add(string.Join("|", hits.Select(RecipeKey))))
            {
                groups.Add(new ConflictGroup { Grid = grid, Layout = layout, Recipes = hits, Cells = cells });
            }
        }

        groups.Sort((left, right) => string.Compare(left.Grid, right.Grid, StringComparison.Ordinal));
        return groups;
    }

    private static bool TryScan(GridRecipe recipe, out RecipeScan? scan)
    {
        scan = null;
        var resolved = recipe.ResolvedIngredients;
        if (resolved == null || resolved.Length == 0)
        {
            return false;
        }

        var codes = new List<string>();
        int count = 0;
        int quantity = 0;
        bool canProbe = recipe.Width > 0;
        for (int i = 0; i < resolved.Length; i++)
        {
            CraftingRecipeIngredient? ingredient = resolved[i];
            if (ingredient == null)
            {
                continue;
            }

            count++;
            quantity += ingredient.Quantity > 0 ? ingredient.Quantity : 1;
            ItemStack? stack = ingredient.ResolvedItemStack;
            string? code = stack?.Collectible?.Code?.ToString();
            if (code == null)
            {
                canProbe = false;
            }
            else
            {
                codes.Add(code);
            }
        }

        if (count == 0)
        {
            return false;
        }

        scan = new RecipeScan
        {
            Recipe = recipe,
            Codes = codes,
            Count = count,
            Quantity = quantity,
            CanProbe = canProbe
        };
        return true;
    }

    private static bool TryFillGrid(RecipeScan probe, ItemSlot[] slots)
    {
        ClearSlots(slots);
        var resolved = probe.Recipe.ResolvedIngredients;
        if (resolved == null)
        {
            return false;
        }

        int placed = 0;
        for (int i = 0; i < resolved.Length; i++)
        {
            CraftingRecipeIngredient? ingredient = resolved[i];
            ItemStack? stack = ingredient?.ResolvedItemStack;
            if (ingredient == null || stack == null)
            {
                continue;
            }

            int slot = (i / probe.Recipe.Width) * 3 + (i % probe.Recipe.Width);
            if (slot < 0 || slot >= slots.Length || slots[slot].Itemstack != null)
            {
                return false;
            }

            ItemStack clone = stack.Clone();
            clone.StackSize = ingredient.Quantity > 0 ? ingredient.Quantity : 1;
            slots[slot].Itemstack = clone;
            placed++;
        }

        return placed == probe.Count;
    }

    private static void ClearSlots(ItemSlot[] slots)
    {
        foreach (ItemSlot slot in slots)
        {
            slot.Itemstack = null;
        }
    }

    private static bool CouldMatch(RecipeScan recipe, HashSet<string> gridCodes)
    {
        foreach (string code in recipe.Codes)
        {
            if (!gridCodes.Contains(code))
            {
                return false;
            }
        }

        return true;
    }

    private static string? OutputCode(GridRecipe recipe)
    {
        return recipe.Output?.ResolvedItemStack?.Collectible?.Code?.ToString()
            ?? recipe.Output?.Code?.ToString();
    }

    private static string GridLabel(ItemSlot[] slots)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (ItemSlot slot in slots)
        {
            ItemStack? stack = slot.Itemstack;
            string? code = stack?.Collectible?.Code?.ToString();
            if (code == null || stack == null || stack.StackSize <= 0)
            {
                continue;
            }

            counts[code] = counts.GetValueOrDefault(code) + stack.StackSize;
        }

        return string.Join(" + ", counts.OrderBy(pair => pair.Key).Select(pair => pair.Key + " x" + pair.Value));
    }

    private static string GridLayout(ItemSlot[] slots)
    {
        var lines = new string[3];
        for (int row = 0; row < 3; row++)
        {
            var cells = new string[3];
            for (int column = 0; column < 3; column++)
            {
                ItemStack? stack = slots[row * 3 + column].Itemstack;
                string? code = stack?.Collectible?.Code?.ToString();
                cells[column] = code == null || stack == null || stack.StackSize <= 0
                    ? "[ ]"
                    : "[" + code + " x" + stack.StackSize + "]";
            }

            lines[row] = "  " + string.Join(" ", cells);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private string GridReport(List<ConflictGroup> groups)
    {
        string[] header =
        {
            "Each entry is one filled crafting grid that can make more than one item.",
            "Copy a deny line into ModConfig/" + ConfigFile + ", inside Deny. Do not copy the entry number.",
            "The quoted text stops that one result. The same items then make the other result.",
            "A denied result never crafts, even when it is the only match.",
            "Run /polymorph syntax to check the file without changing it. Run /polymorph reload to apply the valid lines.",
            "",
            "Example:",
            "{",
            "  \"Deny\": [",
            "    \"doublerecipetest:recipes/grid/double.json@game:ingot-gold x1\",",
            "    \"quern:game:flint@game:ingot-gold x1\",",
            "    \"cooking:stick-gold\",",
            "    \"barrel:drygrass-gold\"",
            "  ]",
            "}"
        };
        return ConflictReportWriter.Write(header, "No conflicting grid recipes.", "This grid can make:",
            groups.Select(group => new ReportGroup("", group.Layout,
                group.Recipes.Select(recipe => new ReportResult(OutputLabel(recipe), DenyId(recipe), IsDenied(recipe))))));
    }

    private static string DenyId(GridRecipe recipe)
    {
        return RecipeLabel(recipe) + "@" + OutputLabel(recipe);
    }

    private sealed class RecipeScan
    {
        public GridRecipe Recipe = null!;
        public List<string> Codes = new();
        public int Count;
        public int Quantity;
        public bool CanProbe;
    }

    private sealed class ConflictGroup
    {
        public string Grid = "";
        public string Layout = "";
        public List<GridRecipe> Recipes = new();

        // The 3x3 grid this group was found with, row by row, empty cells as null.
        public ItemStack?[] Cells = Array.Empty<ItemStack?>();
    }

    private static string RecipeLabel(GridRecipe recipe)
    {
        return recipe.Name?.ToString() ?? "(no name)";
    }

    private static string OutputLabel(GridRecipe recipe)
    {
        ItemStack? stack = recipe.Output?.ResolvedItemStack;
        if (stack?.Collectible?.Code != null)
        {
            return stack.Collectible.Code + " x" + stack.StackSize;
        }

        return recipe.Output?.Code?.ToString() ?? "(no output)";
    }
}
