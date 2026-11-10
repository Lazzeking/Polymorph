using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Polymorph;

// Where the cooking choices hook into the game: the pot's recipe search, the firepit it is in, saving its choice, and its window.

[HarmonyPatchCategory(CookingChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockCookingContainer), nameof(BlockCookingContainer.GetMatchingCookingRecipe))]
public static class CookingRecipeMatchPatch
{
    public static void Postfix(BlockCookingContainer __instance, IWorldAccessor world, ItemStack[] stacks, ref CookingRecipe? __result, ref int quantityServings)
    {
        CookingChoices.Choose(__instance, world, stacks, ref __result, ref quantityServings);
    }
}

// The three places that ask for the pot's recipe, each told which firepit it is about. All three take the world and
// the slot provider under the same names.
[HarmonyPatchCategory(CookingChoices.PatchCategory)]
[HarmonyPatch]
public static class CookingFirepitScopePatch
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(BlockCookingContainer), nameof(BlockCookingContainer.CanSmelt));
        yield return AccessTools.Method(typeof(BlockCookingContainer), nameof(BlockCookingContainer.DoSmelt));
        yield return AccessTools.Method(typeof(BlockCookingContainer), nameof(BlockCookingContainer.GetOutputText));
    }

    public static void Prefix(IWorldAccessor world, ISlotProvider cookingSlotsProvider)
    {
        CookingChoices.Begin(world, cookingSlotsProvider);
    }

    public static void Finalizer()
    {
        CookingChoices.End();
    }
}

[HarmonyPatchCategory(CookingChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityFirepit), nameof(BlockEntityFirepit.ToTreeAttributes))]
public static class FirepitSavePatch
{
    public static void Postfix(BlockEntityFirepit __instance, ITreeAttribute tree)
    {
        string? key = CookingChoices.ChoiceOf(__instance);
        if (key != null)
        {
            tree.SetString(CookingChoices.TreeKey, key);
        }
    }
}

// The choice is read before the firepit loads, because on the client loading also works out the dialog's output text.
[HarmonyPatchCategory(CookingChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityFirepit), nameof(BlockEntityFirepit.FromTreeAttributes))]
public static class FirepitLoadPatch
{
    public static void Prefix(BlockEntityFirepit __instance, ITreeAttribute tree, out bool __state)
    {
        string? key = tree.GetString(CookingChoices.TreeKey);
        __state = key != CookingChoices.ChoiceOf(__instance);
        CookingChoices.SetChoice(__instance, key);
    }

    public static void Postfix(BlockEntityFirepit __instance, GuiDialogBlockEntityFirepit? ___clientDialog, bool __state)
    {
        if (__state && ___clientDialog?.IsOpened() == true && __instance.Api is ICoreClientAPI capi)
        {
            CookingChoices.Redraw(capi, ___clientDialog);
        }

        CookingChoiceSource.Refresh(__instance);
    }
}

[HarmonyPatchCategory(CookingChoices.PatchCategory)]
[HarmonyPatch(typeof(GuiDialogBlockEntityFirepit), "SetupDialog")]
public static class FirepitDialogPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        return ComposeHook.BeforeCompose(instructions, typeof(FirepitDialogPatch), nameof(AddChoiceButton), "the firepit dialog");
    }

    private static GuiComposer AddChoiceButton(GuiComposer composer, GuiDialogBlockEntityFirepit dialog)
    {
        GuiElementItemSlotGrid? input = composer.GetSlotGrid("oreslot");
        GuiElementItemSlotGrid? output = composer.GetSlotGrid("outputslot");
        if (input == null || output == null || dialog.capiAccess() is not ICoreClientAPI capi)
        {
            return composer;
        }

        if (capi.World.BlockAccessor.GetBlockEntity(dialog.BlockEntityPosition) is not BlockEntityFirepit firepit)
        {
            return composer;
        }

        PolymorphChoiceButton.AddTo(composer, capi, PolymorphChoiceButton.BoundsBetween(input.Bounds, output.Bounds), new CookingChoiceSource(capi, firepit));
        return composer;
    }
}
