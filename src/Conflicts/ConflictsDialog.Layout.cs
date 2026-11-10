using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Polymorph;

// How the conflicts screen is laid out and drawn: the page's groups, their slots and the buttons.
internal sealed partial class PolymorphConflictsDialog
{
    private const double Width = 720;
    private const double ListHeight = 520;
    private const double SlotPitch = 51;
    private const double CellWidth = 68;
    private const double HeaderHeight = 22;
    private const double ResultRowHeight = 74;

    // A barrel result has one more line under it, for when it is made.
    private const double TimingHeight = 16;
    private const double ArrowWidth = 46;

    private static int InputRows(ConflictGroupData group)
    {
        int columns = Math.Max(1, group.InputColumns);
        return Math.Max(1, (group.Inputs.Length + columns - 1) / columns);
    }

    private static double ResultsLeft(ConflictGroupData group)
    {
        return Math.Max(1, group.InputColumns) * SlotPitch + ArrowWidth;
    }

    private static int ResultsPerRow(ConflictGroupData group)
    {
        return Math.Max(1, (int)((Width - ResultsLeft(group)) / CellWidth));
    }

    private static double RowHeight(ConflictGroupData group)
    {
        return ResultRowHeight + (group.Station == PolymorphMod.StationBarrel ? TimingHeight : 0);
    }

    private static double GroupHeight(ConflictGroupData group)
    {
        double inputs = InputRows(group) * SlotPitch;
        int resultRows = (group.Entries.Length + ResultsPerRow(group) - 1) / ResultsPerRow(group);
        return HeaderHeight + Math.Max(inputs, resultRows * RowHeight(group)) + 12;
    }

    // Pages hold as many groups as fit, since a crafting grid is taller than a quern.
    private List<List<ConflictGroupData>> Pages(List<ConflictGroupData> groups)
    {
        var pages = new List<List<ConflictGroupData>> { new() };
        double used = 0;
        foreach (ConflictGroupData group in groups)
        {
            double height = GroupHeight(group);
            if (pages[^1].Count > 0 && used + height > ListHeight)
            {
                pages.Add(new List<ConflictGroupData>());
                used = 0;
            }

            pages[^1].Add(group);
            used += height;
        }

        return pages;
    }

    private void Compose()
    {
        List<ConflictGroupData> groups = Filtered();
        List<List<ConflictGroupData>> pages = Pages(groups);
        _page = Math.Clamp(_page, 0, pages.Count - 1);
        FillInventory(pages[_page]);

        // While the conflicts are loading the list shows only the loading message.
        List<ConflictGroupData> page = _loading ? new List<ConflictGroupData>() : pages[_page];

        // The hint is measured, so a translation that wraps pushes the list down instead of under it.
        CairoFont hintFont = CairoFont.WhiteDetailText();
        string hint = Lang.Get("polymorph:conflicts-hint");
        double hintHeight = capi.Gui.Text.GetMultilineTextHeight(hintFont, hint, GuiElement.scaled(Width)) / RuntimeEnv.GUIScale;
        double listTop = 62 + hintHeight + 10;
        double pageLine = listTop + ListHeight + 4;
        double bottom = pageLine + 24;

        GuiComposer composer = ComposeToolbar(bottom);
        composer.AddStaticText(hint, hintFont, ElementBounds.Fixed(0, 62, Width, hintHeight));
        if (_loading)
        {
            composer.AddStaticText(Lang.Get("polymorph:conflicts-loading"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, listTop, Width, 20));
        }
        else if (page.Count == 0)
        {
            composer.AddStaticText(Lang.Get("polymorph:conflicts-none"), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, listTop, Width, 20));
        }

