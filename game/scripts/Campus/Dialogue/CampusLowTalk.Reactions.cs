internal sealed partial class CampusLowTalk
{
    private const int AnyReactionResponse = -1;
    private const int FemaleSpeechGender = 1;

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
            if (row.Role != phase || row.Response != AnyReactionResponse && row.Response != response)
            {
                continue;
            }

            var conditions = row.Conditions.Select(
                condition =>
                {
                    string computedToken = condition;
                    int computedSpeaker3 = speaker;
                    int computedListener3 = listener;
                    int? computedAbout2 = about;
                    global::ClassData computedDetails2 = details;
                    global::CampusSocialState computedSocial = social;
                    int? computedAction9 = action;
                    bool computedAnswerPhase = phase == "Ans";

                    return Matches(
                        computedToken,
                        computedSpeaker3,
                        computedListener3,
                        computedAbout2,
                        computedDetails2,
                        computedSocial,
                        action: computedAction9,
                        answerPhase: computedAnswerPhase);
                }).ToArray();
            if (conditions.Contains(false))
            {
                continue;
            }

            string suffix = member.Gender == FemaleSpeechGender ? row.Female : row.Male;

            if (!conditions.Contains(null) && suffix.EndsWith('_') &&
                suffix.All(
                    character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                string normalizedSuffix = suffix.ToLowerInvariant();

                return new CampusSpeechLine(speaker, voice, normalizedSuffix);
            }

            return null;
        }

        return null;
    }
}
