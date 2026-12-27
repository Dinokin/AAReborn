using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Content.Original;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusLowTalk
{
    internal static string? VoiceCode(int personality) => Assets.Instance.Personalities.Find(personality)?.VoiceCode;

    internal static CharacterVoiceClip? PublicVoice(int personality, PublicVoiceCue cue, Func<string, string, byte[]?> readMember)
    {
        if (VoiceCode(personality) is null || OriginalConversationTables.ReadPublicVoiceFile((int)cue, readMember) is not { } file)
            return null;

        string stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        string suffix = "_" + stem;

        return new CharacterVoiceClip(personality, new CharacterVoiceAddress(suffix, CharacterVoiceSource.Suffix));
    }

    internal CharacterVoiceClip? EncounterGroupProposalVoice(RosterMember member)
    {
        const int MaleProposalGender = 0;
        const int VoiceExtensionLength = 4;
        const int alternateMalePersonality = 27;
        const string alternateMaleFile = "s04_k0_099_00_00.wav";
        const string maleFallbackSuffix = "_k0_048_00_00";

        if (OriginalConversationTables.ReadEncounterProposalFile(_readMember) is not { } file)
            return null;

        string suffix = "_" + file[..^VoiceExtensionLength];
        CharacterVoiceAddress? fallback = member.Gender != MaleProposalGender ? null : member.Personality == alternateMalePersonality ? new CharacterVoiceAddress(alternateMaleFile, CharacterVoiceSource.Member) : new CharacterVoiceAddress(maleFallbackSuffix, CharacterVoiceSource.Suffix);

        return new CharacterVoiceClip(member.Personality, new CharacterVoiceAddress(suffix, CharacterVoiceSource.Suffix), fallback);
    }

    internal enum PublicVoiceCue
    {
        Escape = 0,
        ContestApproach = 1,
        EveningAcknowledgement = 2,
        FollowTimeout = 3,
        InterventionApproach = 4,
        JoinOrAlternateApproach = 6,
        TransferFarewell = 7
    }
}