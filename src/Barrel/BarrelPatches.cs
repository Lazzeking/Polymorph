using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Polymorph;

// Where the barrel choices hook into the game: its recipe search, who is using it, saving its choices, and its window.

[HarmonyPatchCategory(BarrelChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityBarrel), "FindMatchingRecipe", new[] { typeof(IPlayer) })]
public static class BarrelRecipeMatchPatch
{
    public static bool Prefix(BlockEntityBarrel __instance, IPlayer byPlayer)
    {
        return BarrelChoices.Resolve(__instance, byPlayer);
    }
}

// The player the barrel is reacting to: pouring into it with a bucket happens in the block's interaction, before the
// barrel knows who did it, and items moved in its window arrive as a client packet. The player is the second argument
// of one and the first of the other, so it is found by its type.
[HarmonyPatchCategory(BarrelChoices.PatchCategory)]
[HarmonyPatch]
public static class BarrelActorPatch
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(BlockBarrel), nameof(BlockBarrel.OnBlockInteractStart));
        yield return AccessTools.DeclaredMethod(typeof(BlockEntityBarrel), nameof(BlockEntityBarrel.OnReceivedClientPacket));
    }

    public static void Prefix(object[] __args)
    {
        BarrelChoices.SetActor(__args.OfType<IPlayer>().FirstOrDefault());
    }

    public static void Finalizer()
    {
        BarrelChoices.SetActor(null);
    }
}

[HarmonyPatchCategory(BarrelChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityBarrel), nameof(BlockEntityBarrel.ToTreeAttributes))]
public static class BarrelSavePatch
{
    public static void Postfix(BlockEntityBarrel __instance, ITreeAttribute tree)
    {
        BarrelChoices.Save(__instance, tree);
    }
}

// Read before the barrel loads, because loading ends with the barrel looking for its recipe.
[HarmonyPatchCategory(BarrelChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityBarrel), nameof(BlockEntityBarrel.FromTreeAttributes))]
public static class BarrelLoadPatch
{
    public static void Prefix(BlockEntityBarrel __instance, ITreeAttribute tree)
    {
        BarrelChoices.Load(__instance, tree);
    }

    public static void Postfix(BlockEntityBarrel __instance)
    {
        BarrelChoiceSource.Refresh(__instance);
    }
}

// The contents text says when the barrel is waiting for a choice.
[HarmonyPatchCategory(BarrelChoices.PatchCategory)]
[HarmonyPatch(typeof(GuiDialogBarrel), "getContentsText")]
public static class BarrelContentsTextPatch
{
    public static void Postfix(GuiDialogBarrel __instance, ref string __result)
    {
        if (__instance.capiAccess() is ICoreClientAPI capi
            && capi.World.BlockAccessor.GetBlockEntity(__instance.BlockEntityPosition) is BlockEntityBarrel barrel
            && BarrelChoices.Waiting(barrel))
        {
            __result += "\n\n" + Lang.Get("polymorph:barrel-choose");
        }
    }
}

[HarmonyPatchCategory(BarrelChoices.PatchCategory)]
[HarmonyPatch(typeof(GuiDialogBarrel), "SetupDialog")]
public static class BarrelDialogPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        return ComposeHook.BeforeCompose(instructions, typeof(BarrelDialogPatch), nameof(AddChoiceButton), "the barrel dialog");
    }

    // Smaller than on other windows: the liquid bar starts about 50 to the right of the input slot.
    private const double ButtonSize = 30;

    // Beside the input slot, before the liquid bar.
    private static GuiComposer AddChoiceButton(GuiComposer composer, GuiDialogBarrel dialog)
    {
        GuiElementItemSlotGrid? input = composer.GetSlotGrid("inputSlot");
        if (input == null || dialog.capiAccess() is not ICoreClientAPI capi)
        {
            return composer;
        }

        if (capi.World.BlockAccessor.GetBlockEntity(dialog.BlockEntityPosition) is not BlockEntityBarrel barrel)
        {
            return composer;
        }

        var source = new BarrelChoiceSource(capi, barrel);
        // The barrel's slot bounds are 10 taller than the slot itself, so the button is centered on the 48 high slot.
        ElementBounds slot = input.Bounds;
        ElementBounds bounds = ElementBounds.FixedSize(ButtonSize, ButtonSize);
        bounds.Alignment = slot.Alignment;
        bounds.ParentBounds = slot.ParentBounds;
        bounds.fixedX = slot.fixedX + GuiElementPassiveItemSlot.unscaledSlotSize + 4;
        bounds.fixedY = slot.fixedY + (GuiElementPassiveItemSlot.unscaledSlotSize - ButtonSize) / 2;
        source.Button = PolymorphChoiceButton.AddTo(composer, capi, bounds, source);
        BarrelChoiceSource.Remember(barrel, source);
        return composer;
    }
}
