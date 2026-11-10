using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

// A barrel uses the first barrel recipe that matches its contents: a sealed one waits for Seal, an instant one crafts
// at once. When several match, each barrel remembers which one to use for that set of recipes, until it is destroyed,
// so automation keeps working once a player has chosen. Until then the barrel waits, and the player who filled it is
// asked to choose.
public static partial class BarrelChoices
{
    public const string TreeKey = "polymorphBarrelChoices";

    // The barrel patches are applied apart from the others, so a failure here leaves the rest working.
    public const string PatchCategory = "polymorph-barrel";

    private static readonly ConditionalWeakTable<BlockEntityBarrel, BarrelState> States = new();

    private static readonly AccessTools.FieldRef<BlockEntityBarrel, bool> IgnoreChange = AccessTools.FieldRefAccess<BlockEntityBarrel, bool>("ignoreChange");
    private static readonly AccessTools.FieldRef<BlockEntityBarrel, GuiDialogBarrel?> InvDialog = AccessTools.FieldRefAccess<BlockEntityBarrel, GuiDialogBarrel?>("invDialog");
    private static readonly AccessTools.FieldRef<BlockEntityBarrel, MeshData?> CurrentMesh = AccessTools.FieldRefAccess<BlockEntityBarrel, MeshData?>("currentMesh");
    private static readonly MethodInfo FindMatchingRecipeMethod = AccessTools.Method(typeof(BlockEntityBarrel), "FindMatchingRecipe", new[] { typeof(IPlayer) });

    // The player whose action the barrel is reacting to, while they use the block or its window.
    [ThreadStatic] private static IPlayer? _actor;

    // Set while the server applies a choice a player just made, so the barrel crafts instead of asking again.
    [ThreadStatic] private static bool _confirmed;

    // Every recipe that matches the barrel's contents, in the game's order, without denied ones.
    public static List<(BarrelRecipe Recipe, int OutSize)> Matches(BlockEntityBarrel barrel, IPlayer? player)
    {
        return barrel.Api == null ? new List<(BarrelRecipe, int)>() : Allowed(barrel.Api, AllMatches(barrel, player));
    }

    // Every recipe that matches, denied or not, each recipe code once. A player is passed to the game's check, which lets
    // other mods' recipe hooks have their say, so it is only run once per search.
    private static List<(BarrelRecipe Recipe, int OutSize)> AllMatches(BlockEntityBarrel barrel, IPlayer? player)
    {
        var matches = new List<(BarrelRecipe Recipe, int OutSize)>();
        List<BarrelRecipe>? recipes = barrel.Api?.GetBarrelRecipes();
        if (recipes == null)
        {
            return matches;
        }

        ItemSlot[] slots = { barrel.Inventory[0], barrel.Inventory[1] };
        foreach (BarrelRecipe recipe in recipes)
        {
            int outSize;
            bool matched = player == null ? recipe.Matches(slots, out outSize) : recipe.Matches(player, slots, out outSize);
            if (matched && !matches.Any(match => Key(match.Recipe) == Key(recipe)))
            {
                matches.Add((recipe, outSize));
            }
        }

        return matches;
    }

    // The matches the denylist and the settings allow. A denylist line names a recipe code, so recipes that share a code
    // are denied together, and taking out repeats before or after the denylist gives the same list.
    private static List<(BarrelRecipe Recipe, int OutSize)> Allowed(ICoreAPI api, List<(BarrelRecipe Recipe, int OutSize)> all)
    {
        PolymorphMod? mod = PolymorphMod.Of(api);
        if (mod == null)
        {
            return all;
        }

        List<(BarrelRecipe Recipe, int OutSize)> matches = all.Where(match => !mod.IsDenied(match.Recipe)).ToList();

        // With barrel choices turned off, the barrel uses its first match, as in vanilla.
        if (!mod.Settings.Barrel && matches.Count > 1)
        {
            matches.RemoveRange(1, matches.Count - 1);
        }

        return matches;
    }

    public static string Key(BarrelRecipe recipe)
    {
        return recipe.Code ?? "";
    }

    // The same set of recipes always gets the same key, whatever the order they match in.
    public static string GroupKey(List<(BarrelRecipe Recipe, int OutSize)> matches)
    {
        return string.Join("|", matches.Select(match => Key(match.Recipe)).OrderBy(code => code, StringComparer.Ordinal));
    }

    public static bool WindowOpen(BlockEntityBarrel barrel)
    {
        return InvDialog(barrel)?.IsOpened() == true;
    }

    public static string? ChoiceOf(BlockEntityBarrel barrel, string group)
    {
        return States.TryGetValue(barrel, out BarrelState? state) && state.Choices.TryGetValue(group, out string? key) ? key : null;
    }

    // True while the barrel holds a mix of recipes and nobody has chosen yet.
    public static bool Waiting(BlockEntityBarrel barrel)
    {
        return States.TryGetValue(barrel, out BarrelState? state) && state.Waiting;
    }

    internal static void SetActor(IPlayer? player)
    {
        _actor = player;
    }

