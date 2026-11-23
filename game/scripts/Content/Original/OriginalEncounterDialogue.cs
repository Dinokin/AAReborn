using System.Text;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions.Dialogue;

namespace AAReborn.Content.Original;

internal sealed record EncounterPhaseScript(CampusConversationLine[] Lines, List<string> Captions);

internal static class OriginalEncounterDialogue
{
    private const int MaximumLines = 3;
    private const int LineColumns = 18;
    private const int CodePage = 932;
    private const float EncounterFaceMaximum = 9;
    private const float EncounterMouthWidthMaximum = 1.2f;
    private const float EncounterMouthWidthMinimum = 0.8f;
    private const float EncounterBlushScale = 0.1f;
    private const int EncounterFirstHeightClip = 1;
    private const int EncounterLastHeightClip = 28;
    private const int EncounterHeightClipStride = 3;
    private const int EncounterMaximumHeightVariant = 2;
    private const int NoInterruptionClip = -1;

    internal static EncounterPhaseScript ReadScript(byte[]? table, int rowIndex, Func<RosterMember> readPlayer)
    {
        var captions = new List<string>(MaximumLines);
        if (table is null)
        {
            return new([], captions);
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(CodePage)!;
        string text = encoding.GetString(table);
        using var reader = new StringReader(text);
        for (int skippedRowCount = 0; skippedRowCount < rowIndex; skippedRowCount++)
        {
            if (reader.ReadLine() is null)
            {
                return new([], captions);
            }
        }

        if (reader.ReadLine() is not { } scriptRowText)
        {
            return new([], captions);
        }

        var columns = scriptRowText.TrimEnd('\0').Split('\t');
        for (int captionIndex = 0; captionIndex < MaximumLines; captionIndex++)
        {
            int captionColumn = captionIndex * LineColumns + (int)CampusDialogueColumn.Caption;
            if (captionColumn < columns.Length)
            {
                captions.Add(columns[captionColumn]);
            }
        }

        var lines = new List<CampusConversationLine>(MaximumLines);
        for (int lineIndex = 0; lineIndex < MaximumLines; lineIndex++)
        {
            int voiceColumn = lineIndex * LineColumns;
            if (voiceColumn >= columns.Length || columns[voiceColumn] is "" or "0")
            {
                break;
            }

            var line = ReadLine(columns, voiceColumn, readPlayer);
            lines.Add(line);
        }

        var voices = lines.ToArray();

        return new(voices, captions);
    }

    private static CampusConversationLine ReadLine(string[] columns, int lineStartColumn, Func<RosterMember> readPlayer)
    {
        int ReadInteger(CampusDialogueColumn column, int fallback = 0)
        {
            int columnIndex = lineStartColumn + (int)column;
            if (columnIndex >= columns.Length)
            {
                return fallback;
            }
            string columnText = columns[columnIndex];

            return int.TryParse(columnText, out int parsedInteger) ? parsedInteger : fallback;
        }

        float Decimal(CampusDialogueColumn column, float fallback = 0)
        {
            int columnIndex = lineStartColumn + (int)column;
            if (columnIndex >= columns.Length)
            {
                return fallback;
            }

            string columnText = columns[columnIndex];

            return float.TryParse(
                columnText,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out float parsedDecimal) && float.IsFinite(parsedDecimal) ? parsedDecimal : fallback;
        }

        CharacterFaceExpression? face = null;
        if (lineStartColumn + LineColumns <= columns.Length)
        {
            int eyes = ReadInteger(CampusDialogueColumn.Eyes);
            float rawEyeMaximum = Decimal(CampusDialogueColumn.EyeMaximum, EncounterFaceMaximum);
            float eyeMaximum = Math.Clamp(rawEyeMaximum, 0, EncounterFaceMaximum);
            int mouth = ReadInteger(CampusDialogueColumn.Mouth);
            float rawMouthMaximum = Decimal(CampusDialogueColumn.MouthMaximum, EncounterFaceMaximum);
            float mouthMaximum = Math.Clamp(rawMouthMaximum, 0, EncounterFaceMaximum);
            int tearMode = ReadInteger(CampusDialogueColumn.Tears);
            bool tears = tearMode is (int)CharacterFaceEffects.TearMode.Tears or (int)CharacterFaceEffects.TearMode.TearsAndShimmer;
            face = new(
                eyes,
                eyeMaximum,
                mouth,
                mouthMaximum,
                tears)
            {
                Gaze = ReadInteger(CampusDialogueColumn.Gaze),
                Brow = ReadInteger(CampusDialogueColumn.Brow),
                NarrowEyes = ReadInteger(CampusDialogueColumn.NarrowEyes) != 0,
                MouthMinimum = ReadMouthMinimum(),
                MouthWidthMaximum = Decimal(CampusDialogueColumn.MouthWidthMaximum, EncounterMouthWidthMaximum),
                MouthWidthMinimum = Decimal(CampusDialogueColumn.MouthWidthMinimum, EncounterMouthWidthMinimum),
                BlushLines = ReadInteger(CampusDialogueColumn.BlushLines) * EncounterBlushScale,
                Blush = ReadInteger(CampusDialogueColumn.Blush) * EncounterBlushScale,
                TearMode = tearMode,
                EyeHighlights = ReadInteger(CampusDialogueColumn.EyeHighlights) != 0,
            };
        }

        int clip = ReadInteger(CampusDialogueColumn.Clip, NoInterruptionClip);
        if (clip is >= EncounterFirstHeightClip and <= EncounterLastHeightClip && (clip - EncounterFirstHeightClip) % EncounterHeightClipStride == 0)
        {
            int height = RosterCard.ReadStoredCampusHeight(readPlayer().NativeCard!);
            clip += Math.Min(EncounterMaximumHeightVariant, height);
        }

        string caption = lineStartColumn + (int)CampusDialogueColumn.Caption < columns.Length ? columns[lineStartColumn + (int)CampusDialogueColumn.Caption] : "";
        string file = columns[lineStartColumn];

        return new(
            caption,
            file,
            clip,
            face)
        {
            CameraMode = ReadInteger(CampusDialogueColumn.Camera)
        };

        float ReadMouthMinimum()
        {
            float rawMouthMinimum = Decimal(CampusDialogueColumn.MouthMinimum);

            return Math.Clamp(rawMouthMinimum, 0, EncounterFaceMaximum);
        }
    }
}
