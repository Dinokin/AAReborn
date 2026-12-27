using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Audio;

internal enum CharacterVoiceSource
{
    Member,
    Suffix
}

internal readonly record struct CharacterVoiceAddress(string Name, CharacterVoiceSource Source);
internal readonly record struct CharacterVoiceClip(int Personality, CharacterVoiceAddress Address, CharacterVoiceAddress? Fallback = null);
internal readonly record struct PreparedCharacterVoice(double? Duration, AudioStream? Stream = null);
internal sealed record PreparedDialogueVoice(AudioStream Stream, VoiceMouth? Mouth);

internal enum VoicePreparation
{
    Duration,
    Playback
}

// AA2Play 0x4EF800: changing the buffer frequency changes pitch and duration together.
internal static class CharacterVoice
{
    internal static Task<PreparedCharacterVoice> PrepareClip(Assets assets, CharacterVoiceClip clip, VoicePreparation preparation)
    {
        PersonalityResource? primary = ResolveAddress(assets, clip.Personality, clip.Address);
        PersonalityResource? fallback = clip.Fallback is { } address ? ResolveAddress(assets, clip.Personality, address) : null;

        return assets.PrepareCampusVoice(primary, fallback, preparation);
    }

    internal static AudioStream? LoadClip(Assets assets, CharacterVoiceClip? clip)
    {
        if (clip is not { } request)
            return null;

        return LoadAddress(request.Address) ?? (request.Fallback is { } fallback ? LoadAddress(fallback) : null);

        AudioStream? LoadAddress(CharacterVoiceAddress address) => ResolveAddress(assets, request.Personality, address) is { } resource ? assets.VoiceAsset(resource.Pack, resource.Member) : null;
    }

    internal static PersonalityResource? ResolveMember(Assets assets, int personality, string file, string? archivedVoiceCode = null) => ResolveAddress(assets, personality, new CharacterVoiceAddress(file, CharacterVoiceSource.Member), archivedVoiceCode);

    internal static AudioStream? LoadLine(Assets assets, int personality, string suffix) => ResolveLine(assets, personality, suffix) is { } resource ? assets.VoiceAsset(resource.Pack, resource.Member) : null;

    internal static PersonalityResource? ResolveLine(Assets assets, int personality, string suffix) => ResolveAddress(assets, personality, new CharacterVoiceAddress(suffix, CharacterVoiceSource.Suffix));

    private static PersonalityResource? ResolveAddress(Assets assets, int personality, CharacterVoiceAddress address, string? archivedVoiceCode = null)
    {
        string? voiceCode = string.IsNullOrEmpty(archivedVoiceCode) ? assets.Personalities.Find(personality)?.VoiceCode : archivedVoiceCode;

        if (voiceCode is null)
            return null;

        string pack = OriginalPersonalityCatalog.VoicePack(personality, voiceCode);

        return address.Source switch
        {
            CharacterVoiceSource.Member => Path.GetExtension(address.Name).ToLowerInvariant() is ".wav" or ".ogg" ? new PersonalityResource(pack, address.Name) : null,
            CharacterVoiceSource.Suffix => new PersonalityResource(pack, voiceCode + address.Name + ".wav"),
            _ => throw new ArgumentOutOfRangeException(nameof(address))
        };
    }

    internal static float PitchScale(int selector)
    {
        int pitchBits = selector switch
        {
            0 => 0x3f7139eb,
            1 => 0x3f78811b,
            3 => 0x3f83dc9c,
            4 => 0x3f87d70a,
            _ => 0x3f800000
        };

        return BitConverter.Int32BitsToSingle(pitchBits);
    }

    internal static float PitchScale(RosterMember member) => member.NativeCard is { } card ? PitchScale(RosterCard.ReadVoicePitchSelector(card.AsSpan(RosterCard.PreviewLength(card)))) : 1f;
}