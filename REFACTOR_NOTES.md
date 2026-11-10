# Refactor notes

Sooooo, i refactored things, not because it was broken (it was working hey), but hey people might want to look at the source and understand things, soooo yeah whhy not fixing the giant file where everything lived toghether in harmony? (pun intended ofc)

Everything stays compatible with 3.0.0 and its been tested in game, all working

## What changed

- choice packets now share an `IBlockPosPacket` interface, i didnt merge them into one packet because that would break the network format and i kinda like people being able to join servers
- barrel matching runs the game check once instead of twice, turns out asking the same thing two times doesnt give you a better answer who knew
- denylist checks use key sets built once for every station, still case insensitive
- dialog fields use cached `FieldRef`s so if a game update renames one that button just doesnt show up instead of blowing up
- the barrel patches are merged into `BarrelActorPatch`
- the window close patches are merged into `ChoiceWindowClosePatch` with its own category `polymorph-window-close`, if a game update breaks it the panel still closes with Escape or a click outside so nothing too dramatic
- grid search remembers each stack candidates during one search instead of looking them up again for every slot
- the grid conflict scan uses the same matching as the live grid, shapeless recipes bigger than 3x3 get rejected early now like vanilla does (yes the scan was trying them before, dont ask)
- the conflicts file is written by `ConflictReportWriter` for all four sections
- `GrindingOverload` moved to `Packets.cs` where it should have been from the start

## Compatibility with 3.0.0

I checked it with a script and its all identical, ProtoContracts, packet order and channel, tree attribute keys, `polymorph.json`, file names, denylist prefixes, lang keys, Harmony id, patch categories (plus the one new one), the Mod Manager event and the hotkey, so old and new versions talk to each other just fine and your worlds and configs load like nothing happened

The old public API is still there in `Compatibility.cs` as `[Obsolete]` wrappers in case some brave soul built something on top of it, only the Harmony patch classes got renamed and nobody calls those by name anyway

## File layout

Folders by feature, everything still in the `Polymorph` namespace

| Folder | What's in it |
|---|---|
| `src/Core/` | mod startup, networking, packets, denylist, commands, helpers, `Compatibility` |
| `src/Settings/` | config and settings screen |
| `src/Choices/` | shared stuff like the choice button, result panel and window close patch |
| `src/Conflicts/` | conflict scan, report file, conflicts screen |
| `src/Grid/`, `src/Quern/`, `src/Cooking/`, `src/Barrel/` | one per station |

Each station folder has `XChoices.cs` for the logic, `XPatches.cs` for the game hooks, `XChoiceSource.cs` for the button (client only) and `XConflicts.cs`, the grid does its own thing with file names because of course it does and the quern also has its handbook and grinding overload patches

The conflicts screen is one partial class split into `ConflictsDialog.cs`, `.Layout.cs` and `.Input.cs` because one file for it was a bit much

## Gotchas

- client and server always run the same version since the client just downloads the server one, so no mixed version handling needed, just publish on ModDB before updating a server or nobody gets in, saved data still has to load both ways though since worlds move around
- unknown packet types get ignored and packet ids come from the order of `PolymorphMod.PacketTypes`, so add new ones at the end and not in the middle
- write `System.Func<...>` and not `Func<...>`, the VS API has its own `Func` and the compiler gets confused
- stuff i skipped on purpose is marked `// Not done on purpose:` in the code, `grep -rn "Not done on purpose" src` lists them
- `ilspycmd` in `~/.dotnet/tools` is the fastest way to peek at vanilla code, like `ilspycmd -t Vintagestory.API.Common.GridRecipe <VintagestoryAPI.dll>`
