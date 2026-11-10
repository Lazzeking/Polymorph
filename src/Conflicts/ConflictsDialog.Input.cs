using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Polymorph;

// What the conflicts screen does with filters, page buttons, clicks on results and Save.
internal sealed partial class PolymorphConflictsDialog
{
    private void OnStation(string code, bool selected)
    {
        _station = Math.Max(0, Array.IndexOf(Stations, code));
        _page = 0;
        Compose();
    }

    // Goes by the saved state, not unsaved clicks, so a group does not leave the page while it is being changed.
    private void OnState(string code, bool selected)
    {
        _state = Math.Max(0, Array.IndexOf(States, code));
        _page = 0;
        Compose();
    }

    // The search applies on the button, not per keystroke: rebuilding the screen would take the focus off the text box.
    // It matches item names as well as codes and deny lines.
    private bool OnFind()
    {
        _search = SingleComposer?.GetTextInput("search")?.GetText()?.Trim() ?? "";
        _page = 0;
        Compose();
        return true;
    }

    // The server reads polymorph.json again and applies it for everyone; the new denylist then updates this screen like
    // a save does. The conflicts themselves are not looked for again.
    private bool OnReload()
    {
        _request(new ConflictsRequestPacket { Reload = true });
        return true;
    }

    // The server finds every conflict again, writes the file, and sends them. Unsaved clicks are dropped, so this is
    // also the way to start over.
    private bool OnRescan()
    {
        _keptOnly.Clear();
        _changed.Clear();
        _request(new ConflictsRequestPacket { Rescan = true });
        return true;
    }

    private bool Turn(int by)
    {
        _page += by;
        Compose();
        return true;
    }

    // Only results switch between denied and allowed; the inputs are there to look at.
    public override bool OnMouseClickSlot(ItemSlot slot)
    {
        if (_inventory == null || slot.Inventory != _inventory)
        {
            return false;
        }

        int index = _inventory.GetSlotId(slot);
        if (index < 0 || index >= _slotEntries.Count || _slotEntries[index] is not ConflictEntryData entry)
        {
            return true;
        }

        if (ShiftHeld())
        {
            KeepOnly(entry);
        }
        else if (!_changed.Remove(entry.DenyId))
        {
            _changed.Add(entry.DenyId);
        }

        Compose();
        return true;
    }

    private bool ShiftHeld()
    {
        bool[] keys = capi.Input.KeyboardKeyState;
        return keys[(int)GlKeys.ShiftLeft] || keys[(int)GlKeys.ShiftRight];
    }

    // Shift+click: this result is allowed and every other result of its conflict denied, as unsaved clicks, so a
    // conflict is settled in one click and Save still applies it. Shift+clicking it again puts the conflict back as it
    // was before, unsaved clicks included. When there is nothing to go back to, because the conflict was saved or
    // clicked that way, it goes back to its saved state, and from there to every result allowed.
    private void KeepOnly(ConflictEntryData kept)
    {
        ConflictGroupData? group = _groups.FirstOrDefault(candidate => candidate.Entries.Contains(kept));
        if (group == null)
        {
            return;
        }

        if (!group.Entries.All(entry => IsDenied(entry) == (entry != kept)))
        {
            _keptOnly[group] = (kept, group.Entries.Where(entry => _changed.Contains(entry.DenyId)).Select(entry => entry.DenyId).ToList());
            SetStates(group, entry => entry != kept);
        }
        else if (_keptOnly.TryGetValue(group, out (ConflictEntryData Kept, List<string> Before) before) && before.Kept == kept)
        {
            _keptOnly.Remove(group);
            foreach (ConflictEntryData entry in group.Entries)
            {
                _changed.Remove(entry.DenyId);
            }

            _changed.UnionWith(before.Before);
        }
        else if (group.Entries.Any(entry => _changed.Contains(entry.DenyId)))
        {
            _keptOnly.Remove(group);
            SetStates(group, entry => entry.Denied);
        }
        else
        {
            SetStates(group, _ => false);
        }
    }

    // Unsaved clicks that make each result of the group denied or allowed as asked.
    private void SetStates(ConflictGroupData group, System.Func<ConflictEntryData, bool> denied)
    {
        foreach (ConflictEntryData entry in group.Entries)
        {
            if (entry.Denied == denied(entry))
            {
                _changed.Remove(entry.DenyId);
            }
            else
            {
                _changed.Add(entry.DenyId);
            }
        }
    }

    private bool OnSave()
    {
        if (_changed.Count == 0)
        {
            return true;
        }

        List<ConflictEntryData> changed = _groups.SelectMany(group => group.Entries)
            .Where(entry => _changed.Contains(entry.DenyId))
            .GroupBy(entry => entry.DenyId, StringComparer.OrdinalIgnoreCase)
            .Select(same => same.First())
            .ToList();
        _send(new ConflictEditPacket
        {
            Deny = changed.Where(entry => !entry.Denied).Select(entry => entry.DenyId).ToArray(),
            Allow = changed.Where(entry => entry.Denied).SelectMany(entry => entry.Keys.Append(entry.DenyId)).ToArray()
        });
        return true;
    }
}
