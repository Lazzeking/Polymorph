using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.Common;

namespace Polymorph;

public partial class PolymorphMod
{
    private readonly Dictionary<(string Player, string Arrangement), string> _choices = new();
    private List<GridRecipe> _matches = new();
    private string _arrangement = "";
    private string _activeKey = "";

    internal bool HasGridAlternatives => _matches.Count > 1;

    // The crafting grid's button asks this mod system through it.
    internal GridChoiceSource GridChoices => _gridChoices ??= new GridChoiceSource(this);

    private GridChoiceSource? _gridChoices;

    // Runs after the game's search has set its match, if any.
    public static void Resolve(InventoryCraftingGrid grid)
    {
        PolymorphMod? mod = PolymorphMod.Of(grid.Api);
        if (mod == null)
        {
            return;
        }

        ItemSlot[] slots = CraftingGridAccess.Slots(grid);
        int gridSize = CraftingGridAccess.GridSize(grid);
        IPlayer? player = ((InventoryBasePlayer)grid).Player;
        if (player == null)
        {
            string? uid = CraftingGridAccess.PlayerUid(grid);
            if (!string.IsNullOrEmpty(uid))
            {
                player = grid.Api.World.PlayerByUid(uid);
            }
        }

        // Another picker owns the grid, or none does: the grid stays exactly as the game (or that picker) left it.
        if (!GridPicker.OwnsGrid(grid.Api))
        {
            mod.SetCurrent(player, slots, new List<GridRecipe>(), "");
            return;
        }

        // When the game's search finds nothing, nothing crafts: another mod may hide recipes there on purpose.
        GridRecipe? found = grid.MatchingRecipe;
        List<GridRecipe> matches = found == null ? new List<GridRecipe>() : FindMatches(mod, grid, slots, gridSize, player);

        // A recipe only the game's search knows, for example one another mod adds there, stays the first choice.
        if (found != null && !mod.IsDenied(found) && !matches.Contains(found))
        {
            matches.Insert(0, found);
        }

        DropReachableElsewhere(matches, slots, found, grid.Api.World, player);

        // With grid choices turned off, the grid crafts its first match, as in vanilla.
        if (!mod.Settings.CraftingGrid && matches.Count > 1)
        {
            matches.RemoveRange(1, matches.Count - 1);
        }

        if (matches.Count == 0)
        {
            if (found != null)
            {
                grid.MatchingRecipe = null;
                CraftingGridAccess.OutputSlot(grid).Itemstack = null;
                grid.DirtySlots.Add(CraftingGridAccess.GridSizeSquared(grid));
            }

            mod.SetCurrent(player, slots, matches, "");
            return;
        }

        string arrangement = ArrangementKey(slots);
        string? saved = player == null ? null : mod.ChoiceFor(player.PlayerUID, arrangement);
        GridRecipe chosen = found != null && matches.Contains(found) ? found : matches[0];
        if (saved != null)
        {
            GridRecipe? remembered = matches.Find(recipe => RecipeKey(recipe) == saved);
            if (remembered != null)
            {
                chosen = remembered;
            }
        }

        if (chosen != found)
        {
            CraftingGridAccess.FoundMatch(grid, chosen);
        }

        mod.SetCurrent(player, slots, matches, RecipeKey(chosen));
    }

    internal void ToggleGridChoices(ChoiceAnchor anchor)
    {
        List<GridRecipe> matches = _matches;
        int active = matches.FindIndex(recipe => RecipeKey(recipe) == _activeKey);
        ItemStack?[] outputs = matches.Select(recipe => recipe.Output?.ResolvedItemStack).ToArray();
        ToggleChoiceDialog(anchor, new ChoicePanel(outputs, active, index => SelectChoice(RecipeKey(matches[index]))), this);
    }

