using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Polymorph;

// The conflicts screen. This part holds what it shows and keeps it in step with the server; ConflictsDialog.Layout.cs
// draws it and ConflictsDialog.Input.cs handles the filters, the pages and the clicks on results.
internal sealed partial class PolymorphConflictsDialog : GuiDialog
{
    private static readonly string[] Stations =
    {
        "", PolymorphMod.StationGrid, PolymorphMod.StationQuern, PolymorphMod.StationCooking, PolymorphMod.StationBarrel
    };

    private readonly Action<ConflictEditPacket> _send;
    private readonly Action<ConflictsRequestPacket> _request;
    private readonly Action? _openSettings;
    private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);

    // Conflicts settled with Shift+click, with the result kept and the unsaved clicks they had before, to go back to.
    private readonly Dictionary<ConflictGroupData, (ConflictEntryData Kept, List<string> Before)> _keptOnly = new();
    private readonly Dictionary<object, ItemStack?> _stacks = new();
    private readonly Dictionary<ConflictGroupData, string> _searchText = new();

    // The page's slots in order: an input (null) or the result it shows.
    private readonly List<ConflictEntryData?> _slotEntries = new();
    private ConflictGroupData[] _groups = Array.Empty<ConflictGroupData>();
    private ChoiceInventory? _inventory;
    private int _station;
    private int _state;
    private int _page;
    private string _search = "";
    private bool _loading;

    // openSettings is null when ConfigKit is installed, and the Settings button is left out.
    public PolymorphConflictsDialog(ICoreClientAPI capi, Action<ConflictEditPacket> send, Action<ConflictsRequestPacket> request, Action? openSettings) : base(capi)
    {
        _send = send;
        _request = request;
        _openSettings = openSettings;
    }

    public override string ToggleKeyCombinationCode => null!;

    public override EnumDialogType DialogType => EnumDialogType.Dialog;

    // Which groups to show by their results' saved state: all, those with a denied result, or those still untouched.
    private static readonly string[] States = { "", "denied", "none" };

    private static string[] StateNames => new[]
    {
        Lang.Get("polymorph:conflicts-state-all"), Lang.Get("polymorph:conflicts-state-denied"), Lang.Get("polymorph:conflicts-state-none")
    };

    private static string[] StationNames => new[]
    {
        Lang.Get("polymorph:conflicts-all"), Lang.Get("polymorph:conflicts-grid"), Lang.Get("polymorph:conflicts-quern"),
        Lang.Get("polymorph:conflicts-cooking"), Lang.Get("polymorph:conflicts-barrel")
    };

    // Opens the screen, or keeps it open, with a loading message in place of the list until the results arrive.
    private void ShowLoading()
    {
        _loading = true;
        Compose();
        if (!IsOpened())
        {
            TryOpen();
        }
    }

    // New conflicts from the server, when the screen opens or after Reload conflicts. Unsaved clicks are kept where they
    // still change something.
    public void Show(ConflictsPacket packet)
    {
        if (packet.Refused)
        {
            _loading = false;
            TryClose();
            return;
        }

        if (packet.Loading)
        {
            ShowLoading();
            return;
        }

        _loading = false;
        Dictionary<string, bool> wanted = WantedStates();
        _groups = packet.Groups;
        _stacks.Clear();
        _searchText.Clear();
        string[] names = StationNames;
        foreach (ConflictGroupData group in _groups)
        {
            var words = new List<string> { names[Math.Max(0, Array.IndexOf(Stations, group.Station))], group.Contents };
            foreach (ConflictInputData input in group.Inputs)
            {
                words.Add(Resolve(input, input.Stack)?.GetName() ?? "");
            }

            foreach (ConflictEntryData entry in group.Entries)
            {
                words.Add(Resolve(entry, entry.Stack)?.GetName() ?? "");
                words.Add(entry.DenyId);
            }

            _searchText[group] = string.Join(" ", words);
        }

        KeepWanted(wanted);
        Compose();
        if (!IsOpened())
        {
            TryOpen();
        }
    }

    private ItemStack? Resolve(object key, byte[]? bytes)
    {
        ItemStack? stack = bytes == null ? null : new ItemStack(bytes);
        stack = stack != null && stack.ResolveBlockOrItem(capi.World) ? stack : null;
        _stacks[key] = stack;
        return stack;
    }

    private bool IsDenied(ConflictEntryData entry)
    {
        return entry.Denied != _changed.Contains(entry.DenyId);
    }

    // A new denylist from the server, after a save here or anywhere. Every result works out its state from the lines
    // that would deny it. Clicks not saved yet keep the state they asked for; after this screen's own save none are left.
    public void ApplyDenylist(IReadOnlyCollection<string> denied)
    {
        if (!IsOpened() || _loading)
        {
            return;
        }

        Dictionary<string, bool> wanted = WantedStates();
        var lines = new HashSet<string>(denied, StringComparer.OrdinalIgnoreCase);
        foreach (ConflictEntryData entry in _groups.SelectMany(group => group.Entries))
        {
            entry.Denied = lines.Contains(entry.DenyId) || entry.Keys.Any(lines.Contains);
        }

        KeepWanted(wanted);
        Compose();
    }

    // What each unsaved click asks for: denied or allowed, by deny line.
    private Dictionary<string, bool> WantedStates()
    {
        var wanted = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (ConflictEntryData entry in _groups.SelectMany(group => group.Entries).Where(entry => _changed.Contains(entry.DenyId)))
        {
            wanted[entry.DenyId] = IsDenied(entry);
        }

        return wanted;
    }

    // After the server's states changed, a click stays unsaved only where it still asks for something different.
    private void KeepWanted(Dictionary<string, bool> wanted)
    {
        _keptOnly.Clear();
        _changed.Clear();
        foreach (ConflictEntryData entry in _groups.SelectMany(group => group.Entries))
        {
            if (wanted.TryGetValue(entry.DenyId, out bool state) && state != entry.Denied)
            {
                _changed.Add(entry.DenyId);
            }
        }
    }

    private List<ConflictGroupData> Filtered()
    {
        string station = Stations[_station];
        return _groups
            .Where(group => station.Length == 0 || group.Station == station)
            .Where(group => _state == 0 || group.Entries.Any(entry => entry.Denied) == (_state == 1))
            .Where(group => _search.Length == 0 || _searchText[group].Contains(_search, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }


    public override void OnGuiClosed()
    {
        // Unsaved clicks are kept, so pressing Ctrl+P by accident does not lose them; the Save count still shows them
        // when the screen opens again.
        base.OnGuiClosed();
        _inventory = null;
    }
}
