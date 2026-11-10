using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Polymorph;

// The barrel window's choice button, and the panel that opens on its own when the server asks a player to choose.
internal sealed class BarrelChoiceSource : BlockChoiceSource<BlockEntityBarrel>
{
    // The button of each barrel's window, so a request from the server can open the panel there.
    private static readonly ConditionalWeakTable<BlockEntityBarrel, BarrelChoiceSource> Sources = new();

    public BarrelChoiceSource(ICoreClientAPI capi, BlockEntityBarrel barrel) : base(capi, barrel)
    {
    }

    public PolymorphChoiceButton? Button { get; set; }

    public override bool Locked => Entity.Sealed;

    // The barrel's button sits beside its input slot, so the panel opens beside it.
    protected override bool Below => false;

    public static void Remember(BlockEntityBarrel barrel, BarrelChoiceSource source)
    {
        Sources.AddOrUpdate(barrel, source);
    }

    protected override string Signature()
    {
        return ChoiceSignature.Of(new[] { Entity.Inventory[0], Entity.Inventory[1] });
    }

    protected override int CountMatches()
    {
        return BarrelChoices.Matches(Entity, Capi.World.Player).Count;
    }

    protected override ChoicePanel BuildPanel(PolymorphMod mod)
    {
        return Panel(mod, Capi, Entity);
    }

    // The server asked this player to choose, for example after they poured into the barrel without opening it.
    public static void Ask(ICoreClientAPI capi, BlockPos pos)
    {
        if (PolymorphMod.Of(capi) is not PolymorphMod mod
            || capi.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityBarrel barrel
            || mod.ChoicesOpenFor(barrel))
        {
            return;
        }

        // With the barrel window open, the panel opens at its button, as if it was clicked.
        if (BarrelChoices.WindowOpen(barrel) && Sources.TryGetValue(barrel, out BarrelChoiceSource? source) && source.Button != null)
        {
            source.Button.OpenChoices();
            return;
        }

        ChoicePanel panel = Panel(mod, capi, barrel);
        if (panel.Outputs.Count < 2)
        {
            return;
        }

        // Otherwise it opens on its own in the middle of the screen, freeing the mouse so a result can be clicked.
        var middle = new ChoiceAnchor(capi.Render.FrameWidth / 2.0, capi.Render.FrameHeight / 2.0, 0, 0);
        mod.ToggleChoiceDialog(middle, panel, barrel, below: true, standalone: true, caption: Lang.Get("polymorph:choose-result"));
    }

    public static void Refresh(BlockEntityBarrel barrel)
    {
        RefreshOpen(barrel, (mod, capi) => Panel(mod, capi, barrel), entity => entity.Sealed);
    }

    // Each result says under it whether it is made now or after sealing, and its tooltip says it in full.
    private static ChoicePanel Panel(PolymorphMod mod, ICoreClientAPI capi, BlockEntityBarrel barrel)
    {
        List<(BarrelRecipe Recipe, int OutSize)> matches = BarrelChoices.Matches(barrel, capi.World.Player);
        string? key = matches.Count < 2 ? null : BarrelChoices.ChoiceOf(barrel, BarrelChoices.GroupKey(matches));
        int active = key == null ? -1 : matches.FindIndex(match => BarrelChoices.Key(match.Recipe) == key);
        ItemStack?[] outputs = matches.Select(match => Output(match.Recipe, match.OutSize)).ToArray();
        string?[] labels = matches.Select(match => match.Recipe.SealHours > 0 ? SealTime(capi, match.Recipe.SealHours) : Lang.Get("polymorph:barrel-now")).ToArray();
        string?[] notes = matches.Select(match => match.Recipe.SealHours > 0
            ? Lang.Get("polymorph:barrel-sealed-note", SealTime(capi, match.Recipe.SealHours))
            : Lang.Get("polymorph:barrel-now-note")).ToArray();
        return new ChoicePanel(outputs, active, index =>
        {
            // Sent even for the result already marked: for an instant recipe, picking it is what makes the barrel craft.
            if (!barrel.Sealed)
            {
                mod.SendBarrelChoice(barrel.Pos, BarrelChoices.Key(matches[index].Recipe));
            }
        }, labels, notes);
    }

    // The same wording the barrel window uses for its seal time.
    internal static string SealTime(ICoreClientAPI capi, double hours)
    {
        return hours > 24
            ? Lang.Get("{0} days", Math.Round(hours / capi.World.Calendar.HoursPerDay, 1))
            : Lang.Get("{0} hours", hours);
    }

    private static ItemStack? Output(BarrelRecipe recipe, int outSize)
    {
        ItemStack? output = recipe.RecipeOutput.ResolvedItemStack?.Clone();
        if (output != null && outSize > 0)
        {
            output.StackSize = outSize;
        }

        return output;
    }
}
