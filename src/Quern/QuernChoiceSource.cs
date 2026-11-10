using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Polymorph;

// The quern window's choice button.
internal sealed class QuernChoiceSource : BlockChoiceSource<BlockEntityQuern>
{
    public QuernChoiceSource(ICoreClientAPI capi, BlockEntityQuern quern) : base(capi, quern)
    {
    }

    public override bool Locked => QuernChoices.Locked(Entity);

    protected override string Signature()
    {
        return ChoiceSignature.Of(Entity.InputSlot);
    }

    protected override int CountMatches()
    {
        return QuernChoices.Options(Capi.World, Entity.InputSlot.Itemstack).Count;
    }

    protected override ChoicePanel BuildPanel(PolymorphMod mod)
    {
        return Panel(mod, Entity);
    }

    public static void Refresh(BlockEntityQuern quern)
    {
        RefreshOpen(quern, (mod, _) => Panel(mod, quern), QuernChoices.Locked);
    }

    private static ChoicePanel Panel(PolymorphMod mod, BlockEntityQuern quern)
    {
        List<GrindingProperties> options = QuernChoices.Options(quern.Api.World, quern.InputSlot.Itemstack);
        int active = QuernChoices.ActiveIndex(options, QuernChoices.ChoiceOf(quern));
        ItemStack?[] outputs = options.Select(QuernChoices.Output).ToArray();
        return new ChoicePanel(outputs, active, index =>
        {
            if (index != active && !QuernChoices.Locked(quern))
            {
                mod.SendQuernChoice(quern.Pos, QuernChoices.Key(options[index]));
            }
        });
    }
}
