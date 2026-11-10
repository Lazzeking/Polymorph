using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Polymorph;

// The public members of Polymorph 3.0.0 that later versions changed, kept so a mod compiled against 3.0.0 still loads
// and works. Each one forwards to its replacement; new code uses the replacement named in its Obsolete message.
public partial class PolymorphMod : IPolymorphChoices
{
    [Obsolete("Use ToggleChoiceDialog(ChoiceAnchor, ChoicePanel, ...) instead.")]
    public void ToggleChoiceDialog(double renderX, double renderY, double outerWidth, double outerHeight, IReadOnlyList<ItemStack?> outputs, int active, Action<int> onSelected, object owner, bool below = false, bool standalone = false, string? caption = null, IReadOnlyList<string?>? labels = null, IReadOnlyList<string?>? notes = null)
    {
        ToggleChoiceDialog(new ChoiceAnchor(renderX, renderY, outerWidth, outerHeight), new ChoicePanel(outputs, active, onSelected, labels, notes), owner, below, standalone, caption);
    }

    [Obsolete("Use RefreshChoicesFor(object, ChoicePanel) instead.")]
    public void RefreshChoicesFor(object owner, IReadOnlyList<ItemStack?> outputs, int active, Action<int> onSelected, IReadOnlyList<string?>? labels = null, IReadOnlyList<string?>? notes = null)
    {
        RefreshChoicesFor(owner, new ChoicePanel(outputs, active, onSelected, labels, notes));
    }

    // In 3.0.0 the mod system itself was the crafting grid's choice source.
    [Obsolete("The crafting grid's choices are a GridChoiceSource now.")]
    public bool HasAlternatives => HasGridAlternatives;

    [Obsolete("The crafting grid's choices are a GridChoiceSource now.")]
    public bool Locked => false;

    [Obsolete("The crafting grid's choices are a GridChoiceSource now.")]
    public void ToggleChoices(double renderX, double renderY, double outerWidth, double outerHeight)
    {
        ToggleGridChoices(new ChoiceAnchor(renderX, renderY, outerWidth, outerHeight));
    }

    // cooking:<recipe code>, for any pot.
    [Obsolete("Use IsDenied(CookingRecipe, ItemStack[]) instead, which also knows lines for one pot of ingredients.")]
    public bool IsDenied(CookingRecipe recipe)
    {
        return _denied.Count > 0 && _denied.Contains(CookingConflicts.DenyId(recipe));
    }
}

public sealed partial class PolymorphChoiceDialog
{
    [Obsolete("Use Open(ChoiceAnchor, ChoicePanel, ...) instead.")]
    public void Open(double renderX, double renderY, double outerWidth, double outerHeight, IReadOnlyList<ItemStack?> outputs, int active, Action<int> onSelected, object owner, bool below = false, bool standalone = false, string? caption = null, IReadOnlyList<string?>? labels = null, IReadOnlyList<string?>? notes = null)
    {
        Open(new ChoiceAnchor(renderX, renderY, outerWidth, outerHeight), new ChoicePanel(outputs, active, onSelected, labels, notes), owner, below, standalone, caption);
    }

    [Obsolete("Use Refresh(ChoicePanel) instead.")]
    public void Refresh(IReadOnlyList<ItemStack?> outputs, int active, Action<int> onSelected, IReadOnlyList<string?>? labels = null, IReadOnlyList<string?>? notes = null)
    {
        Refresh(new ChoicePanel(outputs, active, onSelected, labels, notes));
    }
}

public static partial class QuernChoices
{
    [Obsolete("Moved to Stacks.Of.")]
    public static ItemStack StackOf(CollectibleObject collectible)
    {
        return Stacks.Of(collectible);
    }
}

public static partial class BarrelChoices
{
    [Obsolete("Use Matches(barrel, player) for the allowed matches.")]
    public static List<(BarrelRecipe Recipe, int OutSize)> Matches(BlockEntityBarrel barrel, IPlayer? player, bool withDenied)
    {
        return withDenied ? AllMatches(barrel, player) : Matches(barrel, player);
    }
}
