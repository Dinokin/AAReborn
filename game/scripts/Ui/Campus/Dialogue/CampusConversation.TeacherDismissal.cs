using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Audio;

using AAReborn.Gameplay.Modules;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int NpcTeacherDismissalRow = 369;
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
        _teacherDismissalTableSeat = GameSession.Instance.SelectTeacherDismissalTableSeat(_details);
        int personality = _details.Roster[_teacherDismissalTableSeat].Personality;
        var script = ReadEncounterPhaseScript(personality, NpcTeacherDismissalRow);
        var captions = OriginalEncounterDialogue.DismissalCaptions(script.Captions).ToList();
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

        return CampusConversationLines.ReadEncounterPhaseScript(table, rowIndex, _details);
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
        _session.ObserveTalk(AauPlayerTalkState.DismissalOrContestEnd, _lineIndex + 1);
        _voice.Stop();
        var line = _lines[_lineIndex];
        PrepareLineVoice(_lineIndex, _teacherDismissalIdentity.Personality, Present);

        void Present(PreparedDialogueVoice? voice)
        {
            _speaker.Text = $"{_teacherDismissalIdentity.Family} {_teacherDismissalIdentity.Given}".Trim();
            _caption.Text = _teacherDismissalCaption;
            _remaining = CaptionDuration(line.Caption);
            if (voice is null)
                return;

            // 45F520 keeps the archived resource ID; 4EF800/4ED9B0 still use live seat24 for pitch and gain.
            var teacher = _details.Roster[GameSession.TeacherSeat];
            _remaining = 0;
            PlayConversationVoice(voice.Stream, teacher, teacher.Personality);
        }
    }

    internal void AdvanceTeacherDismissal()
    {
        if (_teacherDismissalComplete)
        {
            return;
        }

        _teacherDismissalComplete = true;
        StopLineVoice();
        _teacherDismissalFinished?.Invoke();
    }
}