        var fonts = new GroupFonts(
            CairoFont.WhiteSmallText().WithWeight(Cairo.FontWeight.Bold),
            CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center),
            CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center).WithColor(GuiStyle.ErrorTextColor));
        string[] names = StationNames;
        double y = listTop;
        int slot = 0;
        foreach (ConflictGroupData group in page)
        {
            ComposeGroup(composer, group, names, fonts, y, ref slot);
            y += GroupHeight(group);
        }

        ComposeFooter(composer, pages.Count, groups.Count, pageLine, bottom);
        composer.EndChildElements();

        SingleComposer?.Dispose();
        SingleComposer = composer.Compose();
        SingleComposer.GetTextInput("search")?.SetValue(_search, false);

        // A button that has nothing to do is greyed out and ignores clicks: no page before the first or after the
        // last, nothing to save, and nothing at all while the conflicts are still loading.
        SetEnabled("prev", !_loading && _page > 0);
        SetEnabled("next", !_loading && _page < pages.Count - 1);
        SetEnabled("rescan", !_loading);
        SetEnabled("reload", !_loading);
        SetEnabled("save", !_loading && _changed.Count > 0);
    }

    // The page's slots in order, each group's inputs and then its results, with each result's tooltip.
    private void FillInventory(List<ConflictGroupData> page)
    {
        _slotEntries.Clear();
        foreach (ConflictGroupData group in page)
        {
            _slotEntries.AddRange(group.Inputs.Select(_ => (ConflictEntryData?)null));
            _slotEntries.AddRange(group.Entries);
        }

        _inventory = new ChoiceInventory(Math.Max(1, _slotEntries.Count), capi);
        string keepOnly = Lang.Get("polymorph:conflicts-keep-only-tip");
        int fill = 0;
        foreach (ConflictGroupData group in page)
        {
            foreach (ConflictInputData input in group.Inputs)
            {
                _inventory[fill++].Itemstack = _stacks.TryGetValue(input, out ItemStack? stack) ? stack?.Clone() : null;
            }

            foreach (ConflictEntryData entry in group.Entries)
            {
                _inventory[fill].Itemstack = _stacks.TryGetValue(entry, out ItemStack? stack) ? stack?.Clone() : null;
                ((ChoiceSlot)_inventory[fill++]).Note = entry.Note + "\n" + entry.DenyId + "\n" + keepOnly;
            }
        }
    }

    // The window, its title bar, and the filters along the top.
    private GuiComposer ComposeToolbar(double bottom)
    {
        ElementBounds content = ElementBounds.Fixed(0, 0, Width, bottom + 25);
        ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        background.BothSizing = ElementSizing.FitToChildren;
        background.WithChildren(content);
        ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

        GuiComposer composer = capi.Gui.CreateCompo("polymorphconflicts", dialog)
            .AddShadedDialogBG(background)
            .AddDialogTitleBar(Lang.Get("polymorph:conflicts-title"), () => TryClose())
            .BeginChildElements(background)
            .AddDropDown(Stations, StationNames, _station, OnStation, ElementBounds.Fixed(0, 30, 160, 25), "station")
            .AddTextInput(ElementBounds.Fixed(170, 30, 200, 25), _ => { }, CairoFont.TextInput(), "search")
            .AddSmallButton(Lang.Get("polymorph:conflicts-find"), OnFind, ElementBounds.Fixed(380, 30, 70, 25))
            .AddDropDown(States, StateNames, _state, OnState, ElementBounds.Fixed(Width - 160, 30, 160, 25), "state");

        if (_openSettings != null)
        {
            composer.AddSmallButton(Lang.Get("polymorph:conflicts-settings"), () =>
            {
                _openSettings();
                return true;
            }, ElementBounds.Fixed(460, 30, 90, 25));
        }

        return composer;
    }

    private sealed record GroupFonts(CairoFont Header, CairoFont Allowed, CairoFont Denied);

    // One conflict: its station, what goes in laid out like the station, an arrow, and each result with its state.
    private void ComposeGroup(GuiComposer composer, ConflictGroupData group, string[] names, GroupFonts fonts, double y, ref int slot)
    {
        composer.AddStaticText(names[Math.Max(0, Array.IndexOf(Stations, group.Station))], fonts.Header, ElementBounds.Fixed(0, y, Width, 20));
        double top = y + HeaderHeight;

        int columns = Math.Max(1, group.InputColumns);
        int[] inputSlots = Enumerable.Range(slot, group.Inputs.Length).ToArray();
        composer.AddItemSlotGrid(_inventory, _ => { }, columns, inputSlots,
            ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, top, columns, InputRows(group)), "inputs" + slot);
        slot += group.Inputs.Length;

        double inputsWidth = columns * SlotPitch;
        composer.AddStaticCustomDraw(ElementBounds.Fixed(inputsWidth + 6, top + 14, ArrowWidth - 12, 22), DrawArrow);
        double left = ResultsLeft(group);
        int perRow = ResultsPerRow(group);
        for (int i = 0; i < group.Entries.Length; i++, slot++)
        {
            double cellX = left + (i % perRow) * CellWidth;
            double cellY = top + (i / perRow) * RowHeight(group);
            ElementBounds slotBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, cellX + (CellWidth - GuiElementPassiveItemSlot.unscaledSlotSize) / 2, cellY, 1, 1);
            composer.AddItemSlotGrid(_inventory, _ => { }, 1, new[] { slot }, slotBounds, "entry" + slot);
            bool isDenied = IsDenied(group.Entries[i]);
            composer.AddStaticText(Lang.Get(isDenied ? "polymorph:conflicts-denied" : "polymorph:conflicts-allowed"), isDenied ? fonts.Denied : fonts.Allowed,
                ElementBounds.Fixed(cellX, cellY + GuiElementPassiveItemSlot.unscaledSlotSize + 4, CellWidth, 16));

            // Barrel results say when they are made, in the same words as the barrel's choices.
            double sealHours = group.Entries[i].SealHours;
            if (sealHours >= 0)
            {
                string timing = sealHours > 0 ? BarrelChoiceSource.SealTime(capi, sealHours) : Lang.Get("polymorph:barrel-now");
                composer.AddStaticText(timing, fonts.Allowed, ElementBounds.Fixed(cellX, cellY + GuiElementPassiveItemSlot.unscaledSlotSize + 4 + TimingHeight, CellWidth, TimingHeight));
            }
        }
    }

    // The page line, the page buttons on the left, and the action buttons on the right.
    private void ComposeFooter(GuiComposer composer, int pageCount, int groupCount, double pageLine, double bottom)
    {
        composer
            .AddStaticText(Lang.Get("polymorph:conflicts-page", _page + 1, pageCount, groupCount), CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, pageLine, Width, 20))
            .AddSmallButton(Lang.Get("polymorph:conflicts-prev"), () => Turn(-1), ElementBounds.Fixed(0, bottom, 80, 25), EnumButtonStyle.Normal, "prev")
            .AddSmallButton(Lang.Get("polymorph:conflicts-next"), () => Turn(1), ElementBounds.Fixed(86, bottom, 80, 25), EnumButtonStyle.Normal, "next");

        // A button grows to fit its text, so the ones on the right are laid out from the right edge by their real width,
        // and a longer label or translation pushes the others left instead of covering them.
        double right = Width;
        AddRightButton(composer, Lang.Get("polymorph:conflicts-close"), () => TryClose(), 88, bottom, ref right, "close");
        AddRightButton(composer, Lang.Get("polymorph:conflicts-save", _changed.Count), OnSave, 90, bottom, ref right, "save");
        AddRightButton(composer, Lang.Get("polymorph:conflicts-reload"), OnReload, 90, bottom, ref right, "reload");
        AddRightButton(composer, Lang.Get("polymorph:conflicts-rescan"), OnRescan, 90, bottom, ref right, "rescan");
    }

    private void AddRightButton(GuiComposer composer, string text, ActionConsumable onClick, double minWidth, double y, ref double right, string key)
    {
        double width = Math.Max(minWidth, CairoFont.SmallButtonText().GetTextExtents(text).Width / RuntimeEnv.GUIScale + 8);
        right -= width;
        composer.AddSmallButton(text, onClick, ElementBounds.Fixed(right, y, width, 25), EnumButtonStyle.Normal, key);
        right -= 6;
    }

    private void SetEnabled(string key, bool enabled)
    {
        GuiElementTextButton? button = SingleComposer?.GetButton(key);
        if (button != null)
        {
            button.Enabled = enabled;
        }
    }

    // The game's own arrow, as on the quern and the firepit, scaled down to sit between the slots. A static draw gets
    // the whole window to draw on, so it first moves to its own place.
    private void DrawArrow(Cairo.Context ctx, Cairo.ImageSurface surface, ElementBounds bounds)
    {
        ctx.Save();
        Cairo.Matrix matrix = ctx.Matrix;
        matrix.Translate(bounds.drawX, bounds.drawY);
        matrix.Scale(GuiElement.scaled(0.25), GuiElement.scaled(0.25));
        ctx.Matrix = matrix;
        capi.Gui.Icons.DrawArrowRight(ctx, 2.0);
        ctx.Restore();
    }
}
