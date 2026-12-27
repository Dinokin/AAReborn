using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal readonly record struct OriginalDialogueFace
{
    internal int Eyes { get; init; }
    internal float EyeOpenness { get; init; }
    internal int Mouth { get; init; }
    internal float MouthOpenness { get; init; }
    internal int Gaze { get; init; }
    internal int Brow { get; init; }
    internal bool NarrowEyes { get; init; }
    internal float MouthMinimum { get; init; }
    internal float MouthWidthMaximum { get; init; }
    internal float MouthWidthMinimum { get; init; }
    internal float BlushLines { get; init; }
    internal float Blush { get; init; }
    internal int TearMode { get; init; }
    internal bool EyeHighlights { get; init; }
}

internal readonly record struct OriginalDialogueLine(string File, string? Caption, int Clip, int CameraMode)
{
    internal OriginalDialogueFace? Face { get; init; }
}

internal sealed record OriginalDialogueRow(OriginalDialogueLine[] Lines, List<string> Captions);
internal readonly record struct OriginalGroupDialogueLine(string File, string Caption);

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

    internal static OriginalDialogueRow ReadCampusRow(string[] columns) => ReadRow(columns, MinimumCampusVoiceFields, int.MaxValue, true);

    internal static OriginalDialogueRow ReadEncounterRow(string[] columns) => ReadRow(columns, MinimumEncounterVoiceFields, MaximumEncounterVoiceLines, false);

    internal static OriginalGroupDialogueLine? ReadGroupLine(byte[]? table, int rowIndex)
    {
        string[]? columns = OriginalTableFormat.ReadDialogueRow(table, rowIndex);

        if (columns is null || columns.Length <= (int)Column.Caption || IsEmptyCampusCaption(columns[(int)Column.Caption]))
            return null;

        return new OriginalGroupDialogueLine(columns[(int)Column.Voice], columns[(int)Column.Caption]);
    }

    private static OriginalDialogueRow ReadRow(string[] columns, int minimumVoiceFields, int maximumVoiceLines, bool campusCaptions)
    {
        // 453010 attaches up to three caption fields to the first voice, even if later voice fields are zero.
        var captions = new List<string>(MaximumCaptionLines);

        for (var column = (int)Column.Caption; column < columns.Length && captions.Count < MaximumCaptionLines; column += LineColumns)
        {
            string caption = columns[column];

            if (campusCaptions && IsEmptyCampusCaption(caption))
                break;

            captions.Add(caption);
        }

        var lines = new List<OriginalDialogueLine>(MaximumCaptionLines);

        for (var lineStart = 0; lineStart + minimumVoiceFields <= columns.Length && lines.Count < maximumVoiceLines; lineStart += LineColumns)
        {
            // 452EC0 ends voice records at a sentinel, independently of captions.
            if (columns[lineStart + (int)Column.Voice] is "" or "0")
                break;

            lines.Add(ReadLine(columns, lineStart, campusCaptions));
        }

        return new OriginalDialogueRow(lines.ToArray(), captions);
    }

    private static OriginalDialogueLine ReadLine(string[] columns, int lineStart, bool campusCaptions)
    {
        OriginalDialogueFace? face = lineStart + LineColumns <= columns.Length ? ReadFace() : null;
        int captionColumn = lineStart + (int)Column.Caption;
        string? caption = captionColumn < columns.Length ? columns[captionColumn] : "";

        if (campusCaptions && IsEmptyCampusCaption(caption))
            caption = null;

        return new OriginalDialogueLine(columns[lineStart + (int)Column.Voice], caption, ReadInteger(Column.Clip, NoClip), ReadInteger(Column.Camera))
        {
            Face = face
        };

        int ReadInteger(Column column, int fallback = 0)
        {
            int index = lineStart + (int)column;

            return index < columns.Length && int.TryParse(columns[index], out int number) ? number : fallback;
        }

        float ReadDecimal(Column column, float fallback = 0) => OriginalTableFormat.ReadFiniteFloat(columns[lineStart + (int)column]) ?? fallback;

        OriginalDialogueFace ReadFace() => new()
        {
            Eyes = ReadInteger(Column.Eyes),
            EyeOpenness = Math.Clamp(ReadDecimal(Column.EyeMaximum, FaceCoordinateMaximum), 0, FaceCoordinateMaximum),
            Mouth = ReadInteger(Column.Mouth),
            MouthOpenness = Math.Clamp(ReadDecimal(Column.MouthMaximum, FaceCoordinateMaximum), 0, FaceCoordinateMaximum),
            Gaze = ReadInteger(Column.Gaze),
            Brow = ReadInteger(Column.Brow),
            NarrowEyes = ReadInteger(Column.NarrowEyes) != 0,
            MouthMinimum = Math.Clamp(ReadDecimal(Column.MouthMinimum), 0, FaceCoordinateMaximum),
            MouthWidthMaximum = ReadDecimal(Column.MouthWidthMaximum, MouthWidthMaximum),
            MouthWidthMinimum = ReadDecimal(Column.MouthWidthMinimum, MouthWidthMinimum),
            BlushLines = ReadInteger(Column.BlushLines) * BlushScale,
            Blush = ReadInteger(Column.Blush) * BlushScale,
            TearMode = ReadInteger(Column.Tears),
            EyeHighlights = ReadInteger(Column.EyeHighlights) != 0
        };
    }

    private static bool IsEmptyCampusCaption(string caption) => caption is "" or "-1";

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
}