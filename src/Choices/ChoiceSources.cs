using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Polymorph;

// Where the choice button is on screen, in render pixels. The result panel opens beside it or under it.
public readonly record struct ChoiceAnchor(double X, double Y, double Width, double Height)
{
    public static ChoiceAnchor Of(ElementBounds bounds)
    {
        return new ChoiceAnchor(bounds.renderX, bounds.renderY, bounds.OuterWidth, bounds.OuterHeight);
    }

    public bool Contains(int x, int y)
    {
        return x >= X && x < X + Width && y >= Y && y < Y + Height;
    }
}

// What a result panel shows: each result, the one in use (or -1), and what a click on one does. Labels go under each
// result, and notes are added to its tooltip, for example when a barrel makes it.
public sealed record ChoicePanel(
    IReadOnlyList<ItemStack?> Outputs,
    int Active,
    Action<int> OnSelected,
    IReadOnlyList<string?>? Labels = null,
    IReadOnlyList<string?>? Notes = null);

// The choice button of a block's window: the quern, the firepit or the barrel. The button asks every frame whether there
// is anything to choose, so the matches are only counted again when the block's contents, the denylist or the
// settings change.
internal abstract class BlockChoiceSource<TEntity> : IPolymorphChoices where TEntity : BlockEntity
{
    private string? _signature;
    private int _count;

    protected BlockChoiceSource(ICoreClientAPI capi, TEntity entity)
    {
        Capi = capi;
        Entity = entity;
    }

    protected ICoreClientAPI Capi { get; }

    protected TEntity Entity { get; }

    public bool HasAlternatives
    {
        get
        {
            string signature = (PolymorphMod.Of(Capi)?.ChoicesVersion ?? 0) + "|" + Signature();
            if (signature != _signature)
            {
                _signature = signature;
                _count = CountMatches();
            }

            return _count > 1;
        }
    }

    public abstract bool Locked { get; }

    public virtual string LockedLangKey => "polymorph:result-locked";

    // True when the panel opens under the button, for a button that sits between two slots.
    protected virtual bool Below => true;

    public void ToggleChoices(ChoiceAnchor anchor)
    {
        if (PolymorphMod.Of(Capi) is PolymorphMod mod)
        {
            mod.ToggleChoiceDialog(anchor, BuildPanel(mod), Entity, below: Below);
        }
    }

    // What the block holds, so a change to it counts the matches again.
    protected abstract string Signature();

    protected abstract int CountMatches();

    protected abstract ChoicePanel BuildPanel(PolymorphMod mod);

    // Shows the open result panel of this block as it is now, or closes it when there is nothing left to pick.
    protected static void RefreshOpen(TEntity entity, System.Func<PolymorphMod, ICoreClientAPI, ChoicePanel> build, System.Func<TEntity, bool> locked)
    {
        if (entity.Api is not ICoreClientAPI capi || PolymorphMod.Of(capi) is not PolymorphMod mod || !mod.ChoicesOpenFor(entity))
        {
            return;
        }

        ChoicePanel panel = build(mod, capi);
        if (panel.Outputs.Count < 2 || locked(entity))
        {
            mod.CloseChoicesFor(entity);
            return;
        }

        mod.RefreshChoicesFor(entity, panel);
    }
}

// The crafting grid's button. The matches live on PolymorphMod, which works them out each time the grid changes.
internal sealed class GridChoiceSource : IPolymorphChoices
{
    private readonly PolymorphMod _mod;

    public GridChoiceSource(PolymorphMod mod)
    {
        _mod = mod;
    }

    public bool HasAlternatives => _mod.HasGridAlternatives;

    public bool Locked => false;

    public void ToggleChoices(ChoiceAnchor anchor)
    {
        _mod.ToggleGridChoices(anchor);
    }
}

// A short text of what some slots hold, to tell when it changed.
internal static class ChoiceSignature
{
    public static string Of(params ItemSlot[] slots)
    {
        return Of((IEnumerable<ItemSlot>)slots);
    }

    public static string Of(IEnumerable<ItemSlot> slots)
    {
        return string.Join("|", slots.Select(slot => slot.Itemstack == null ? "-" : slot.Itemstack.Collectible.Code + " x" + slot.Itemstack.StackSize));
    }
}
