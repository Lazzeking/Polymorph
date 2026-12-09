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

namespace Polymorph;

public partial class PolymorphMod : ModSystem
{
    public const string IconPath = "textures/gui/cycle.svg";
    public const string ConfigFile = "polymorph.json";
    public const string ConflictsFile = "polymorph-conflicts.txt";
    public const string QuernPrefix = "quern:";

    private static Harmony? _harmony;
    private static readonly ConditionalWeakTable<ICoreAPI, PolymorphMod> Instances = new();

    private ICoreClientAPI? _clientApi;
    private ICoreServerAPI? _serverApi;
    private Action? _saveGameLoaded;
    private IClientNetworkChannel? _clientChannel;
    private IServerNetworkChannel? _serverChannel;
    private PolymorphChoiceDialog? _choiceDialog;

    public LoadedTexture? Icon { get; private set; }

    public static PolymorphMod? Of(ICoreAPI api)
    {
        return Instances.TryGetValue(api, out PolymorphMod? mod) ? mod : null;
    }

    // The settings this side uses: the server reads them from polymorph.json (and ConfigKit when installed), players get
    // the server's values with the denylist.
    public PolymorphConfig Settings { get; } = new();

    public static PolymorphConfig SettingsOf(ICoreAPI? api)
    {
        return (api == null ? null : Of(api))?.Settings ?? Defaults;
    }

    private static readonly PolymorphConfig Defaults = new();

    private long _settingsCallback;

    // ConfigKit reads its configs in AssetsLoaded, so they register here.
    public override void StartPre(ICoreAPI api)
    {
        Instances.AddOrUpdate(api, this);
        ConfigKitBridge.Register(api, Settings, ConfigFile, RefreshClient, code => OnSettingChanged(api));
    }

    // StartPre has already registered this instance for the api.
    public override void Start(ICoreAPI api)
    {
        if (_harmony != null)
        {
            return;
        }

        _harmony = new Harmony("polymorph");
        _harmony.PatchAllUncategorized(typeof(PolymorphMod).Assembly);
        if (PatchCategory(_harmony, api, QuernChoices.PatchCategory, "querns keep their vanilla results"))
        {
            PatchCategory(_harmony, api, QuernChoices.HandbookPatchCategory, "the handbook shows only the default quern results");
            PatchCategory(_harmony, api, GrindingOverloads.PatchCategory, "a mod that adds a quern result over another one replaces it, as in vanilla");
        }

        PatchCategory(_harmony, api, CookingChoices.PatchCategory, "cooking pots cook the first matching recipe, as in vanilla");
        PatchCategory(_harmony, api, BarrelChoices.PatchCategory, "barrels use the first matching recipe, as in vanilla");
        PatchCategory(_harmony, api, ChoiceWindowClosePatch.PatchCategory, "a result panel stays open when its window closes, until Escape or a click outside closes it");
    }

