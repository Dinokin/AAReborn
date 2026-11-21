using System.Text;
using Godot;

internal sealed partial class CampusAutonomy
{
    private const double CaptionSecondsPerCharacter = 0.045;
    private const double MinimumCaptionDurationSeconds = 0.8;
    private const double MaximumCaptionDurationSeconds = 4;
    private const int GroupReplyRow = 49;
    private const int MaleProposalGender = 0;
    private const int VoiceExtensionLength = 4;

    internal static AudioStream? EncounterGroupProposalVoice(RosterMember member)
    {
        const int proposalRow = 8;
        const int alternateMalePersonality = 27;
        const string alternateMaleFile = "s04_k0_099_00_00.wav";
        const string maleFallbackSuffix = "_k0_048_00_00";
        if (Assets.Instance.ReadMember("jg2p00_00_00", "jg2_05_00_000.lst") is not { } proposalTableBytes)
        {
            return null;
        }

        var rows = Encoding.ASCII.GetString(proposalTableBytes).Split('\n', StringSplitOptions.TrimEntries);
        if (rows.Length <= proposalRow || !rows[proposalRow].EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string suffix = "_" + rows[proposalRow][..^VoiceExtensionLength];
        var voice = Assets.Instance.VoiceLine(member.Personality, suffix);
        if (voice is not null || member.Gender != MaleProposalGender)
            return voice;

        return member.Personality == alternateMalePersonality
            ? Assets.Instance.VoiceMember(member.Personality, alternateMaleFile)
            : Assets.Instance.VoiceLine(member.Personality, maleFallbackSuffix);
    }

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
            if (Draw() % (index + 1) == 0)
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

        var voice = line.LoadVoice(speaker.Personality);
        double duration = voice?.GetLength() ?? 0;
        // 59DCD0 starts in-campus voice playback; the 59D960 introduction draws captions.
        bool captioned = !IsManualPlayer(gathering.Initiator) || gathering.ActionId == (int)CampusAction.GroupBefriend;
        if (captioned)
        {
            double captionDuration = Math.Clamp(line.Caption.Length * CaptionSecondsPerCharacter, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
            duration = Math.Max(duration, captionDuration);
        }

        gathering.GroupSpeechUntil = _clock + duration;
        PlayerGroupLineStarted?.Invoke(speakerSeat, captioned ? line.Caption : null, voice);

        return true;
    }
}
