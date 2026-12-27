using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal readonly record struct CampusSpeechLine(int SpeakerSeat, int Personality, string Suffix, int? AboutSeat = null)
{
    internal CampusExchangeItemNames? ExchangeItemNames { get; init; }

    internal CharacterVoiceClip Voice(int variant) => new(Personality, new CharacterVoiceAddress(FormattableString.Invariant($"_{Suffix}{variant:D2}"), CharacterVoiceSource.Suffix));
}

internal sealed partial class CampusLowTalk
{
    private readonly Func<string, string, byte[]?> _readMember;

    private readonly Dictionary<int, ILookup<string, OriginalLowTalkRow>> _rows;

    internal CampusLowTalk(Func<string, string, byte[]?> readMember)
    {
        _readMember = readMember;
        _rows = OriginalConversationTables.ReadLowTalk(readMember).GroupBy(row => row.Action).ToDictionary(group => group.Key, group => group.ToLookup(row => row.Role, StringComparer.Ordinal));
    }

    internal IEnumerable<CampusSpeechLine> Select(CampusSocialOutcome outcome, ClassData details, CampusSocialState social)
    {
        // An accepted trade updates both cards before the queued dialogue plays.
        CampusExchangeItemNames? exchangeItemNames = outcome.Action == (int)CampusAction.ExchangeItems ? social.ReadExchangeItemNames(outcome.InitiatorSeat, outcome.RecipientSeat) : null;

        if (!_rows.TryGetValue(outcome.Action, out ILookup<string, OriginalLowTalkRow>? roles))
            yield break;

        foreach (IGrouping<string, OriginalLowTalkRow> rows in roles)
        {
            string role = rows.Key;
            bool answers = role is "Psv" or "Ans";

            if (role is "Win" or "Lose")
                continue;

            int speaker = answers ? outcome.RecipientSeat : outcome.InitiatorSeat;
            int listener = answers ? outcome.InitiatorSeat : outcome.RecipientSeat;

            if (!details.Roster.TryGetValue(speaker, out RosterMember? member) || VoiceCode(member.Personality) is null || (role == "Ans" && outcome.Response == (int)CampusResponse.Refused && outcome.Action is not (>= (int)CampusAction.ContestConversation and <= (int)CampusAction.ContestEncounter) && !CampusDialogueConditions.RetainsRepeatedRefusal(outcome.Action) && social.RecentAttempts(listener, speaker, outcome.Action) >= CampusDialogueConditions.RepeatedRefusalMinimumPriorAttempts))
                continue;

            OriginalLowTalkRow? row = FindSpeechRow(rows, outcome.Response, MatchCondition);

            if (SpeechSuffix(row, member.Gender) is { } suffix)
                yield return new CampusSpeechLine(speaker, member.Personality, suffix, outcome.AboutSeat)
                {
                    ExchangeItemNames = exchangeItemNames
                };

            bool? MatchCondition(string condition) => CampusDialogueConditions.Matches(condition, speaker, listener, outcome.AboutSeat, details, social, outcome.Action == (int)CampusAction.StudyAtHome ? true : null, outcome.Action, role == "Ans");
        }
    }

    //4419C0/441BB0 select each explicit role independently. Unlike Select,
    //these controllers have three participants and roles Re/Contest.
    internal CampusSpeechLine? ReactionPhase(int actionId, string phase, int response, int speaker, int listener, int about, ClassData details, CampusSocialState social)
    {
        if (!details.Roster.TryGetValue(speaker, out RosterMember? member) || VoiceCode(member.Personality) is null)
            return null;

        if (!_rows.TryGetValue(actionId, out ILookup<string, OriginalLowTalkRow>? roles))
            return null;

        OriginalLowTalkRow? row = FindSpeechRow(roles[phase], response, MatchCondition);

        return SpeechSuffix(row, member.Gender) is { } suffix ? new CampusSpeechLine(speaker, member.Personality, suffix, about) : null;

        bool? MatchCondition(string condition) => CampusDialogueConditions.Matches(condition, speaker, listener, about, details, social, actionId: actionId, answerPhase: phase == "Ans");
    }

    private static OriginalLowTalkRow? FindSpeechRow(IEnumerable<OriginalLowTalkRow> rows, int response, Func<string, bool?> matches)
    {
        foreach (OriginalLowTalkRow row in rows)
        {
            if (row.Response != OriginalConversationTables.AnyReactionResponse && row.Response != response)
                continue;

            // Evaluate every authored condition. A false skips the row, while an unknown in an otherwise matching row silences the phase.
            bool? matched = true;

            foreach (string condition in row.Conditions)
                matched &= matches(condition);

            if (matched != false)
                return matched == true ? row : null;
        }

        return null;
    }

    private static string? SpeechSuffix(OriginalLowTalkRow? row, int gender)
    {
        if (row is null)
            return null;

        string suffix = gender == CampusDialogueConditions.FemaleSpeechGender ? row.Female : row.Male;

        return suffix.EndsWith('_') && suffix.All(IsSuffixCharacter) ? suffix.ToLowerInvariant() : null;

        static bool IsSuffixCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';
    }
}