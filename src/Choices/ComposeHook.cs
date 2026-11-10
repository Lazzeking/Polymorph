using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;

namespace Polymorph;

internal static class ComposeHook
{
    // Calls hook(composer, this) on the composer just before its Compose(bool) call. The hook returns the composer.
    internal static IEnumerable<CodeInstruction> BeforeCompose(IEnumerable<CodeInstruction> instructions, Type hookType, string hookName, string where)
    {
        MethodInfo compose = AccessTools.Method(typeof(GuiComposer), "Compose", new[] { typeof(bool) });
        CodeInstruction[] codes = instructions.ToArray();
        bool injected = false;
        for (int i = 0; i < codes.Length; i++)
        {
            if (!injected && i + 1 < codes.Length && codes[i + 1].Calls(compose))
            {
                yield return CodeInstruction.LoadArgument(0);
                yield return CodeInstruction.Call(hookType, hookName);
                injected = true;
            }

            yield return codes[i];
        }

        if (!injected)
        {
            throw new InvalidOperationException("Polymorph could not find GuiComposer.Compose in " + where + ".");
        }
    }
}
