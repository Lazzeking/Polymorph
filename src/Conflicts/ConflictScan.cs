using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

// /polymorph conflicts also opens this screen for the admin who ran it, as do /polymorph screen and Ctrl+P: every conflict the file lists, with each result
// as a slot that denies it or allows it again with a click. Save writes the denylist and applies it like a reload.
public partial class PolymorphMod
{
    public const string StationGrid = "grid";
    public const string StationQuern = "quern";
    public const string StationCooking = "cooking";
    public const string StationBarrel = "barrel";

    private PolymorphConflictsDialog? _conflictsDialog;

    // The conflicts found last. Which recipes conflict does not change while the server runs, only whether each result
    // is denied, so they are only looked for again when asked; a denylist change updates them and the file in place.
    private ConflictScan? _scan;

    private sealed class ConflictScan
    {
        public List<ConflictGroup> Grids = new();
        public List<(CollectibleObject Input, List<GrindingProperties> Options)> Querns = new();
        public List<(string Pot, ItemStack[] Stacks, List<CookingRecipe> Recipes)> Pots = new();
        public List<(string Contents, ItemStack?[] Slots, List<BarrelRecipe> Recipes)> Barrels = new();
        public ConflictsPacket Packet = new();
    }

    // Players waiting for the search that is running, to get its result in chat and on the screen.
    private readonly List<IServerPlayer> _waitingForConflicts = new();
    private bool _scanning;
    private bool _disposed;

