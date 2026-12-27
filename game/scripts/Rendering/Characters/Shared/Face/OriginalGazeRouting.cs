using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed record OriginalGazeRouting(OriginalGazeRouting.Row[] HighDetail, OriginalGazeRouting.Row[] LowDetail)
{
    private const string Member = "jg2_EyeNeck.lst";
    private const int ColumnsPerDetail = 4;

    internal static OriginalGazeRouting? Load(Func<string, string, byte[]?> readMember) => readMember(OriginalTableFiles.Maker, Member) is { } routingBytes ? Read(routingBytes) : null;

    private static OriginalGazeRouting Read(byte[] routingBytes)
    {
        var high = new Row[CharacterGazeFormat.SlotCount];
        var low = new Row[CharacterGazeFormat.SlotCount];
        using var lines = new StringReader(Encoding.ASCII.GetString(routingBytes));
        var routingRowIndex = 0;

        while (lines.ReadLine() is { } line)
        {
            if (routingRowIndex == high.Length)
                throw new InvalidDataException("Too many eye/neck routing rows.");

            string[] cells = line.TrimEnd('\0').Split('\t');
            high[routingRowIndex] = ReadRow(cells, 0);
            low[routingRowIndex] = ReadRow(cells, ColumnsPerDetail);
            routingRowIndex++;
        }

        return new OriginalGazeRouting(high, low);
    }

    private static Row ReadRow(string[] cells, int columnOffset)
    {
        byte ReadCell(Column column)
        {
            int columnIndex = columnOffset + (int)column;

            return columnIndex < cells.Length && int.TryParse(cells[columnIndex], out int cellValue) ? unchecked((byte)cellValue) : (byte)0;
        }

        return new Row(ReadCell(Column.OverrideWhenClosed) != 0, ReadCell(Column.Slot), ReadCell(Column.NeckTarget), ReadCell(Column.EyeTarget));
    }

    internal Row At(int selection, bool highDetail)
    {
        Row[] rows = highDetail ? HighDetail : LowDetail;

        return selection >= 0 && selection < rows.Length ? rows[selection] : default;
    }

    private enum Column
    {
        OverrideWhenClosed,
        Slot,
        NeckTarget,
        EyeTarget
    }

    // 0x50CC00 loads two four-byte records per row.
    internal readonly record struct Row(bool OverrideWhenClosed, byte Slot, byte NeckTarget, byte EyeTarget);
}