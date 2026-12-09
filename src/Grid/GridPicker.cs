using Vintagestory.API.Common;

namespace Polymorph;

// Handbook & Craft Opt has its own crafting grid recipe picker, and two pickers on one grid cannot both win. The
// world config key gridRecipePicker, agreed with its author, says which one runs. Only Polymorph's worldconfig.json
// declares it (with its texts in assets/game/lang/worldconfig-*.json), so /worldconfig can set it and it shows up when
// creating or editing a world; the other mod only reads it. That covers the one case where it needs setting, both mods
// installed, and lists it once. Only the server's value counts: clients get the world config when they join, so a
// change needs a rejoin.
internal static class GridPicker
{
    public const string ConfigKey = "gridRecipePicker";
    public const string Auto = "auto";
    public const string Polymorph = "polymorph";
    public const string HandbookOpt = "handbookopt";
    public const string None = "none";

    private const string HandbookOptModId = "handbookopt";

    // Written by Handbook & Craft Opt 2.5.2-dev.4 before the values were final; read as auto.
    private const string LegacyNotChosen = "notchoosen";

    // Auto: whichever picker is installed, and neither while both are, until an admin picks one. A picker that is set
    // but no longer installed hands the grid to the other one. A value neither mod knows turns both off, the same way
    // the other mod reads it.
    public static string Owner(ICoreAPI api)
    {
        bool hasHandbookOpt = api.ModLoader.IsModEnabled(HandbookOptModId);
        return Value(api) switch
        {
            Auto => hasHandbookOpt ? None : Polymorph,
            Polymorph => Polymorph,
            HandbookOpt => hasHandbookOpt ? HandbookOpt : Polymorph,
            None => None,
            _ => None
        };
    }

    public static bool OwnsGrid(ICoreAPI api)
    {
        return Owner(api) == Polymorph;
    }

    // Both pickers are off only because nobody picked one yet, or the value is one neither mod knows.
    public static bool NeedsChoice(ICoreAPI api)
    {
        string value = Value(api);
        bool known = value is Polymorph or HandbookOpt or None;
        return api.ModLoader.IsModEnabled(HandbookOptModId) && (value == Auto || !known);
    }

    private static string Value(ICoreAPI api)
    {
        string? value = api.World?.Config?.GetString(ConfigKey, null);
        if (string.IsNullOrWhiteSpace(value))
        {
            return Auto;
        }

        value = value.Trim().ToLowerInvariant();
        return value == LegacyNotChosen ? Auto : value;
    }
}
