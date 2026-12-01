using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal readonly record struct OriginalDialogueLine(string File, string? Caption, int Clip, int CameraMode)
{
    internal CharacterFaceExpression? Face
    {
        get; init;
    }
}

internal sealed record OriginalDialogueRow(OriginalDialogueLine[] Lines, List<string> Captions);

internal readonly record struct OriginalGroupDialogueLine(string File, string Caption);

internal sealed class OriginalCampusDialogue(byte[]? table)
{
    private readonly string[][] _rows = OriginalTableFormat.ReadDialogueRows(table).ToArray();

    internal OriginalDialogueRow? ReadRow(int rowIndex)
    {
        return (uint)rowIndex < _rows.Length ? OriginalDialogueLines.ReadCampusRow(_rows[rowIndex]) : null;
    }
}

internal static class OriginalDialogueLines
{
    private const int LineColumns = 18;
    private const int MaximumCaptionLines = 3;
    private const int MaximumEncounterVoiceLines = 3;
    private const int MinimumCampusVoiceFields = (int)Column.Clip + 1;
    private const int MinimumEncounterVoiceFields = (int)Column.Voice + 1;
    private const int NoClip = -1;
    private const float FaceCoordinateMaximum = 9;
    private const float MouthWidthMaximum = 1.2f;
    private const float MouthWidthMinimum = 0.8f;
    private const float BlushScale = 0.1f;

    private enum Column
    {
        Voice = 0,
        Caption = 1,
        Camera = 2,
        Clip = 3,
        Gaze = 4,
        Brow = 5,
        Eyes = 6,
        EyeMaximum = 7,
        NarrowEyes = 8,
        Mouth = 9,
        MouthMaximum = 10,
        MouthMinimum = 11,
        MouthWidthMaximum = 12,
        MouthWidthMinimum = 13,
        BlushLines = 14,
        Blush = 15,
        Tears = 16,
        EyeHighlights = 17
    }

    internal static OriginalDialogueRow ReadCampusRow(string[] columns)
    {
        return ReadRow(columns, MinimumCampusVoiceFields, int.MaxValue, campusCaptions: true);
    }

    internal static OriginalDialogueRow ReadEncounterRow(string[] columns)
    {
        return ReadRow(columns, MinimumEncounterVoiceFields, MaximumEncounterVoiceLines, campusCaptions: false);
    }

    internal static OriginalGroupDialogueLine? ReadGroupLine(byte[]? table, int rowIndex)
    {
        if (rowIndex < 0)
            return null;

        var columns = OriginalTableFormat.ReadLines(table).Skip(rowIndex).FirstOrDefault()?.TrimEnd('\0').Split('\t');
        if (columns is null || columns.Length <= (int)Column.Caption || IsEmptyCampusCaption(columns[(int)Column.Caption]))
            return null;

        return new(columns[(int)Column.Voice], columns[(int)Column.Caption]);
    }

    private static OriginalDialogueRow ReadRow(string[] columns, int minimumVoiceFields, int maximumVoiceLines, bool campusCaptions)
    {
        // 453010 attaches up to three caption fields to the first voice, even if later voice fields are zero.
        var captions = new List<string>(MaximumCaptionLines);
        for (int column = (int)Column.Caption; column < columns.Length && captions.Count < MaximumCaptionLines; column += LineColumns)
        {
            string caption = columns[column];
            if (campusCaptions && IsEmptyCampusCaption(caption))
                break;

            captions.Add(caption);
        }

        var lines = new List<OriginalDialogueLine>(MaximumCaptionLines);
        for (int lineStart = 0; lineStart + minimumVoiceFields <= columns.Length && lines.Count < maximumVoiceLines; lineStart += LineColumns)
        {
            // 452EC0 ends voice records at a sentinel, independently of captions.
            if (columns[lineStart + (int)Column.Voice] is "" or "0")
                break;

            lines.Add(ReadLine(columns, lineStart, campusCaptions));
        }

        return new(lines.ToArray(), captions);
    }

    private static OriginalDialogueLine ReadLine(string[] columns, int lineStart, bool campusCaptions)
    {
        CharacterFaceExpression? face = lineStart + LineColumns <= columns.Length ? ReadFace() : null;
        int captionColumn = lineStart + (int)Column.Caption;
        string? caption = captionColumn < columns.Length ? columns[captionColumn] : "";
        if (campusCaptions && IsEmptyCampusCaption(caption))
            caption = null;

        return new(columns[lineStart + (int)Column.Voice], caption, ReadInteger(Column.Clip, NoClip), ReadInteger(Column.Camera))
        {
            Face = face
        };

        int ReadInteger(Column column, int fallback = 0)
        {
            int index = lineStart + (int)column;

            return index < columns.Length && int.TryParse(columns[index], out int number) ? number : fallback;
        }

        float ReadDecimal(Column column, float fallback = 0)
        {
            return OriginalTableFormat.ReadFiniteFloat(columns[lineStart + (int)column]) ?? fallback;
        }

        CharacterFaceExpression ReadFace()
        {
            int tearMode = ReadInteger(Column.Tears);
            bool tears = tearMode is (int)CharacterFaceEffects.TearMode.Tears or (int)CharacterFaceEffects.TearMode.TearsAndShimmer;

            return new(
                ReadInteger(Column.Eyes),
                Math.Clamp(ReadDecimal(Column.EyeMaximum, FaceCoordinateMaximum), 0, FaceCoordinateMaximum),
                ReadInteger(Column.Mouth),
                Math.Clamp(ReadDecimal(Column.MouthMaximum, FaceCoordinateMaximum), 0, FaceCoordinateMaximum),
                tears)
            {
                Gaze = ReadInteger(Column.Gaze),
                Brow = ReadInteger(Column.Brow),
                NarrowEyes = ReadInteger(Column.NarrowEyes) != 0,
                MouthMinimum = Math.Clamp(ReadDecimal(Column.MouthMinimum), 0, FaceCoordinateMaximum),
                MouthWidthMaximum = ReadDecimal(Column.MouthWidthMaximum, MouthWidthMaximum),
                MouthWidthMinimum = ReadDecimal(Column.MouthWidthMinimum, MouthWidthMinimum),
                BlushLines = ReadInteger(Column.BlushLines) * BlushScale,
                Blush = ReadInteger(Column.Blush) * BlushScale,
                TearMode = tearMode,
                EyeHighlights = ReadInteger(Column.EyeHighlights) != 0
            };
        }
    }

    private static bool IsEmptyCampusCaption(string caption)
    {
        return caption is "" or "-1";
    }
}
