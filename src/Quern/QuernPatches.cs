using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Polymorph;

// Where the quern choices hook into the game: grinding results, the tooltip, saving its choice, and its window.

// While the handbook builds a page, the answer comes from GrindingHandbook.
[HarmonyPatchCategory(QuernChoices.HandbookPatchCategory)]
[HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetGrindingProperties))]
public static class GrindingPropertiesPatch
{
    public static void Postfix(IWorldAccessor world, ItemStack itemstack, ref GrindingProperties? __result)
    {
        if (world != null && GrindingHandbook.Current != GrindingHandbook.Mode.None)
        {
            __result = GrindingHandbook.Resolve(world, itemstack, __result);
        }
    }
}

// Rewrites the vanilla "When ground" line to the first allowed result and how many more there are.
[HarmonyPatchCategory(QuernChoices.PatchCategory)]
[HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetHeldItemInfo))]
public static class GrindingTooltipPatch
{
    private const string VanillaLine = "When ground: Turns into {0}x {1}";

    public static void Postfix(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world)
    {
        ItemStack? stack = inSlot?.Itemstack;
        if (stack == null || world == null)
        {
            return;
        }

        ItemStack? native = stack.Collectible.GetGrindingProperties(world, stack)?.GroundStack?.ResolvedItemstack;
        if (native == null)
        {
            return;
        }

        string vanilla = Lang.Get(VanillaLine, native.StackSize, native.GetName());
        List<GrindingProperties> options = QuernChoices.Options(world, stack);
        ItemStack? first = options.Count == 0 ? null : QuernChoices.Output(options[0]);
        string line = first == null
            ? ""
            : options.Count > 1
                ? Lang.Get("polymorph:ground-into-more", first.StackSize, first.GetName(), options.Count - 1)
                : Lang.Get(VanillaLine, first.StackSize, first.GetName());
        if (line == vanilla)
        {
            return;
        }

        dsc.Replace(vanilla + Environment.NewLine, line.Length == 0 ? "" : line + Environment.NewLine);
    }
}

// Picks the quern's chosen result, or the first allowed one. Nothing grinds when every result is denied.
[HarmonyPatchCategory(QuernChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityQuern), nameof(BlockEntityQuern.InputGrindProps), MethodType.Getter)]
public static class QuernGrindPropsPatch
{
    public static void Postfix(BlockEntityQuern __instance, ref GrindingProperties? __result)
    {
        if (__result == null || __instance.Api == null)
        {
            return;
        }

        List<GrindingProperties> options = QuernChoices.Options(__instance.Api.World, __instance.InputSlot.Itemstack);
        if (options.Count == 0)
        {
            __result = null;
            return;
        }

        string? key = QuernChoices.ChoiceOf(__instance);
        __result = (key == null ? null : options.Find(option => QuernChoices.Key(option) == key)) ?? options[0];
    }
}

[HarmonyPatchCategory(QuernChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityQuern), nameof(BlockEntityQuern.ToTreeAttributes))]
public static class QuernSavePatch
{
    public static void Postfix(BlockEntityQuern __instance, ITreeAttribute tree)
    {
        string? key = QuernChoices.ChoiceOf(__instance);
        if (key != null)
        {
            tree.SetString(QuernChoices.TreeKey, key);
        }
    }
}

// Every server update of the quern lands here on the client, so an open result panel is refreshed from it.
[HarmonyPatchCategory(QuernChoices.PatchCategory)]
[HarmonyPatch(typeof(BlockEntityQuern), nameof(BlockEntityQuern.FromTreeAttributes))]
public static class QuernLoadPatch
{
    public static void Postfix(BlockEntityQuern __instance, ITreeAttribute tree)
    {
        QuernChoices.SetChoice(__instance, tree.GetString(QuernChoices.TreeKey));
        QuernChoiceSource.Refresh(__instance);
    }
}

[HarmonyPatchCategory(QuernChoices.PatchCategory)]
[HarmonyPatch(typeof(GuiDialogBlockEntityQuern), "SetupDialog")]
public static class QuernDialogPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        return ComposeHook.BeforeCompose(instructions, typeof(QuernDialogPatch), nameof(AddChoiceButton), "the quern dialog");
    }

    private static GuiComposer AddChoiceButton(GuiComposer composer, GuiDialogBlockEntityQuern dialog)
    {
        GuiElementItemSlotGrid? input = composer.GetSlotGrid("inputSlot");
        GuiElementItemSlotGrid? output = composer.GetSlotGrid("outputslot");
        if (input == null || output == null || dialog.capiAccess() is not ICoreClientAPI capi || !QuernChoices.AnyExtras(capi.World))
        {
            return composer;
        }

        if (capi.World.BlockAccessor.GetBlockEntity(dialog.BlockEntityPosition) is not BlockEntityQuern quern)
        {
            return composer;
        }

        PolymorphChoiceButton.AddTo(composer, capi, PolymorphChoiceButton.BoundsBetween(input.Bounds, output.Bounds), new QuernChoiceSource(capi, quern));
        return composer;
    }
}
