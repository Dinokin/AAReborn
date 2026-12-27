using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed class OriginalCampusDialogue(byte[]? table)
{
    private readonly Dictionary<int, OriginalDialogueRow> _rows = [];

    internal OriginalDialogueRow? ReadRow(int rowIndex)
    {
        if (_rows.TryGetValue(rowIndex, out OriginalDialogueRow? row))
            return row;

        if (OriginalTableFormat.ReadDialogueRow(table, rowIndex) is not { } fields)
            return null;

        row = OriginalDialogueLines.ReadCampusRow(fields);
        _rows.Add(rowIndex, row);

        return row;
    }
}