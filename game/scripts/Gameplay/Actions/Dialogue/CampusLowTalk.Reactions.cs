using AAReborn.Content.Original;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Audio;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusLowTalk
{
    private const int FemaleSpeechGender = 1;

    internal enum PublicVoiceCue
    {
        Escape = 0,
        ContestApproach = 1,
        EveningAcknowledgement = 2,
        FollowTimeout = 3,
        InterventionApproach = 4,
        JoinOrAlternateApproach = 6,
        TransferFarewell = 7,
    }

    internal static CharacterVoiceClip? PublicVoice(int personality, PublicVoiceCue cue, Func<string, string, byte[]?> readMember)
    {
        if (VoiceCode(personality) is null || OriginalConversationTables.ReadPublicVoiceFile((int)cue, readMember) is not { } file)
            return null;

        string stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        string suffix = "_" + stem;

        return new(personality, new(suffix, CharacterVoiceSource.Suffix));
    }

    internal CharacterVoiceClip? EncounterGroupProposalVoice(RosterMember member)
    {
        const int proposalRow = 8;
        const int MaleProposalGender = 0;
        const int VoiceExtensionLength = 4;
        const int alternateMalePersonality = 27;
        const string alternateMaleFile = "s04_k0_099_00_00.wav";
        const string maleFallbackSuffix = "_k0_048_00_00";
        if (OriginalConversationTables.ReadEncounterProposalFile(proposalRow, _readMember) is not { } file)
            return null;

        string suffix = "_" + file[..^VoiceExtensionLength];
        CharacterVoiceAddress? fallback = member.Gender != MaleProposalGender ? null : member.Personality == alternateMalePersonality
            ? new(alternateMaleFile, CharacterVoiceSource.Member)
            : new(maleFallbackSuffix, CharacterVoiceSource.Suffix);

        return new(member.Personality, new(suffix, CharacterVoiceSource.Suffix), fallback);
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
            if (reactionRow.Role != phase || reactionRow.Response != OriginalConversationTables.AnyReactionResponse && reactionRow.Response != response)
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
                    global::AAReborn.Gameplay.Class.ClassData conditionDetails = details;
                    global::AAReborn.Gameplay.Class.Social.CampusSocialState conditionSocial = social;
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

                return new CampusSpeechLine(speaker, member.Personality, normalizedSuffix, about);
            }

            return null;
        }

        return null;
    }
}
