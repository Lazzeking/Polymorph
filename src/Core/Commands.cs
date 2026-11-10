using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace Polymorph;

public partial class PolymorphMod
{
    private void RegisterCommands(ICoreServerAPI api)
    {
        api.ChatCommands
            .Create("polymorph")
            .WithDescription("Writes crafting conflicts and reloads the denylist.")
            .RequiresPrivilege(Privilege.controlserver)
            .BeginSubCommand("conflicts")
                .WithDescription("Find everything that can make more than one result again, write it to a file, and open the conflicts screen.")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(args => WriteConflicts(api, args.Caller.Player as IServerPlayer))
            .EndSubCommand()
            .BeginSubCommand("screen")
                .WithDescription("Open the conflicts screen with the conflicts found last, looking again only if the denylist changed since.")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(args => OpenConflictsScreen(api, args.Caller.Player as IServerPlayer))
            .EndSubCommand()
            .BeginSubCommand("reload")
                .WithDescription("Read the denylist again, report unknown recipes, and send it to connected players.")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(args => ReloadDenyList(api, args.Caller.Player as IServerPlayer))
            .EndSubCommand()
            .BeginSubCommand("syntax")
                .WithDescription("Check the denylist file without changing it.")
                .RequiresPrivilege(Privilege.kick)
                .HandleWith(_ => CheckDenySyntax(api))
            .EndSubCommand();
    }

    private TextCommandResult ReloadDenyList(ICoreServerAPI api, IServerPlayer? player)
    {
        Working(player, "polymorph:command-reloading");
        List<string> invalid = LoadDenyList(api);
        int players = SendToEveryone(api);

        string message = "Reloaded " + _denied.Count + " denied results for " + players + " connected players.";
        if (invalid.Count == 0)
        {
            return TextCommandResult.Success(message);
        }

        return TextCommandResult.Success(message + " No matching " + DenyTargets + " for: " + string.Join(", ", invalid));
    }

    private TextCommandResult CheckDenySyntax(ICoreServerAPI api)
    {
        PolymorphConfig? config;
        try
        {
            config = api.LoadModConfig<PolymorphConfig>(ConfigFile);
        }
        catch (Exception exception)
        {
            return TextCommandResult.Success("The denylist file could not be read: " + exception.Message);
        }

        if (config == null)
        {
            return TextCommandResult.Success("No denylist file yet. Nothing is denied.");
        }

        (List<string> accepted, List<string> invalid) = ScanDenyEntries(api, config.Deny);
        if (invalid.Count == 0)
        {
            return TextCommandResult.Success("Denylist is ok. " + accepted.Count + " entries match a " + DenyTargets + ". The list was not changed.");
        }

        return TextCommandResult.Success(
            "Denylist was not changed. " + invalid.Count + " entries do not match a " + DenyTargets + ": " + string.Join(", ", invalid));
    }

    // Said in chat before a command starts work that can take a while in a large modpack, so the player knows it is
    // running. The console gets the result line only.
    private static void Working(IServerPlayer? player, string langKey)
    {
        player?.SendMessage(GlobalConstants.GeneralChatGroup, Lang.Get(langKey), EnumChatType.Notification);
    }

    // Looks for the conflicts again and writes the file. A player who ran the command gets the result in chat and on
    // the conflicts screen once the search is done; the console gets it in the server log.
    private TextCommandResult WriteConflicts(ICoreServerAPI api, IServerPlayer? player)
    {
        Working(player, "polymorph:command-finding");
        StartScan(api, player);
        return TextCommandResult.Success(player == null ? "Polymorph is finding conflicts; the result goes to the server log." : "");
    }
}
