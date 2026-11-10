using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Polymorph;

public partial class PolymorphMod
{
    // What a denylist line can name, for the messages about lines that name nothing.
    private const string DenyTargets = "grid recipe, quern result, cooking recipe or barrel recipe";

    private readonly HashSet<string> _denied = new(StringComparer.OrdinalIgnoreCase);

    private List<string> LoadDenyList(ICoreServerAPI api)
    {
        PolymorphConfig? config;
        try
        {
            config = api.LoadModConfig<PolymorphConfig>(ConfigFile);
            if (config != null)
            {
                AddMissingSettings(api, config);
            }
        }
        catch (Exception exception)
        {
            api.Logger.Error("Could not read the Polymorph denylist: {0}", exception.Message);
            config = new PolymorphConfig();
        }

        if (config == null)
        {
            config = new PolymorphConfig();
            api.StoreModConfig(config, ConfigFile);
        }

        Settings.CopySettingsFrom(config);
        Settings.Deny = config.Deny ?? Array.Empty<string>();
        return ApplyDenyList(api);
    }

    // A polymorph.json from before 3.0.0 has only the denylist. The settings it lacks are written in with their defaults,
    // so the file shows them and Integrated Mod Manager, which edits the file in place, finds each one. A complete file
    // is left as it is.
    private static void AddMissingSettings(ICoreServerAPI api, PolymorphConfig config)
    {
        // Read as plain JSON rather than through LoadModConfig, which ConfigKit watches for configs to give a screen.
        string path = Path.Combine(api.GetOrCreateDataPath("ModConfig"), ConfigFile);
        JObject? file = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
        if (file != null && typeof(PolymorphConfig).GetFields(BindingFlags.Public | BindingFlags.Instance).Any(field => !file.ContainsKey(field.Name)))
        {
            api.StoreModConfig(config, ConfigFile);
            api.Logger.Notification("Polymorph added the settings missing from {0} with their defaults.", ConfigFile);
        }
    }

    // Checks the denylist in Settings and uses the lines that match something.
    private List<string> ApplyDenyList(ICoreServerAPI api)
    {
        (List<string> accepted, List<string> invalid) = ScanDenyEntries(api, Settings.Deny);
        foreach (string entry in invalid)
        {
            api.Logger.Warning("Polymorph denylist entry does not match a " + DenyTargets + ": {0}", entry);
        }

        ReplaceDenied(accepted.ToArray());

        UpdateConflicts(api);
        return invalid;
    }

    // ConfigKit has already put the new value in Settings. A text field reports every keystroke, so the server waits
    // half a second after the last change, then applies and sends everything once. Players only get the server's values.
    private void OnSettingChanged(ICoreAPI api)
    {
        if (api is not ICoreServerAPI serverApi)
        {
            return;
        }

        serverApi.Event.UnregisterCallback(_settingsCallback);
        _settingsCallback = serverApi.Event.RegisterCallback(_ =>
        {
            ApplyDenyList(serverApi);
            SendToEveryone(serverApi);
        }, 500);
    }

    private int SendToEveryone(ICoreServerAPI api)
    {
        int players = 0;
        foreach (IPlayer player in api.World.AllOnlinePlayers)
        {
            if (player is IServerPlayer serverPlayer)
            {
                SendDenyList(serverPlayer);
                Rerun(serverPlayer);
                players++;
            }
        }

        return players;
    }

    private static (List<string> Accepted, List<string> Invalid) ScanDenyEntries(ICoreServerAPI api, string[]? names)
    {
        var accepted = new List<string>();
        var invalid = new List<string>();
        if (names == null)
        {
            return (accepted, invalid);
        }

        var known = new KnownDenyKeys(api);
        foreach (string name in names)
        {
            string trimmed = name.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (known.Contains(trimmed))
            {
                accepted.Add(trimmed);
            }
            else
            {
                invalid.Add(trimmed);
            }
        }

        return (accepted, invalid);
    }

