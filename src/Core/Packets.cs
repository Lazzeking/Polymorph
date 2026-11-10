using System;
using ProtoBuf;
using Vintagestory.API.MathTools;

namespace Polymorph;

[ProtoContract]
public class SelectRecipePacket
{
    [ProtoMember(1)]
    public string Arrangement { get; set; } = "";

    [ProtoMember(2)]
    public string RecipeKey { get; set; } = "";
}

[ProtoContract]
public class QuernChoicePacket : IBlockPosPacket
{
    [ProtoMember(1)]
    public int X { get; set; }

    [ProtoMember(2)]
    public int Y { get; set; }

    [ProtoMember(3)]
    public int Z { get; set; }

    [ProtoMember(4)]
    public int Dimension { get; set; }

    [ProtoMember(5)]
    public string Key { get; set; } = "";
}

[ProtoContract]
public class DenyListPacket
{
    [ProtoMember(1)]
    public string[] Names { get; set; } = Array.Empty<string>();

    // The server's other settings, so players see the same stations and timings it uses.
    [ProtoMember(2)]
    public PolymorphConfig? Settings { get; set; }
}

[ProtoContract]
public class CookingChoicePacket : IBlockPosPacket
{
    [ProtoMember(1)]
    public int X { get; set; }

    [ProtoMember(2)]
    public int Y { get; set; }

    [ProtoMember(3)]
    public int Z { get; set; }

    [ProtoMember(4)]
    public int Dimension { get; set; }

    [ProtoMember(5)]
    public string Key { get; set; } = "";
}

[ProtoContract]
public class BarrelChoicePacket : IBlockPosPacket
{
    [ProtoMember(1)]
    public int X { get; set; }

    [ProtoMember(2)]
    public int Y { get; set; }

    [ProtoMember(3)]
    public int Z { get; set; }

    [ProtoMember(4)]
    public int Dimension { get; set; }

    [ProtoMember(5)]
    public string Key { get; set; } = "";
}

// Sent to the player who filled a barrel that needs a choice, so their client shows it.
[ProtoContract]
public class BarrelChoiceRequestPacket : IBlockPosPacket
{
    [ProtoMember(1)]
    public int X { get; set; }

    [ProtoMember(2)]
    public int Y { get; set; }

    [ProtoMember(3)]
    public int Z { get; set; }

    [ProtoMember(4)]
    public int Dimension { get; set; }
}

[ProtoContract]
public class ConflictsPacket
{
    [ProtoMember(1)]
    public ConflictGroupData[] Groups { get; set; } = Array.Empty<ConflictGroupData>();

    // Sent first, with no groups, so the screen can say it is loading while the server looks.
    [ProtoMember(2)]
    public bool Loading { get; set; }

    // The server will not show this player the conflicts, or could not find them, so a screen waiting for them closes.
    [ProtoMember(3)]
    public bool Refused { get; set; }
}

[ProtoContract]
public class ConflictGroupData
{
    [ProtoMember(1)]
    public string Station { get; set; } = "";

    // What goes in: the grid, the item ground, the pot or the barrel's contents.
    [ProtoMember(2)]
    public string Contents { get; set; } = "";

    [ProtoMember(3)]
    public ConflictEntryData[] Entries { get; set; } = Array.Empty<ConflictEntryData>();

    // What goes in, row by row, InputColumns wide. An empty slot keeps its place so a grid keeps its shape.
    [ProtoMember(4)]
    public ConflictInputData[] Inputs { get; set; } = Array.Empty<ConflictInputData>();

    [ProtoMember(5)]
    public int InputColumns { get; set; } = 1;
}

[ProtoContract]
public class ConflictInputData
{
    [ProtoMember(1)]
    public byte[]? Stack { get; set; }
}

[ProtoContract]
public class ConflictEntryData
{
    [ProtoMember(1)]
    public byte[]? Stack { get; set; }

    // The line that denies this result.
    [ProtoMember(2)]
    public string DenyId { get; set; } = "";

    // Every line that would deny it, so allowing it again removes the one that was used.
    [ProtoMember(3)]
    public string[] Keys { get; set; } = Array.Empty<string>();

    [ProtoMember(4)]
    public bool Denied { get; set; }

    [ProtoMember(5)]
    public string Note { get; set; } = "";

    // A barrel recipe's seal time, 0 for an instant one, or below 0 for other stations. IsRequired because protobuf
    // leaves out a 0, which would turn back into -1 on the other side and hide an instant recipe's "Now".
    [ProtoMember(6, IsRequired = true)]
    public double SealHours { get; set; } = -1;
}

// Asks the server for the conflicts screen, from the hotkey and the screen's reload buttons.
[ProtoContract]
public class ConflictsRequestPacket
{
    // Only read polymorph.json again and apply it for everyone, as /polymorph reload does.
    [ProtoMember(1)]
    public bool Reload { get; set; }

    // Find the conflicts again and write the file, even though the denylist has not changed.
    [ProtoMember(2)]
    public bool Rescan { get; set; }
}

[ProtoContract]
public class ConflictEditPacket
{
    [ProtoMember(1)]
    public string[] Deny { get; set; } = Array.Empty<string>();

    [ProtoMember(2)]
    public string[] Allow { get; set; } = Array.Empty<string>();
}

// Only the settings travel: the denylist is not a ProtoMember, so it stays as it is on the server.
[ProtoContract]
public class SettingsEditPacket
{
    [ProtoMember(1)]
    public PolymorphConfig? Settings { get; set; }
}

// A quern result Polymorph kept from a mod patch that replaced it. The server finds them and sends them to players.
[ProtoContract]
public class GrindingOverload
{
    [ProtoMember(1)]
    public string Domain { get; set; } = "";

    [ProtoMember(2)]
    public string Code { get; set; } = "";

    // The grindingPropsByType key, or empty for grindingProps itself.
    [ProtoMember(3)]
    public string Pattern { get; set; } = "";

    [ProtoMember(4)]
    public string Stack { get; set; } = "";

    [ProtoMember(5)]
    public string Source { get; set; } = "";

    public bool Matches(string domain, string code, string pattern)
    {
        return Domain.Equals(domain, StringComparison.OrdinalIgnoreCase)
            && Code.Equals(code, StringComparison.OrdinalIgnoreCase)
            && Pattern == pattern;
    }
}

[ProtoContract]
public class GrindingOverloadsPacket
{
    [ProtoMember(1)]
    public GrindingOverload[] Entries { get; set; } = Array.Empty<GrindingOverload>();
}

// The packets about one block: the quern, firepit or barrel a choice is for. The interface only gives them the same
// helpers; protobuf ignores it, so each packet keeps its own fields and numbers on the wire, as in earlier versions.
// Not done on purpose: one choice packet with a Station field in place of the quern, cooking and barrel ones. It
// would change the network format, so a player on an earlier version could no longer choose on a newer server.
public interface IBlockPosPacket
{
    int X { get; set; }

    int Y { get; set; }

    int Z { get; set; }

    int Dimension { get; set; }
}

internal static class BlockPosPackets
{
    public static BlockPos ToBlockPos(this IBlockPosPacket packet)
    {
        return new BlockPos(packet.X, packet.Y, packet.Z, packet.Dimension);
    }

    public static T At<T>(this T packet, BlockPos pos) where T : IBlockPosPacket
    {
        packet.X = pos.X;
        packet.Y = pos.Y;
        packet.Z = pos.Z;
        packet.Dimension = pos.dimension;
        return packet;
    }
}