    // Replaces the game's first match when more than one recipe matches, or when a denied one does. Returns false to
    // skip the game's search.
    internal static bool Resolve(BlockEntityBarrel barrel, IPlayer? byPlayer)
    {
        if (barrel.Api == null)
        {
            return true;
        }

        BarrelState state = States.GetOrCreateValue(barrel);
        List<(BarrelRecipe Recipe, int OutSize)> all = AllMatches(barrel, byPlayer);
        List<(BarrelRecipe Recipe, int OutSize)> matches = Allowed(barrel.Api, all);
        if (matches.Count < 2 && all.Count == matches.Count)
        {
            state.Waiting = false;
            return true;
        }

        barrel.CurrentRecipe = null;
        IgnoreChange(barrel) = true;
        bool wait = false;
        int index = 0;
        if (matches.Count >= 2)
        {
            string? key = ChoiceOf(barrel, GroupKey(matches));
            index = key == null ? -1 : matches.FindIndex(match => Key(match.Recipe) == key);

            // A player filling the barrel chooses an instant recipe each time, with the remembered one marked. Only
            // automation uses the remembered one, and not while a player it just asked is still choosing.
            IPlayer? asker = byPlayer ?? _actor;
            long now = barrel.Api.World.ElapsedMilliseconds;
            bool instant = index >= 0 && matches[index].Recipe.SealHours <= 0;
            // A player is asked each time unless the server turned that off. After asking, automation waits before using
            // the remembered choice, so it cannot craft first.
            PolymorphConfig settings = PolymorphMod.SettingsOf(barrel.Api);
            long hold = settings.BarrelAutomationWaitSeconds * 1000L;
            wait = index < 0 || (instant && !_confirmed && ((asker != null && settings.BarrelAskEveryTime) || now - state.AskedAt < hold));
            if (wait && asker is IServerPlayer player)
            {
                state.AskedAt = now;
                PolymorphMod.Of(barrel.Api)?.AskBarrelChoice(player, barrel.Pos);
            }
        }

        // Every match denied: the barrel makes nothing. One left: it is used as the game would use its only match.
        if (matches.Count == 0)
        {
            state.Waiting = false;
        }
        else if (wait)
        {
            state.Waiting = true;
        }
        else
        {
            state.Waiting = false;
            (BarrelRecipe recipe, int outSize) = matches[index];
            if (recipe.SealHours > 0)
            {
                barrel.CurrentRecipe = recipe;
                barrel.CurrentOutSize = outSize;
            }
            else if (barrel.Api.Side == EnumAppSide.Server)
            {
                recipe.TryCraftNow(barrel.Api, 0, new[] { barrel.Inventory[0], barrel.Inventory[1] });
                barrel.MarkDirty(true);
                barrel.Api.World.BlockAccessor.MarkBlockEntityDirty(barrel.Pos);
            }
        }

        // The same bookkeeping the game does after finding a match.
        InvDialog(barrel)?.UpdateContents();
        if (barrel.Api.Side == EnumAppSide.Client)
        {
            CurrentMesh(barrel) = null;
            barrel.MarkDirty(true);
        }

        IgnoreChange(barrel) = false;
        return false;
    }

    public static void OnChoicePacket(IServerPlayer player, BarrelChoicePacket packet)
    {
        BlockPos pos = packet.ToBlockPos();
        if (player.Entity?.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityBarrel barrel || barrel.Sealed)
        {
            return;
        }

        // A player may choose for a barrel they could use themselves, from close by.
        if (!player.Entity.World.Claims.TryAccess(player, pos, EnumBlockAccessFlags.Use)
            || player.Entity.Pos.DistanceTo(pos.ToVec3d().Add(0.5, 0.5, 0.5)) > PolymorphMod.SettingsOf(player.Entity.Api).BarrelChooseRange)
        {
            return;
        }

        List<(BarrelRecipe Recipe, int OutSize)> matches = Matches(barrel, player);
        if (matches.Count < 2 || !matches.Any(match => Key(match.Recipe) == packet.Key))
        {
            return;
        }

        BarrelState state = States.GetOrCreateValue(barrel);
        state.Choices[GroupKey(matches)] = packet.Key;
        state.AskedAt = long.MinValue / 2;
        try
        {
            _confirmed = true;
            FindMatchingRecipeMethod.Invoke(barrel, new object?[] { player });
        }
        finally
        {
            _confirmed = false;
        }

        barrel.MarkDirty(true);
    }

    // After the denylist changed: every open barrel window works its recipe out again and shows it.
    public static void RefreshOpenDialogs(ICoreClientAPI capi)
    {
        foreach (GuiDialog dialog in capi.Gui.OpenedGuis.ToList())
        {
            if (dialog is GuiDialogBarrel barrelDialog
                && capi.World.BlockAccessor.GetBlockEntity(barrelDialog.BlockEntityPosition) is BlockEntityBarrel barrel)
            {
                FindMatchingRecipeMethod.Invoke(barrel, new object?[] { capi.World.Player });
                barrelDialog.UpdateContents();
                BarrelChoiceSource.Refresh(barrel);
            }
        }
    }

    public static void Save(BlockEntityBarrel barrel, ITreeAttribute tree)
    {
        if (!States.TryGetValue(barrel, out BarrelState? state) || state.Choices.Count == 0)
        {
            return;
        }

        var choices = new TreeAttribute();
        foreach ((string group, string key) in state.Choices)
        {
            choices.SetString(group, key);
        }

        tree[TreeKey] = choices;
    }

    public static void Load(BlockEntityBarrel barrel, ITreeAttribute tree)
    {
        BarrelState state = States.GetOrCreateValue(barrel);
        state.Choices.Clear();
        if (tree[TreeKey] is ITreeAttribute choices)
        {
            foreach (KeyValuePair<string, IAttribute> entry in choices)
            {
                if (entry.Value.GetValue() is string key)
                {
                    state.Choices[entry.Key] = key;
                }
            }
        }
    }

    private sealed class BarrelState
    {
        public readonly Dictionary<string, string> Choices = new(StringComparer.Ordinal);
        public bool Waiting;
        public long AskedAt = long.MinValue / 2;
    }
}
