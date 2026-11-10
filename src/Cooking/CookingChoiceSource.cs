using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Polymorph;

// The firepit window's choice button.
internal sealed class CookingChoiceSource : BlockChoiceSource<BlockEntityFirepit>
{
    public CookingChoiceSource(ICoreClientAPI capi, BlockEntityFirepit firepit) : base(capi, firepit)
    {
    }

    public override bool Locked => CookingChoices.Locked(Entity);

    public override string LockedLangKey => "polymorph:result-locked-cooking";

    // The pot and its ingredients.
    protected override string Signature()
    {
        return Entity.Inventory is ISlotProvider slots ? ChoiceSignature.Of(slots.Slots.Prepend(Entity.inputSlot)) : "";
    }

    protected override int CountMatches()
    {
        return CookingChoices.Matches(Entity).Count;
    }

    protected override ChoicePanel BuildPanel(PolymorphMod mod)
    {
        return Panel(mod, Entity);
    }

    public static void Refresh(BlockEntityFirepit firepit)
    {
        RefreshOpen(firepit, (mod, _) => Panel(mod, firepit), CookingChoices.Locked);
    }

    private static ChoicePanel Panel(PolymorphMod mod, BlockEntityFirepit firepit)
    {
        List<(CookingRecipe Recipe, int Servings)> matches = CookingChoices.Matches(firepit);
        int active = CookingChoices.ActiveIndex(matches, CookingChoices.ChoiceOf(firepit));
        var outputs = new ItemStack?[matches.Count];
        if (firepit.inputSlot.Itemstack?.Collectible is BlockCookingContainer pot && firepit.Inventory is ISlotProvider slots)
        {
            ItemStack[] stacks = pot.GetCookingStacks(slots);
            for (int i = 0; i < matches.Count; i++)
            {
                outputs[i] = CookingChoices.Preview(firepit.Api.World, pot, stacks, matches[i].Recipe, matches[i].Servings);
            }
        }

        return new ChoicePanel(outputs, active, index =>
        {
            if (index != active && !CookingChoices.Locked(firepit))
            {
                mod.SendCookingChoice(firepit.Pos, CookingChoices.Key(matches[index].Recipe));
            }
        });
    }
}
