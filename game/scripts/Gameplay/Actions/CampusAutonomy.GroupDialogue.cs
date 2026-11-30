using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;
    private const int GroupReplyRow = 49;

    private bool BeginGroupReply(Gathering gathering, CampusGroupTask group)
    {
        if (group.Participants.Count == 0 || group.PlayerResponded || gathering.GroupReplyStarted ||
            !gathering.Includes(_class.PlayerSeat))
        {
            return false;
        }

        int speaker = gathering.GroupReplySeat ??= SelectGroupReplySeat(group.Participants);
        // 59FD70 waits for the selected invitee's look-only turn before starting the reply.
        if (_routines.TryGetValue(speaker, out var attendee) && attendee.GroupProposalTurn is { Progress: < 1 })
            return true;

        gathering.GroupReplyStarted = true;

        return PlayGroupSpeech(gathering, speaker, GroupReplyRow, null);
    }

    private int SelectGroupReplySeat(IReadOnlyList<int> participants)
    {
        // 59FC80 shuffles the accepted roster before choosing its first member.
        int speaker = participants[0];
        for (int index = 1; index < participants.Count; index++)
        {
            if (_draw() % (index + 1) == 0)
                speaker = participants[index];
        }

        return speaker;
    }

    private bool PlayGroupSpeech(
        Gathering gathering,
        int speakerSeat,
        int dialogueRow,
        int? subject)
    {
        if (!_class.Roster.TryGetValue(speakerSeat, out var speaker) ||
            CampusConversationLines.GroupLine(
                _class,
                speaker.Personality,
                dialogueRow,
                subject) is not { } line)
        {
            return false;
        }

        var voice = line.Voice(speaker.Personality);
        // 59DCD0 starts in-campus voice playback; the 59D960 introduction draws captions.
        bool captioned = !IsManualPlayer(gathering.Initiator) || gathering.ActionId == (int)CampusAction.GroupBefriend;
        var playback = _callbacks.PrepareGroupLine?.Invoke(speakerSeat, captioned ? line.Caption : null, voice, subject);
        PrepareGroupVoice(gathering, playback, Start);

        return true;

        void Start(double duration)
        {
            double captionDuration = captioned ? Math.Clamp(line.Caption.Length * CaptionSecondsPerCharacter, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds) : 0;
            gathering.GroupDialogueUntil = _clock + Math.Max(duration, captionDuration);
            gathering.GroupSpeechUntil = Math.Max(gathering.PlayerGroupCallUntil ?? 0, gathering.GroupDialogueUntil);
        }
    }

    private void PrepareGroupVoice(Gathering gathering, CampusVoicePlayback? playback, Action<double> start)
    {
        gathering.PendingVoice = playback;
        gathering.StartVoice = start;
        if (playback is not null)
            playback.IsPendingForOwner ??= IsPending;

        StartPreparedGroupVoice(gathering);

        bool IsPending()
        {
            return _gatherings.Contains(gathering) && gathering.PendingVoice == playback;
        }
    }

    private bool StartPreparedGroupVoice(Gathering gathering)
    {
        if (gathering.StartVoice is not { } start)
            return true;

        double? remaining = gathering.PendingVoice is { } playback ? playback.Remaining(_clock) : 0;
        if (!remaining.HasValue)
            return false;

        gathering.PendingVoice = null;
        gathering.StartVoice = null;
        start(remaining.Value);

        return true;
    }
}
