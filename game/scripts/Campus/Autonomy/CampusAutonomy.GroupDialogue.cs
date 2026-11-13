internal sealed partial class CampusAutonomy
{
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
            49,
            null);
    }

    private bool PlayGroupSpeech(
        Gathering gathering,
        int seat,
        int row,
        int? subject)
    {
        if (!_class.Roster.TryGetValue(seat, out var speaker) ||
            CampusConversationLines.GroupLine(
                _class,
                speaker.Personality,
                row,
                subject) is not { } line)
        {
            return false;
        }

        var voice = line.LoadVoice(speaker.Personality);
        var duration = Math.Clamp(line.Caption.Length * 0.045, 0.8, 4);
        gathering.GroupSpeechUntil = _clock + Math.Max(duration, voice?.GetLength() ?? 0);
        PlayerGroupLineStarted?.Invoke(seat, line.Caption, voice);

        return true;
    }
}