    public void SelectChoice(string recipeKey)
    {
        IPlayer? player = _clientApi?.World.Player;
        if (player == null || _matches.Count < 2 || _arrangement.Length == 0 || recipeKey == _activeKey)
        {
            return;
        }

        _choices[(player.PlayerUID, _arrangement)] = recipeKey;
        _clientChannel?.SendPacket(new SelectRecipePacket { Arrangement = _arrangement, RecipeKey = recipeKey });
        Rerun(player);
    }

    private void OnRecipeSelected(IServerPlayer fromPlayer, SelectRecipePacket packet)
    {
        if (string.IsNullOrEmpty(packet.Arrangement) || string.IsNullOrEmpty(packet.RecipeKey) || _serverApi == null || !GridPicker.OwnsGrid(_serverApi))
        {
            return;
        }

        _choices[(fromPlayer.PlayerUID, packet.Arrangement)] = packet.RecipeKey;
        Rerun(fromPlayer);
    }

    // While both pickers are installed and nobody picked one, both are off, so an admin joining is told how to pick.
    private void TellGridPickerChoice(IServerPlayer player)
    {
        if (_serverApi != null && player.HasPrivilege(Privilege.controlserver) && GridPicker.NeedsChoice(_serverApi))
        {
            player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get("polymorph:grid-picker-choose"), EnumChatType.Notification);
        }
    }

    private void SetCurrent(IPlayer? player, ItemSlot[] slots, List<GridRecipe> matches, string activeKey)
    {
        // Not done on purpose: remembering the recipe shown here. Only a choice the player clicks is remembered, and it is
        // kept while its recipe does not match, for example when a slot holds too few items for it, so it comes back once
        // it matches again. Remembering what was shown would let a passing state (items still being placed, or the client
        // seeing slot updates one at a time) replace that choice, and the client and server could end up on different
        // recipes. Without a click both sides show the game's own pick for these slots.
        if (GridIsClient(player))
        {
            string arrangement = ArrangementKey(slots);
            bool changed = _arrangement != arrangement || _activeKey != activeKey || !SameMatches(_matches, matches);
            _arrangement = arrangement;
            _matches = matches;
            _activeKey = activeKey;
            if (changed)
            {
                CloseChoicesFor(this);
            }
        }
    }

    private bool GridIsClient(IPlayer? player)
    {
        return _clientApi != null && player is IClientPlayer;
    }

    private string? ChoiceFor(string playerUid, string arrangement)
    {
        return _choices.TryGetValue((playerUid, arrangement), out string? key) ? key : null;
    }

    private static bool SameMatches(List<GridRecipe> current, List<GridRecipe> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (int i = 0; i < current.Count; i++)
        {
            if (RecipeKey(current[i]) != RecipeKey(next[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void Rerun(IPlayer player)
    {
        string? inventoryName = player.InventoryManager.GetInventoryName("craftinggrid");
        if (inventoryName == null)
        {
            return;
        }

        if (player.InventoryManager.GetInventory(inventoryName) is not InventoryCraftingGrid grid)
        {
            return;
        }

        CraftingGridAccess.FindMatchingRecipe(grid);
    }

    // Position can decide the result on purpose: a slanted roofing piece makes a different part in each spot of the
    // grid, and a 1x1 recipe turns it back into stone in any spot the others leave free. A result that the same items
    // reach in another arrangement, where none of the competing recipes match, is already reachable in vanilla, so it
    // is not a real conflict and is left out. The recipe the game itself picks here is always kept, so Polymorph never
    // changes what vanilla makes.
    private static void DropReachableElsewhere(List<GridRecipe> recipes, ItemSlot[] grid, GridRecipe? gamePick, IWorldAccessor world, IPlayer? player)
    {
        if (recipes.Count < 2)
        {
            return;
        }

        ItemStack[] items = grid.Where(slot => slot.Itemstack != null && slot.Itemstack.StackSize > 0).Select(slot => slot.Itemstack!).ToArray();
        List<GridRecipe> reachable = recipes
            .Where(recipe => recipe != gamePick && ReachableElsewhere(recipe, items, recipes.Where(other => other != recipe).ToList(), world, player))
            .ToList();
        recipes.RemoveAll(reachable.Contains);
    }

    // What the game's own grid search would make from these slots: candidates from its ingredient index in that order,
    // the first shaped recipe that matches, otherwise the first shapeless one. Walking the whole index is slow, so each
    // item's candidates are remembered for the rest of the scan.
    private static GridRecipe? GamePick(IWorldAccessor world, ItemSlot[] slots, Dictionary<string, List<GridRecipe>> candidatesByItem)
    {
        List<GridRecipe> candidates = Candidates(world, slots, candidatesByItem);
        foreach (bool shapeless in new[] { false, true })
        {
            foreach (GridRecipe recipe in candidates.Where(candidate => candidate.Shapeless == shapeless))
            {
                try
                {
                    if (GridMatches(recipe, slots, world, null))
                    {
                        return recipe;
                    }
                }
                catch (Exception)
                {
                    // A recipe that needs a player trait cannot be tried without one; it counts as not matching here.
                }
            }
        }

        return null;
    }

    // With a player this is the game's own check, other mods' hooks included. GridRecipe.Matches cannot run without one
    // (it raises the player's recipe events first), so a scan uses the same shape check without those events.
    private static bool GridMatches(GridRecipe recipe, ItemSlot[] slots, IWorldAccessor world, IPlayer? player)
    {
        if (player != null)
        {
            return recipe.Matches(player, world, slots, 3);
        }

        IRecipeIngredient?[]? ingredients = recipe.ResolvedIngredients;
        if (ingredients == null || recipe.Width <= 0 || recipe.Height <= 0 || recipe.Width > 3 || recipe.Height > 3)
        {
            return false;
        }

        if (recipe.Shapeless)
        {
            return (bool)ShapeLessMethod.Invoke(recipe, new object[] { slots, world, ingredients })!;
        }

        for (int column = 0; column <= 3 - recipe.Width; column++)
        {
            for (int row = 0; row <= 3 - recipe.Height; row++)
            {
                if ((bool)AtPositionMethod.Invoke(recipe, new object[] { column, row, slots, 3, recipe.Width, ingredients })!)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Tries the items in a row from every starting cell of an empty 3x3 grid.
    private static bool ReachableElsewhere(GridRecipe recipe, ItemStack[] items, List<GridRecipe> others, IWorldAccessor world, IPlayer? player)
    {
        if (items.Length == 0 || items.Length > 9)
        {
            return false;
        }

        ItemSlot[] slots = Enumerable.Range(0, 9).Select(_ => (ItemSlot)new DummySlot()).ToArray();
        for (int start = 0; start + items.Length <= 9; start++)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i].Itemstack = i >= start && i < start + items.Length ? items[i - start].Clone() : null;
            }

            try
            {
                if (GridMatches(recipe, slots, world, player) && !others.Any(other => GridMatches(other, slots, world, player)))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // A recipe that needs a player trait cannot be tried without one; it counts as not matching here.
            }
        }

        return false;
    }

    // The enabled grid recipes the game's ingredient index lists for this stack, in the index's order.
    private static List<GridRecipe> CandidatesFor(IWorldAccessor world, ItemStack stack)
    {
        var candidates = new List<GridRecipe>();
        var seen = new HashSet<GridRecipe>();
        foreach (KeyValuePair<IRecipeIngredientBase, List<IRecipeBase>> pair in world.FastSearchRecipesByIngredient)
        {
            if (!pair.Key.SatisfiesAsIngredient(stack, false))
            {
                continue;
            }

            foreach (IRecipeBase recipe in pair.Value)
            {
                if (recipe is GridRecipe { Enabled: true } grid && seen.Add(grid))
                {
                    candidates.Add(grid);
                }
            }
        }

        return candidates;
    }

    // The candidates of every filled slot, slot by slot, each recipe once. Walking the ingredient index is the slow part,
    // so each stack's candidates are looked up once and reused for the same stack in another slot. With byItem they are
    // remembered by item code for a whole scan of many grids, which only places plain items; the live grid remembers them
    // only for this search, by code and attributes, because an ingredient can look at a stack's attributes and tags, so
    // two stacks with one code can match different recipes.
    private static List<GridRecipe> Candidates(IWorldAccessor world, ItemSlot[] slots, Dictionary<string, List<GridRecipe>>? byItem = null)
    {
        Dictionary<string, List<GridRecipe>> cache = byItem ?? new Dictionary<string, List<GridRecipe>>(StringComparer.Ordinal);
        var candidates = new List<GridRecipe>();
        var seen = new HashSet<GridRecipe>();
        foreach (ItemSlot slot in slots)
        {
            ItemStack? stack = slot.Itemstack;
            if (stack == null || stack.StackSize <= 0)
            {
                continue;
            }

            string key = byItem != null ? stack.Collectible.Code.ToString() : ExactKey(stack);
            if (!cache.TryGetValue(key, out List<GridRecipe>? forItem))
            {
                forItem = CandidatesFor(world, stack);
                cache[key] = forItem;
            }

            foreach (GridRecipe recipe in forItem)
            {
                if (seen.Add(recipe))
                {
                    candidates.Add(recipe);
                }
            }
        }

        return candidates;
    }

    // The stack without its size: its item and every attribute, which is all the ingredient index looks at when it
    // ignores stack sizes.
    private static string ExactKey(ItemStack stack)
    {
        ItemStack one = stack.Clone();
        one.StackSize = 1;
        return Convert.ToBase64String(one.ToBytes());
    }

    private static List<GridRecipe> FindMatches(PolymorphMod mod, InventoryCraftingGrid grid, ItemSlot[] slots, int gridSize, IPlayer? player)
    {
        List<GridRecipe> candidates = Candidates(grid.Api.World, slots);
        var matches = new List<GridRecipe>();
        AppendMatches(matches, candidates, mod, player, grid, slots, gridSize, shapeless: false);
        AppendMatches(matches, candidates, mod, player, grid, slots, gridSize, shapeless: true);
        return matches;
    }

    private static void AppendMatches(List<GridRecipe> matches, List<GridRecipe> candidates, PolymorphMod mod, IPlayer? player, InventoryCraftingGrid grid, ItemSlot[] slots, int gridSize, bool shapeless)
    {
        foreach (GridRecipe recipe in candidates)
        {
            if (recipe.Shapeless != shapeless || mod.IsDenied(recipe))
            {
                continue;
            }

            if (recipe.Matches(player!, grid.Api.World, slots, gridSize))
            {
                matches.Add(recipe);
            }
        }
    }

    internal static string ArrangementKey(ItemSlot[] slots)
    {
        var parts = new string[slots.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            ItemStack? stack = slots[i].Itemstack;
            parts[i] = stack == null || stack.StackSize <= 0
                ? "-"
                : stack.Collectible.Code.ToString();
        }

        return string.Join("|", parts);
    }

    internal static string RecipeKey(GridRecipe recipe)
    {
        ItemStack? stack = recipe.Output?.ResolvedItemStack;
        string output = stack?.Collectible?.Code?.ToString() ?? "none";
        int quantity = stack?.StackSize ?? 0;
        string name = recipe.Name?.ToString() ?? "";
        return name + "#" + output + "#" + quantity + "#" + (recipe.Shapeless ? "s" : "g");
    }

    private static readonly MethodInfo ShapeLessMethod = AccessTools.Method(typeof(RecipeBase), "MatchesShapeLess")
        ?? throw new MissingMethodException(nameof(RecipeBase), "MatchesShapeLess");

    private static readonly MethodInfo AtPositionMethod = typeof(RecipeBase)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .First(method => method.Name == "MatchesAtPosition" && method.GetParameters().Length == 6);
}
