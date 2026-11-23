using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Audio;

namespace AAReborn.Gameplay.Actions.Dialogue;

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
            ReadVoiceCueTable() is not { } voiceTableData)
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

        return CharacterVoice.LoadLine(Assets.Instance, personality, suffix);
    }

    internal static AudioStream? EncounterGroupProposalVoice(RosterMember member)
    {
        const int proposalRow = 8;
        const int MaleProposalGender = 0;
        const int VoiceExtensionLength = 4;
        const int alternateMalePersonality = 27;
        const string alternateMaleFile = "s04_k0_099_00_00.wav";
        const string maleFallbackSuffix = "_k0_048_00_00";
        if (ReadVoiceCueTable() is not { } proposalTableBytes)
        {
            return null;
        }

        var rows = Encoding.ASCII.GetString(proposalTableBytes).Split('\n', StringSplitOptions.TrimEntries);
        if (rows.Length <= proposalRow || !rows[proposalRow].EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string suffix = "_" + rows[proposalRow][..^VoiceExtensionLength];
        var voice = CharacterVoice.LoadLine(Assets.Instance, member.Personality, suffix);
        if (voice is not null || member.Gender != MaleProposalGender)
            return voice;

        return member.Personality == alternateMalePersonality
            ? CharacterVoice.LoadMember(Assets.Instance, member.Personality, alternateMaleFile)
            : CharacterVoice.LoadLine(Assets.Instance, member.Personality, maleFallbackSuffix);
    }

    private static byte[]? ReadVoiceCueTable()
    {
        return Assets.Instance.ReadMember("jg2p00_00_00", "jg2_05_00_000.lst");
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

                return new CampusSpeechLine(speaker, member.Personality, normalizedSuffix);
            }

            return null;
        }

        return null;
    }
}
