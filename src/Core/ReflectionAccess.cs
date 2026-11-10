using System;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace Polymorph;

internal static class CraftingGridAccess
{
    private static readonly FieldInfo SlotsField = AccessTools.Field(typeof(InventoryCraftingGrid), "slots");
    private static readonly FieldInfo GridSizeField = AccessTools.Field(typeof(InventoryCraftingGrid), "GridSize");
    private static readonly FieldInfo GridSizeSquaredField = AccessTools.Field(typeof(InventoryCraftingGrid), "GridSizeSq");
    private static readonly FieldInfo OutputSlotField = AccessTools.Field(typeof(InventoryCraftingGrid), "outputSlot");
    private static readonly FieldInfo PlayerUidField = AccessTools.Field(typeof(InventoryBasePlayer), "playerUID");
    private static readonly MethodInfo FoundMatchMethod = AccessTools.Method(typeof(InventoryCraftingGrid), "FoundMatch");
    private static readonly MethodInfo FindMatchingRecipeMethod = AccessTools.Method(typeof(InventoryCraftingGrid), "FindMatchingRecipe");

    public static ItemSlot[] Slots(InventoryCraftingGrid grid)
    {
        return (ItemSlot[])SlotsField.GetValue(grid)!;
    }

    public static int GridSize(InventoryCraftingGrid grid)
    {
        return (int)GridSizeField.GetValue(grid)!;
    }

    public static int GridSizeSquared(InventoryCraftingGrid grid)
    {
        return (int)GridSizeSquaredField.GetValue(grid)!;
    }

    public static ItemSlot OutputSlot(InventoryCraftingGrid grid)
    {
        return (ItemSlot)OutputSlotField.GetValue(grid)!;
    }

    public static string? PlayerUid(InventoryCraftingGrid grid)
    {
        return (string?)PlayerUidField.GetValue(grid);
    }

    public static void FoundMatch(InventoryCraftingGrid grid, GridRecipe recipe)
    {
        FoundMatchMethod.Invoke(grid, new object[] { recipe });
    }

    public static void FindMatchingRecipe(InventoryCraftingGrid grid)
    {
        FindMatchingRecipeMethod.Invoke(grid, Array.Empty<object>());
    }
}

// Fast field access, made once. FieldRefAccess throws when a game update renamed the field, so that is caught here: the
// access then gives null, and the button that needed it is left out, as when the window has no slot for it.
internal static class DialogAccess
{
    private static readonly AccessTools.FieldRef<GuiDialogInventory, IInventory>? CraftingInv = TryFieldRef<GuiDialogInventory, IInventory>("craftingInv");
    private static readonly AccessTools.FieldRef<GuiDialog, ICoreClientAPI>? Capi = TryFieldRef<GuiDialog, ICoreClientAPI>("capi");

    public static IInventory? craftingInvAccess(this GuiDialogInventory dialog)
    {
        return CraftingInv?.Invoke(dialog);
    }

    public static ICoreClientAPI? capiAccess(this GuiDialog dialog)
    {
        return Capi?.Invoke(dialog);
    }

    private static AccessTools.FieldRef<TObject, TField>? TryFieldRef<TObject, TField>(string field) where TObject : class
    {
        try
        {
            return AccessTools.FieldRefAccess<TObject, TField>(field);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
