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
        const string alternateMaleVoice = "s04";
        const string alternateMaleSuffix = "_k0_099_00_00";
        const string maleFallbackSuffix = "_k0_048_00_00";
        if (CampusLowTalk.VoiceCode(member.Personality) is not { } voiceId ||
            Assets.Instance.ReadMember("jg2p00_00_00", "jg2_05_00_000.lst") is not { } proposalTableBytes)
        {
            return null;
        }

        var rows = Encoding.ASCII.GetString(proposalTableBytes).Split('\n', StringSplitOptions.TrimEntries);
        if (rows.Length <= proposalRow || !rows[proposalRow].EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string suffix = "_" + rows[proposalRow][..^VoiceExtensionLength];
        var voice = Assets.Instance.Voice(voiceId, suffix);
        if (voice is null && member.Gender == MaleProposalGender)
        {
            voice = member.Personality == alternateMalePersonality
                ? Assets.Instance.Voice(alternateMaleVoice, alternateMaleSuffix)
                : Assets.Instance.Voice(voiceId, maleFallbackSuffix);
        }

        return voice;
    }

    private bool BeginGroupReply(Gathering gathering, CampusGroupTask group)
    {
        if (group.Participants.Count == 0 || group.PlayerResponded || gathering.GroupReplyStarted ||
            !gathering.Includes(_class.PlayerSeat))
        {
            return false;
        }

        gathering.GroupReplyStarted = true;
        // 59FC80 shuffles the accepted roster before choosing its first member.
        int speaker = group.Participants[0];
        for (int index = 1; index < group.Participants.Count; index++)
        {
            if (Draw() % (index + 1) == 0)
            {
                speaker = group.Participants[index];
            }
        }

        return PlayGroupSpeech(
            gathering,
            speaker,
            GroupReplyRow,
            null);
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
        double captionDuration = line.Caption.Length * CaptionSecondsPerCharacter;
        var duration = Math.Clamp(captionDuration, MinimumCaptionDurationSeconds, MaximumCaptionDurationSeconds);
        double startedAt = _clock;
        double voiceDuration = voice?.GetLength() ?? 0;
        gathering.GroupSpeechUntil = startedAt + Math.Max(duration, voiceDuration);
        PlayerGroupLineStarted?.Invoke(speakerSeat, line.Caption, voice);

        return true;
    }
}
