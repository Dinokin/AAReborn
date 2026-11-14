internal sealed partial class CampusLowTalk
{
    //4419C0/441BB0 select each explicit role independently. Unlike Select,
    //these controllers have three participants and roles Re/Contest.
    internal CampusSpeechLine? ReactionPhase(
        int action,
        string phase,
        int response,
        int speaker,
        int listener,
        int about,
        ClassData details,
        CampusSocialState social)
    {
        if (!details.Roster.TryGetValue(speaker, out var member) || VoiceCode(member.Personality) is not { } voice)
        {
            return null;
        }

        foreach (var row in _rows[action])
        {
            if (row.Role != phase || row.Response != -1 && row.Response != response)
            {
                continue;
            }

            var conditions = row.Conditions.Select(
                condition => Matches(
                    condition,
                    speaker,
                    listener,
                    about,
                    details,
                    social,
                    action: action,
                    answerPhase: phase == "Ans")).ToArray();
            if (conditions.Contains(false))
            {
                continue;
            }

            string suffix = member.Gender == 1 ? row.Female : row.Male;

            return !conditions.Contains(null) && suffix.EndsWith('_') &&
                suffix.All(
                    character => char.IsAsciiLetterOrDigit(character) || character == '_')
                ? new CampusSpeechLine(speaker, voice, suffix.ToLowerInvariant()) : null;
        }

        return null;
    }
}
