using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Audio;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int NpcTeacherDismissalRow = 369;
    private const int TeacherDismissalMaximumLines = 3;
    private const int TeacherDismissalLineColumns = 18;
    private const int TeacherDismissalCodePage = 932;
    private const float EncounterFaceMaximum = 9;
    private const float EncounterMouthWidthMaximum = 1.2f;
    private const float EncounterMouthWidthMinimum = 0.8f;
    private const float EncounterBlushScale = 0.1f;
    private const int EncounterFirstHeightClip = 1;
    private const int EncounterLastHeightClip = 28;
    private const int EncounterHeightClipStride = 3;
    private const int EncounterMaximumHeightVariant = 2;
    private sealed record EncounterPhaseScript(CampusConversationLine[] Lines, List<string> Captions);
    private bool _teacherDismissal;
    private bool _teacherDismissalComplete;
    private int _teacherDismissalTableSeat;
    private RemovedMemberIdentity _teacherDismissalIdentity = null!;
    private Action? _teacherDismissalFinished;
    private string _teacherDismissalCaption = "";

    internal void ConfigureTeacherDismissal(Action finished)
    {
        _teacherDismissal = true;
        _teacherDismissalFinished = finished;
    }

    private bool StartTeacherDismissal()
    {
        if (!_teacherDismissal)
        {
            return false;
        }

        _preview.Hide();
        _teacherDismissalIdentity = GameSession.Instance.RemovalIdentity(GameSession.TeacherSeat);
        _teacherDismissalTableSeat = SelectTeacherDismissalTableSeat(_details);
        int personality = _details.Roster[_teacherDismissalTableSeat].Personality;
        var script = ReadEncounterPhaseScript(personality, NpcTeacherDismissalRow);
        var captions = script.Captions.Where(
            caption => caption is not ("" or "0" or "-1")).ToList();
        ReplaceTeacherDismissalName(captions);
        _teacherDismissalCaption = string.Join('\n', captions);
        if (script.Lines.Length == 0)
        {
            _categories.Hide();
            _actions.Hide();
            AdvanceTeacherDismissal();
        }
        else
        {
            _phase = Phase.Reply;
            _lineIndex = 0;
            _lines = script.Lines;
            _categories.Hide();
            _actions.Hide();
            DisplayTeacherDismissalLine();
        }

        return true;
    }

    internal static int SelectTeacherDismissalTableSeat(ClassData details)
    {
        int selected = GameSession.Instance.Social.SelectNewcomer(CampusSocialState.Draw);

        return details.Roster.ContainsKey(selected) ? selected : GameSession.TeacherSeat;
    }

    private bool TickTeacherDismissal(double delta)
    {
        if (!_teacherDismissal)
        {
            return false;
        }

        if (!_teacherDismissalComplete && !_voice.Playing)
        {
            _remaining -= delta;
            if (_remaining > 0)
                return true;

            if (_lineIndex + 1 < _lines.Length)
            {
                _lineIndex++;
                DisplayTeacherDismissalLine();
            }
            else
            {
                AdvanceTeacherDismissal();
            }
        }

        return true;
    }

    private EncounterPhaseScript ReadEncounterPhaseScript(int personality, int rowIndex)
    {
        var table = Assets.Instance.ReadPersonalityResource(personality, PersonalityResourceKind.Conversation);
        var captions = new List<string>(TeacherDismissalMaximumLines);
        if (table is null)
        {
            return new([], captions);
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(TeacherDismissalCodePage)!;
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
        for (int captionIndex = 0; captionIndex < TeacherDismissalMaximumLines; captionIndex++)
        {
            int captionColumn = captionIndex * TeacherDismissalLineColumns + (int)CampusDialogueColumn.Caption;
            if (captionColumn < columns.Length)
            {
                captions.Add(columns[captionColumn]);
            }
        }

        var lines = new List<CampusConversationLine>(TeacherDismissalMaximumLines);
        for (int lineIndex = 0; lineIndex < TeacherDismissalMaximumLines; lineIndex++)
        {
            int voiceColumn = lineIndex * TeacherDismissalLineColumns;
            if (voiceColumn >= columns.Length || columns[voiceColumn] is "" or "0")
            {
                break;
            }

            var line = ReadEncounterPhaseLine(columns, voiceColumn);
            lines.Add(line);
        }

        var voices = lines.ToArray();

        return new(voices, captions);
    }

    private CampusConversationLine ReadEncounterPhaseLine(string[] columns, int lineStartColumn)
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
        if (lineStartColumn + TeacherDismissalLineColumns <= columns.Length)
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
            const int heightOffset = 0x42a;
            var card = _details.Roster[_details.PlayerSeat].NativeCard!;
            int heightIndex = RosterCard.PreviewLength(card) + heightOffset;
            int height = card[heightIndex];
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

    private void ReplaceTeacherDismissalName(List<string> captions)
    {
        var teacher = _teacherDismissalIdentity;
        string name = $"{teacher.Family} {teacher.Given}".Trim();
        for (int captionIndex = 0; captionIndex < captions.Count; captionIndex++)
        {
            string caption = captions[captionIndex];
            int marker = caption.IndexOf('@');
            if (marker >= 0)
            {
                captions[captionIndex] = caption[..marker] + name + caption[(marker + 1)..];

                return;
            }
        }
    }

    private void DisplayTeacherDismissalLine()
    {
        _voice.Stop();
        _speaker.Text = $"{_teacherDismissalIdentity.Family} {_teacherDismissalIdentity.Given}".Trim();
        _caption.Text = _teacherDismissalCaption;
        var line = _lines[_lineIndex];
        _remaining = CaptionDuration(line.Caption);
        if (CharacterVoice.LoadMember(Assets.Instance, _teacherDismissalIdentity.Personality, line.File, _teacherDismissalIdentity.VoiceCode) is not { } voice)
            return;

        // 45F520 keeps the archived resource ID; 4EF800/4ED9B0 still use live seat24 for pitch and gain.
        var teacher = _details.Roster[GameSession.TeacherSeat];
        _remaining = 0;
        PlayConversationVoice(voice, teacher, teacher.Personality);
    }

    internal void AdvanceTeacherDismissal()
    {
        if (_teacherDismissalComplete)
        {
            return;
        }

        _teacherDismissalComplete = true;
        _voice.Stop();
        _teacherDismissalFinished?.Invoke();
    }
}