    // Finding every conflict can take a while in a large modpack, so it runs beside the server instead of stopping it.
    // It only reads recipes and items, which do not change while the server runs, and none of Polymorph's own state.
    // The results then go back to the server's thread, where the denylist is checked, the file is written and the
    // screens are sent. A player who asks while it runs waits for the same search; the console gets the result in the
    // server log.
    private void StartScan(ICoreServerAPI api, IServerPlayer? player)
    {
        if (player != null)
        {
            _serverChannel?.SendPacket(new ConflictsPacket { Loading = true }, player);
            if (!_waitingForConflicts.Contains(player))
            {
                _waitingForConflicts.Add(player);
            }
        }

        if (_scanning)
        {
            return;
        }

        _scanning = true;
        Task.Run(() =>
        {
            ConflictScan? scan = null;
            Exception? failure = null;
            try
            {
                scan = FindConflicts(api);
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            api.Event.EnqueueMainThreadTask(() => FinishScan(api, scan, failure), "polymorph-conflicts");
        });
    }

    private static ConflictScan FindConflicts(ICoreServerAPI api)
    {
        List<(CollectibleObject Input, List<GrindingProperties> Options)> querns = Grindables(api)
            .Where(grindable => grindable.Options.Count > 1)
            .OrderBy(grindable => grindable.Input.Code.ToString(), StringComparer.Ordinal)
            .ToList();
        return new ConflictScan { Grids = ConflictGroups(api), Querns = querns, Pots = CookingConflicts.Groups(api), Barrels = BarrelConflicts.Groups(api) };
    }

    // When the search failed, the conflicts found before, if any, are kept. When only the file could not be written,
    // the screen still gets the conflicts. Either way everyone waiting is told in chat.
    private void FinishScan(ICoreServerAPI api, ConflictScan? scan, Exception? failure)
    {
        _scanning = false;
        if (_disposed)
        {
            return;
        }

        string message;
        if (scan == null)
        {
            api.Logger.Error("Polymorph could not find the conflicts: {0}", failure);
            message = Lang.Get("polymorph:conflicts-find-failed", failure?.Message ?? "");
        }
        else
        {
            scan.Packet = BuildConflicts(api, scan.Grids, scan.Querns, scan.Pots, scan.Barrels);
            _scan = scan;
            message = TryWriteConflictsFile(api);
            api.Logger.Notification("Polymorph: {0}", message);
        }

        // A screen with nothing to show closes instead of saying there are no conflicts.
        ConflictsPacket packet = _scan?.Packet ?? new ConflictsPacket { Refused = true };
        foreach (IServerPlayer player in _waitingForConflicts.Where(player => player.ConnectionState != EnumClientState.Offline))
        {
            player.SendMessage(GlobalConstants.GeneralChatGroup, message, EnumChatType.Notification);
            _serverChannel?.SendPacket(packet, player);
        }

        _waitingForConflicts.Clear();
    }

    // Writes the file from the conflicts found last, with the denylist as it is now.
    private string TryWriteConflictsFile(ICoreServerAPI api)
    {
        ConflictScan scan = _scan!;
        try
        {
            string path = Path.Combine(api.GetOrCreateDataPath("ModConfig"), ConflictsFile);
            File.WriteAllText(path, GridReport(scan.Grids) + QuernReport(scan.Querns) + Environment.NewLine + CookingConflicts.Report(scan.Pots, IsDenied)
                + Environment.NewLine + BarrelConflicts.Report(scan.Barrels, IsDenied));
            return "Wrote " + scan.Grids.Count + " grid, " + scan.Querns.Count + " quern, " + scan.Pots.Count + " cooking and "
                + scan.Barrels.Count + " barrel conflict groups to " + path;
        }
        catch (Exception exception)
        {
            api.Logger.Error("Polymorph could not write the conflicts file: {0}", exception.Message);
            return Lang.Get("polymorph:conflicts-write-failed", exception.Message);
        }
    }

    // The denylist changed: every result found last works out again whether it is denied, the same way the screen
    // does, and the file is written again. Nothing is looked for again.
    private void UpdateConflicts(ICoreServerAPI api)
    {
        if (_scan == null)
        {
            return;
        }

        foreach (ConflictEntryData entry in _scan.Packet.Groups.SelectMany(group => group.Entries))
        {
            entry.Denied = _denied.Contains(entry.DenyId) || entry.Keys.Any(_denied.Contains);
        }

        TryWriteConflictsFile(api);
    }

    // Each group carries what goes in, laid out like its station, and what can come out.
    private ConflictsPacket BuildConflicts(ICoreServerAPI api, List<ConflictGroup> grids, List<(CollectibleObject Input, List<GrindingProperties> Options)> querns,
        List<(string Pot, ItemStack[] Stacks, List<CookingRecipe> Recipes)> pots, List<(string Contents, ItemStack?[] Slots, List<BarrelRecipe> Recipes)> barrels)
    {
        var groups = new List<ConflictGroupData>();
        foreach (ConflictGroup group in grids)
        {
            groups.Add(Group(StationGrid, group.Grid, group.Cells, 3,
                group.Recipes.Select(recipe => Entry(recipe.Output?.ResolvedItemStack, DenyId(recipe), DenyKeys(recipe), IsDenied(recipe), RecipeLabel(recipe)))));
        }

        foreach ((CollectibleObject input, List<GrindingProperties> options) in querns)
        {
            groups.Add(Group(StationQuern, input.Code.ToString(), new ItemStack?[] { Stacks.Of(input) }, 1,
                options.Select(option => Entry(QuernChoices.Output(option), QuernDenyId(input, option), QuernDenyKeys(input, option), IsDenied(input, option), QuernChoices.Key(option)))));
        }

        // A meal stays in its pot, so it shows as the pot holding that meal, the same preview the firepit's choices show.
        var firedPot = api.World.GetBlock(new AssetLocation("claypot-blue-fired")) as BlockCookingContainer;
        foreach ((string pot, ItemStack[] stacks, List<CookingRecipe> recipes) in pots)
        {
            // Four slots in a row, like the firepit window, with the empty ones left empty.
            ItemStack?[] slots = Enumerable.Range(0, 4).Select(i => i < stacks.Length ? stacks[i] : null).ToArray();
            groups.Add(Group(StationCooking, pot, slots, 4,
                // Denied per pot of ingredients; allowing it again also lifts a whole-recipe line.
                recipes.Select(recipe => Entry(CookedPreview(api, firedPot, stacks, recipe), CookingConflicts.DenyId(recipe, stacks),
                    new[] { CookingConflicts.DenyId(recipe, stacks), CookingConflicts.DenyId(recipe) }, IsDenied(recipe, stacks), "cooking recipe " + CookingChoices.Key(recipe)))));
        }

        foreach ((string contents, ItemStack?[] slots, List<BarrelRecipe> recipes) in barrels)
        {
            groups.Add(Group(StationBarrel, contents, slots, 2,
                recipes.Select(recipe => Entry(recipe.RecipeOutput.ResolvedItemStack, BarrelConflicts.DenyId(recipe), new[] { BarrelConflicts.DenyId(recipe) }, IsDenied(recipe), recipe.SealHours,
                    "barrel recipe " + BarrelChoices.Key(recipe) + (recipe.SealHours > 0 ? ", " + recipe.SealHours + " hours sealed" : ", instant")))));
        }

        return new ConflictsPacket { Groups = groups.ToArray() };
    }

    // Finding every conflict is only done when asked, or the first time after the server started; otherwise the screen
    // gets the conflicts found last right away.
    private void SendConflicts(ICoreServerAPI api, IServerPlayer player, bool rescan)
    {
        if (rescan || _scan == null)
        {
            StartScan(api, player);
            return;
        }

        _serverChannel?.SendPacket(_scan.Packet, player);
    }

    private static ConflictGroupData Group(string station, string contents, ItemStack?[] inputs, int columns, IEnumerable<ConflictEntryData> entries)
    {
        return new ConflictGroupData
        {
            Station = station,
            Contents = contents,
            Inputs = inputs.Select(stack => new ConflictInputData { Stack = stack?.ToBytes() }).ToArray(),
            InputColumns = columns,
            Entries = entries.ToArray()
        };
    }

    private static ConflictEntryData Entry(ItemStack? stack, string denyId, IEnumerable<string> keys, bool denied, string note)
    {
        return Entry(stack, denyId, keys, denied, -1, note);
    }

    private static ConflictEntryData Entry(ItemStack? stack, string denyId, IEnumerable<string> keys, bool denied, double sealHours, string note)
    {
        return new ConflictEntryData { Stack = stack?.ToBytes(), DenyId = denyId, Keys = keys.ToArray(), Denied = denied, Note = note, SealHours = sealHours };
    }

    private static ItemStack? CookedPreview(ICoreServerAPI api, BlockCookingContainer? pot, ItemStack[] stacks, CookingRecipe recipe)
    {
        int servings = 0;
        if (pot == null || !recipe.Matches(stacks, ref servings) || servings <= 0)
        {
            return recipe.CooksInto?.ResolvedItemstack;
        }

        return CookingChoices.Preview(api.World, pot, stacks, recipe, servings);
    }

    // An admin saved changes on the conflicts screen.
    private void OnConflictEdit(IServerPlayer player, ConflictEditPacket packet)
    {
        if (_serverApi == null)
        {
            return;
        }

        if (!player.HasPrivilege(Privilege.controlserver))
        {
            player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get("polymorph:conflicts-no-privilege"), EnumChatType.Notification);
            return;
        }

        // Allowing a result again removes every denylist line that denied it, in whichever form it was written.
        var allow = new HashSet<string>(packet.Allow, StringComparer.OrdinalIgnoreCase);
        var deny = Settings.Deny.Where(line => !allow.Contains(line.Trim())).ToList();
        foreach (string line in packet.Deny)
        {
            if (!deny.Contains(line, StringComparer.OrdinalIgnoreCase))
            {
                deny.Add(line);
            }
        }

        Settings.Deny = deny.ToArray();
        _serverApi.StoreModConfig(Settings, ConfigFile);
        ApplyDenyList(_serverApi);
        SendToEveryone(_serverApi);
        // SendToEveryone already sent the new denylist, which the open screen uses to update itself, and the conflicts
        // found last and the file were updated with it; which recipes conflict does not change, so nothing is looked for.
        player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get("polymorph:conflicts-saved", deny.Count), EnumChatType.Notification);
    }

    private const string ConflictsHotkey = "polymorphconflicts";

    // Ctrl+P by default: free in the game and its built-in mods, and beside ConfigKit's P for its settings screen.
    // Players can change it in the controls settings. Pressing it opens the screen, or closes it when it is open. The
    // screen opens when the server answers: with the conflicts found last, or with a loading message if it looks again.
    private void RegisterConflictsHotkey(ICoreClientAPI api)
    {
        api.Input.RegisterHotKey(ConflictsHotkey, "Polymorph: open conflicts screen", GlKeys.P, HotkeyType.GUIOrOtherControls, ctrlPressed: true);
        api.Input.SetHotKeyHandler(ConflictsHotkey, _ =>
        {
            if (_conflictsDialog?.IsOpened() == true)
            {
                _conflictsDialog.TryClose();
            }
            else if (!api.World.Player.HasPrivilege(Privilege.controlserver))
            {
                // The server checks again; this only spares a player without the privilege an empty screen.
                api.ShowChatMessage(Lang.Get("polymorph:conflicts-screen-no-privilege"));
            }
            else
            {
                _clientChannel?.SendPacket(new ConflictsRequestPacket());
            }

            return true;
        });
    }

    private TextCommandResult OpenConflictsScreen(ICoreServerAPI api, IServerPlayer? player)
    {
        if (player == null)
        {
            return TextCommandResult.Error(Lang.Get("polymorph:conflicts-player-only"));
        }

        if (_scan == null)
        {
            Working(player, "polymorph:command-finding");
        }

        SendConflicts(api, player, false);
        return TextCommandResult.Success();
    }

    private void OnConflictsRequest(IServerPlayer player, ConflictsRequestPacket packet)
    {
        if (_serverApi == null)
        {
            return;
        }

        // Refused: say why, and close the screen the client may already show as loading.
        if (!player.HasPrivilege(Privilege.controlserver))
        {
            player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get("polymorph:conflicts-screen-no-privilege"), EnumChatType.Notification);
            _serverChannel?.SendPacket(new ConflictsPacket { Refused = true }, player);
            return;
        }

        if (packet.Reload)
        {
            List<string> invalid = LoadDenyList(_serverApi);
            SendToEveryone(_serverApi);
            player.SendMessage(GlobalConstants.GeneralChatGroup,
                invalid.Count == 0
                    ? Lang.Get("polymorph:conflicts-reloaded", _denied.Count)
                    : Lang.Get("polymorph:conflicts-reloaded-invalid", _denied.Count, string.Join(", ", invalid)),
                EnumChatType.Notification);

            // The new denylist SendToEveryone sent updates the open screen, and the conflicts found last were updated
            // with it; they are only looked for again with Reload conflicts.
            return;
        }

        SendConflicts(_serverApi, player, packet.Rescan);
    }

    private void OnConflicts(ConflictsPacket packet)
    {
        if (_clientApi == null)
        {
            return;
        }

        _conflictsDialog ??= new PolymorphConflictsDialog(_clientApi, edit => _clientChannel?.SendPacket(edit), request => _clientChannel?.SendPacket(request),
            HasSettingsScreen(_clientApi) ? null : OpenSettings);
        _conflictsDialog.Show(packet);
    }
}
