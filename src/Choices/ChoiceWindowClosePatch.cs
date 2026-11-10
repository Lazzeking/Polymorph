using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace Polymorph;

// A window with a choice button closes its result panel with it: the survival inventory, the quern and the firepit. These
// patches go in their own category, so if a game update changes one of the windows, only this is lost and the panel then
// closes with Escape or a click outside instead.
[HarmonyPatchCategory(PatchCategory)]
[HarmonyPatch]
public static class ChoiceWindowClosePatch
{
    public const string PatchCategory = "polymorph-window-close";

    public static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(GuiDialogInventory), nameof(GuiDialogInventory.OnGuiClosed));
        yield return AccessTools.DeclaredMethod(typeof(GuiDialogBlockEntityQuern), nameof(GuiDialogBlockEntityQuern.OnGuiClosed));
        yield return AccessTools.DeclaredMethod(typeof(GuiDialogBlockEntityFirepit), nameof(GuiDialogBlockEntityFirepit.OnGuiClosed));
    }

    public static void Postfix(GuiDialog __instance)
    {
        if (__instance.capiAccess() is ICoreClientAPI capi)
        {
            PolymorphMod.Of(capi)?.CloseChoices();
        }
    }
}
