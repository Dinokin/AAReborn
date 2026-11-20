using System.Text;
using Godot;

internal sealed partial class CampusLowTalk
{
    private const int AnyReactionResponse = -1;
    private const int FemaleSpeechGender = 1;

    internal enum PublicVoiceCue
    {
        Escape = 0,
        FollowTimeout = 3,
    }

    internal static AudioStream? PublicVoice(int personality, PublicVoiceCue cue)
    {
        if (VoiceCode(personality) is null ||
            Assets.Instance.ReadMember("jg2p00_00_00", "jg2_05_00_000.lst") is not { } voiceTableData)
        {
            return null;
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(LowTalkCodePage)!;
        string text = encoding.GetString(voiceTableData);
        using var reader = new StringReader(text);
        for (int row = 0; row < (int)cue; row++)
            reader.ReadLine();

        string? file = reader.ReadLine()?.TrimEnd('\0');
        if (file is null || !file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            return null;

        string stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        string suffix = "_" + stem;

        return Assets.Instance.VoiceLine(personality, suffix);
    }

    //4419C0/441BB0 select each explicit role independently. Unlike Select,
    //these controllers have three participants and roles Re/Contest.
    internal CampusSpeechLine? ReactionPhase(
        int actionId,
        string phase,
        int response,
        int speaker,
        int listener,
        int about,
        ClassData details,
        CampusSocialState social)
    {
        if (!details.Roster.TryGetValue(speaker, out var member) || VoiceCode(member.Personality) is null)
        {
            return null;
        }

        foreach (var reactionRow in _rows[actionId])
        {
            if (reactionRow.Role != phase || reactionRow.Response != AnyReactionResponse && reactionRow.Response != response)
            {
                continue;
            }

            var conditions = reactionRow.Conditions.Select(
                condition =>
                {
                    string conditionToken = condition;
                    int conditionSpeakerSeat = speaker;
                    int conditionListenerSeat = listener;
                    int? conditionAboutSeat = about;
                    global::ClassData conditionDetails = details;
                    global::CampusSocialState conditionSocial = social;
                    int? conditionActionId = actionId;
                    bool isAnswerPhase = phase == "Ans";

                    return Matches(
                        conditionToken,
                        conditionSpeakerSeat,
                        conditionListenerSeat,
                        conditionAboutSeat,
                        conditionDetails,
                        conditionSocial,
                        actionId: conditionActionId,
                        answerPhase: isAnswerPhase);
                }).ToArray();
            if (conditions.Contains(false))
            {
                continue;
            }

            string suffix = member.Gender == FemaleSpeechGender ? reactionRow.Female : reactionRow.Male;

            if (!conditions.Contains(null) && suffix.EndsWith('_') &&
                suffix.All(
                    character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                string normalizedSuffix = suffix.ToLowerInvariant();

                return new CampusSpeechLine(speaker, member.Personality, normalizedSuffix);
            }

            return null;
        }

        return null;
    }
}
