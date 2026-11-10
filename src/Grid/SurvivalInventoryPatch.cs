using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace Polymorph;

[HarmonyPatch(typeof(GuiDialogInventory), "ComposeSurvivalInvDialog")]
public static class SurvivalInventoryPatch
{
    // Some mods, such as Overhaul Lib's legacy compat, build the inventory window themselves in a prefix that skips the
    // vanilla method, so the button is added to those prefixes too. Mods patch the window in their own start, so this
    // waits until the world has loaded; the window is built again each time it opens.
    public static void PatchReplacedWindows(Harmony harmony, ICoreClientAPI api)
    {
        api.Event.LevelFinalize += () => PatchReplacements(harmony, api);
    }

    private static void PatchReplacements(Harmony harmony, ICoreAPI api)
    {
        MethodInfo? original = AccessTools.Method(typeof(GuiDialogInventory), "ComposeSurvivalInvDialog");
        Patches? info = original == null ? null : Harmony.GetPatchInfo(original);
        if (info == null)
        {
            return;
        }

        foreach (Patch prefix in info.Prefixes)
        {
            MethodInfo method = prefix.PatchMethod;
            ParameterInfo[] parameters = method.GetParameters();
            // Only a prefix that can skip the vanilla method and gets the dialog first, which the button needs.
            if (prefix.owner == harmony.Id || method.ReturnType != typeof(bool)
                || parameters.Length == 0 || !typeof(GuiDialogInventory).IsAssignableFrom(parameters[0].ParameterType))
            {
                continue;
            }

            if (Harmony.GetPatchInfo(method)?.Transpilers.Any(patch => patch.owner == harmony.Id) == true)
            {
                continue;
            }

            try
            {
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(SurvivalInventoryPatch), nameof(Transpiler)));
                api.Logger.Notification("Polymorph added the choice button to the inventory window that {0} builds.", prefix.owner);
            }
            catch (Exception exception)
            {
                api.Logger.Warning("Polymorph could not add the choice button to the inventory window that {0} builds: {1}", prefix.owner, exception.Message);
            }
        }
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        return ComposeHook.BeforeCompose(instructions, typeof(SurvivalInventoryPatch), nameof(AddChoiceButton), "the survival inventory dialog");
    }

    private static GuiComposer AddChoiceButton(GuiComposer composer, GuiDialogInventory dialog)
    {
        if (dialog.craftingInvAccess() is not InventoryCraftingGrid)
        {
            return composer;
        }

        GuiElementItemSlotGrid? output = composer.GetSlotGrid("outputslot");
        if (output == null || dialog.capiAccess() is not ICoreClientAPI capi)
        {
            return composer;
        }

        PolymorphMod? mod = PolymorphMod.Of(capi);
        if (mod == null)
        {
            return composer;
        }

        PolymorphChoiceButton.AddTo(composer, capi, PolymorphChoiceButton.BoundsBeside(output.Bounds), mod.GridChoices);
        return composer;
    }
}