    // If another mod changed what a category patches so one patch fails, the whole category is taken back out
    // and the rest of the mod keeps working.
    private static bool PatchCategory(Harmony harmony, ICoreAPI api, string category, string fallback)
    {
        try
        {
            harmony.PatchCategory(typeof(PolymorphMod).Assembly, category);
            return true;
        }
        catch (Exception exception)
        {
            api.Logger.Warning("Polymorph could not apply its {0} patches, so {1}: {2}", category, fallback, exception.Message);
            foreach (MethodBase original in harmony.GetPatchedMethods().ToList())
            {
                Patches? info = Harmony.GetPatchInfo(original);
                if (info == null)
                {
                    continue;
                }

                foreach (Patch patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
                {
                    if (patch.owner == harmony.Id && InCategory(patch.PatchMethod.DeclaringType, category))
                    {
                        harmony.Unpatch(original, patch.PatchMethod);
                    }
                }
            }

            return false;
        }
    }

    // Both sides register the packets in this order, which gives each its id on the channel.
    private static readonly Type[] PacketTypes =
    {
        typeof(SelectRecipePacket), typeof(DenyListPacket), typeof(QuernChoicePacket), typeof(GrindingOverloadsPacket),
        typeof(CookingChoicePacket), typeof(BarrelChoicePacket), typeof(BarrelChoiceRequestPacket), typeof(ConflictsPacket),
        typeof(ConflictEditPacket), typeof(ConflictsRequestPacket), typeof(SettingsEditPacket)
    };

    private static bool InCategory(Type? type, string category)
    {
        return type != null && type.GetCustomAttributes<HarmonyPatchCategory>(false).Any(attribute => attribute.info.category == category);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        _clientApi = api;
        IClientNetworkChannel channel = api.Network.RegisterChannel("polymorph");
        foreach (Type type in PacketTypes)
        {
            channel.RegisterMessageType(type);
        }

        _clientChannel = channel
            .SetMessageHandler<DenyListPacket>(OnDenyList)
            .SetMessageHandler<BarrelChoiceRequestPacket>(OnBarrelChoiceRequest)
            .SetMessageHandler<ConflictsPacket>(OnConflicts)
            .SetMessageHandler<GrindingOverloadsPacket>(OnGrindingOverloads);
        _choiceDialog = new PolymorphChoiceDialog(api);
        RegisterConflictsHotkey(api);
        if (_harmony != null)
        {
            SurvivalInventoryPatch.PatchReplacedWindows(_harmony, api);
        }
        Icon = api.Gui.LoadSvgWithPadding(new AssetLocation(Mod.Info.ModID, IconPath), 64, 64, 4, null);
        if (Icon == null)
        {
            Mod.Logger.Warning("Recipe cycle icon was not found at assets/" + Mod.Info.ModID + "/" + IconPath + ".");
        }
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        _serverApi = api;
        _saveGameLoaded = () => LoadDenyList(api);
        api.Event.SaveGameLoaded += _saveGameLoaded;
        IServerNetworkChannel channel = api.Network.RegisterChannel("polymorph");
        foreach (Type type in PacketTypes)
        {
            channel.RegisterMessageType(type);
        }

        _serverChannel = channel
            .SetMessageHandler<SelectRecipePacket>(OnRecipeSelected)
            .SetMessageHandler<QuernChoicePacket>(QuernChoices.OnChoicePacket)
            .SetMessageHandler<CookingChoicePacket>(CookingChoices.OnChoicePacket)
            .SetMessageHandler<BarrelChoicePacket>(BarrelChoices.OnChoicePacket)
            .SetMessageHandler<ConflictEditPacket>(OnConflictEdit)
            .SetMessageHandler<ConflictsRequestPacket>(OnConflictsRequest)
            .SetMessageHandler<SettingsEditPacket>(OnSettingsEdit);
        api.Event.PlayerNowPlaying += SendGrindingOverloads;
        api.Event.PlayerNowPlaying += SendDenyList;
        api.Event.PlayerNowPlaying += TellGridPickerChoice;
        api.Event.RegisterEventBusListener(OnImmSaved, 0.5, ImmSavedEvent);
        RegisterCommands(api);
    }

    public override void Dispose()
    {
        _disposed = true;
        if (_serverApi != null && _saveGameLoaded != null)
        {
            _serverApi.Event.SaveGameLoaded -= _saveGameLoaded;
        }

        CloseChoices();
        Icon?.Dispose();
        Icon = null;
        QuernChoices.Reset();
        _harmony?.UnpatchAll("polymorph");
        _harmony = null;
    }

    public void CloseChoices()
    {
        if (_choiceDialog?.IsOpened() == true)
        {
            _choiceDialog.TryClose();
        }
    }

    public void CloseChoicesFor(object owner)
    {
        if (ChoicesOpenFor(owner))
        {
            _choiceDialog!.TryClose();
        }
    }

    public bool ChoicesOpenFor(object owner)
    {
        return _choiceDialog?.IsOpened() == true && _choiceDialog.Owner == owner;
    }

    public void RefreshChoicesFor(object owner, ChoicePanel panel)
    {
        if (ChoicesOpenFor(owner))
        {
            _choiceDialog!.Refresh(panel);
        }
    }

    // Goes up each time the denylist, the settings or the kept quern results change on this side, so choice buttons
    // count their matches again.
    public int ChoicesVersion { get; private set; }

    // Opens the result panel beside a choice button, or closes it when it is already open.
    public void ToggleChoiceDialog(ChoiceAnchor anchor, ChoicePanel panel, object owner, bool below = false, bool standalone = false, string? caption = null)
    {
        if (_choiceDialog == null)
        {
            return;
        }

        if (_choiceDialog.IsOpened())
        {
            _choiceDialog.TryClose();
            return;
        }

        if (panel.Outputs.Count < 2)
        {
            return;
        }

        _choiceDialog.Open(anchor, panel, owner, below, standalone, caption);
    }

    public void SendQuernChoice(BlockPos pos, string key)
    {
        _clientChannel?.SendPacket(new QuernChoicePacket { Key = key }.At(pos));
    }

    public void SendCookingChoice(BlockPos pos, string key)
    {
        _clientChannel?.SendPacket(new CookingChoicePacket { Key = key }.At(pos));
    }

    public void SendBarrelChoice(BlockPos pos, string key)
    {
        _clientChannel?.SendPacket(new BarrelChoicePacket { Key = key }.At(pos));
    }

    private readonly Dictionary<(string Player, BlockPos Pos), long> _barrelAsked = new();

    // One pour changes the barrel more than once, so a player is asked at most once a second per barrel.
    public void AskBarrelChoice(IServerPlayer player, BlockPos pos)
    {
        if (_serverApi == null)
        {
            return;
        }

        long now = _serverApi.World.ElapsedMilliseconds;
        (string, BlockPos) key = (player.PlayerUID, pos.Copy());
        if (_barrelAsked.TryGetValue(key, out long last) && now - last < 1000)
        {
            return;
        }

        _barrelAsked[key] = now;
        _serverChannel?.SendPacket(new BarrelChoiceRequestPacket().At(pos), player);
    }

    private void OnBarrelChoiceRequest(BarrelChoiceRequestPacket packet)
    {
        if (_clientApi != null)
        {
            BarrelChoiceSource.Ask(_clientApi, packet.ToBlockPos());
        }
    }

    // Item types come from the server, so the quern results it kept from mod patches come along with them.
    private void SendGrindingOverloads(IServerPlayer player)
    {
        if (_serverApi != null)
        {
            _serverChannel?.SendPacket(new GrindingOverloadsPacket { Entries = GrindingOverloads.For(_serverApi).ToArray() }, player);
        }
    }

    private void OnGrindingOverloads(GrindingOverloadsPacket packet)
    {
        if (_clientApi == null)
        {
            return;
        }

        GrindingOverloads.Replace(_clientApi, packet.Entries);
        QuernChoices.Reset();
        ChoicesVersion++;
        GrindingHandbook.ReloadOpenPages(_clientApi);
    }
}