    // Every line that would deny something, for one check of the denylist. The quern and grid lines of every item and
    // recipe are only gathered when a line of that kind is checked, then each line is one lookup. Lines compare
    // ignoring case, as the denylist itself does.
    private sealed class KnownDenyKeys
    {
        private readonly ICoreServerAPI _api;
        private HashSet<string>? _quern;
        private HashSet<string>? _grid;
        private HashSet<string>? _cooking;
        private HashSet<string>? _barrel;

        public KnownDenyKeys(ICoreServerAPI api)
        {
            _api = api;
        }

        public bool Contains(string entry)
        {
            if (entry.StartsWith(QuernPrefix, StringComparison.OrdinalIgnoreCase))
            {
                _quern ??= AllQuernDenyKeys(_api);
                return _quern.Contains(entry);
            }

            // A cooking line with @ also names items, which are looked up one by one.
            if (entry.StartsWith(CookingConflicts.DenyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                _cooking ??= CookingConflicts.RecipeCodes(_api);
                return CookingConflicts.IsKnown(_api, entry, _cooking);
            }

            if (entry.StartsWith(BarrelConflicts.DenyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                _barrel ??= BarrelConflicts.DenyIds(_api);
                return _barrel.Contains(entry);
            }

            _grid ??= AllGridDenyKeys(_api);
            return _grid.Contains(entry);
        }

        private static HashSet<string> AllGridDenyKeys(ICoreServerAPI api)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                keys.UnionWith(DenyKeys(recipe));
            }

            return keys;
        }
    }

    private void SendDenyList(IServerPlayer player)
    {
        _serverChannel?.SendPacket(new DenyListPacket { Names = _denied.ToArray(), Settings = Settings }, player);
    }

    private void OnDenyList(DenyListPacket packet)
    {
        ReplaceDenied(packet.Names);
        if (packet.Settings != null)
        {
            Settings.CopySettingsFrom(packet.Settings);
        }

        RefreshClient();
    }

    // Everything on screen that depends on the denylist or the settings shows them again.
    private void RefreshClient()
    {
        ChoicesVersion++;
        _conflictsDialog?.ApplyDenylist(_denied);
        _settingsDialog?.ApplySettings(Settings);
        IPlayer? player = _clientApi?.World.Player;
        if (player != null)
        {
            Rerun(player);
        }

        if (_choiceDialog?.Owner is BlockEntityQuern quern)
        {
            QuernChoiceSource.Refresh(quern);
        }

        if (_clientApi != null)
        {
            GrindingHandbook.ReloadOpenPages(_clientApi);
            CookingChoices.RedrawOpenDialogs(_clientApi);
            BarrelChoices.RefreshOpenDialogs(_clientApi);
        }
    }

    private void ReplaceDenied(string[]? names)
    {
        _denied.Clear();
        if (names == null)
        {
            return;
        }

        foreach (string name in names)
        {
            string trimmed = name.Trim();
            if (trimmed.Length > 0)
            {
                _denied.Add(trimmed);
            }
        }
    }

    private bool IsDenied(GridRecipe recipe)
    {
        if (_denied.Count == 0)
        {
            return false;
        }

        foreach (string key in DenyKeys(recipe))
        {
            if (_denied.Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    // cooking:<recipe>, or cooking:<recipe>@<items> for a pot holding exactly those items.
    public bool IsDenied(CookingRecipe recipe, ItemStack[] stacks)
    {
        return _denied.Count > 0 && (_denied.Contains(CookingConflicts.DenyId(recipe)) || _denied.Contains(CookingConflicts.DenyId(recipe, stacks)));
    }

    // barrel:<recipe code>
    public bool IsDenied(BarrelRecipe recipe)
    {
        return _denied.Count > 0 && _denied.Contains(BarrelConflicts.DenyId(recipe));
    }

    public bool IsDenied(CollectibleObject input, GrindingProperties option)
    {
        if (_denied.Count == 0)
        {
            return false;
        }

        foreach (string key in QuernDenyKeys(input, option))
        {
            if (_denied.Contains(key))
            {
                return true;
            }
        }

        return false;
    }
}
