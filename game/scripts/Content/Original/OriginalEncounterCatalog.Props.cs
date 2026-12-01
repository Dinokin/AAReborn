using System.Globalization;
using Godot;
using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static partial class OriginalEncounterCatalog
{
    private static readonly string[] StandardProps = ["11", "09", "14", "15", "10", "10"];
    private static readonly string[] RoomPropFallback = ["14", "15", "10", "10"];
    private const int IntroStyleColumn = 1;
    private const int MinimumRoomColumns = 5;
    private const int PlacementColumnCount = 4;
    private const int PlacementYawColumn = 3;

    internal readonly record struct PropPlacement(Vector3 Position, float YawDegrees);

    internal static string? IntroProp(int roomId, int slot, Func<string, string, byte[]?> readMember)
    {
        var introRow = ReadOptionalRows("H_Intro.lst", readMember).FirstOrDefault(
            introEntry =>
            introEntry.Length > IntroStyleColumn && int.TryParse(introEntry[0], out int clipSlot) && clipSlot == slot);

        return introRow is null ? null : StyleProp(roomId, introRow[IntroStyleColumn], readMember);
    }

    internal static string? StyleProp(int roomId, string propSelectors, Func<string, string, byte[]?> readMember)
    {
        int selectors = 0;
        foreach (var cell in propSelectors.AsSpan().Split(','))
        {
            if (int.TryParse(propSelectors.AsSpan(cell), out int selector) && selector > 0 && selector <= StandardProps.Length + RoomPropFallback.Length)
                selectors |= 1 << (selector - 1);
        }
        if (selectors == 0)
            return null;

        string roomKey = FormattableString.Invariant($"MP{roomId:00}");
        var roomRow = ReadOptionalRows("MP_ITEM.lst", readMember).FirstOrDefault(
            roomEntry => roomEntry.Length >= MinimumRoomColumns && roomEntry[0] == roomKey);
        // 0x493BB0 takes the first available set bit. An empty room slot has a prop fallback.
        for (int selectorIndex = 0; selectorIndex < StandardProps.Length + RoomPropFallback.Length; selectorIndex++)
        {
            if ((selectors & (1 << selectorIndex)) == 0)
                continue;

            if (selectorIndex < StandardProps.Length)
                return "MP_ITEM_" + StandardProps[selectorIndex] + ".xx";

            int roomPropColumn = selectorIndex - StandardProps.Length + 1;
            if (roomRow is not null && roomRow[roomPropColumn] is not ("" or "-"))
                return roomRow[roomPropColumn] + ".xx";
        }

        return "MP_ITEM_" + RoomPropFallback[System.Numerics.BitOperations.TrailingZeroCount((uint)selectors) - StandardProps.Length] + ".xx";
    }

    internal static PropPlacement? FinishPropPlacement(int slot, Func<string, string, byte[]?> readMember)
    {
        if (slot <= 0)
            return null;

        var placementRow = ReadOptionalRows("H_BkkWait.lst", readMember).ElementAtOrDefault(slot - 1);
        if (placementRow is null || placementRow.Length < PlacementColumnCount)
            return null;

        Span<float> components = stackalloc float[PlacementColumnCount];
        for (int componentIndex = 0; componentIndex < components.Length; componentIndex++)
            if (!float.TryParse(placementRow[componentIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out components[componentIndex]) ||
                !float.IsFinite(components[componentIndex]))
            {
                return null;
            }

        return new(new Vector3(components[0], components[1], components[2]), components[PlacementYawColumn]);
    }

    private static IEnumerable<string[]> ReadOptionalRows(string member, Func<string, string, byte[]?> readMember)
    {
        return readMember(Archive, member) is { } tableBytes ? OriginalTableFormat.ReadEncounterRows(tableBytes) : [];
    }
}
