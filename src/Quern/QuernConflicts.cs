using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Polymorph;

public partial class PolymorphMod
{
    // quern:<input>@<output> and quern:<input>@<output> x<size>
    private static IEnumerable<string> QuernDenyKeys(CollectibleObject input, GrindingProperties option)
    {
        ItemStack? output = QuernChoices.Output(option);
        if (input.Code == null || output?.Collectible?.Code == null)
        {
            yield break;
        }

        string prefix = QuernPrefix + input.Code + "@";
        yield return prefix + output.Collectible.Code;
        yield return prefix + QuernChoices.Key(option);
    }

    private static string QuernDenyId(CollectibleObject input, GrindingProperties option)
    {
        return QuernPrefix + input.Code + "@" + QuernChoices.Key(option);
    }

    private static HashSet<string> AllQuernDenyKeys(ICoreServerAPI api)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((CollectibleObject input, List<GrindingProperties> options) in Grindables(api))
        {
            foreach (GrindingProperties option in options)
            {
                keys.UnionWith(QuernDenyKeys(input, option));
            }
        }

        return keys;
    }

    // Every item a quern can grind, with all its results, denied or not.
    private static IEnumerable<(CollectibleObject Input, List<GrindingProperties> Options)> Grindables(ICoreServerAPI api)
    {
        foreach (CollectibleObject? collectible in api.World.Collectibles)
        {
            if (collectible?.Code == null)
            {
                continue;
            }

            List<GrindingProperties> options;
            try
            {
                options = QuernChoices.AllOptions(api.World, Stacks.Of(collectible));
            }
            catch (Exception)
            {
                continue;
            }

            if (options.Count > 0)
            {
                yield return (collectible, options);
            }
        }
    }

    private string QuernReport(List<(CollectibleObject Input, List<GrindingProperties> Options)> querns)
    {
        string[] header =
        {
            "Quern",
            "",
            "Each entry is one item that a quern can grind into more than one result.",
            "The deny lines go in the same Deny list. A denied result is never ground. When every result of an item is denied, the quern does not grind it."
        };
        return ConflictReportWriter.Write(header, "No item grinds into more than one result.", "This item can grind into:",
            querns.Select(quern => new ReportGroup(quern.Input.Code.ToString(), null,
                quern.Options.Select(option => new ReportResult(QuernChoices.Key(option), QuernDenyId(quern.Input, option), IsDenied(quern.Input, option))))));
    }
}
