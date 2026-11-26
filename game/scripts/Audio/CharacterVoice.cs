using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Audio;

internal enum CharacterVoiceSource
{
    Member,
    Suffix,
}

internal readonly record struct CharacterVoiceAddress(string Name, CharacterVoiceSource Source);
internal readonly record struct CharacterVoiceClip(int Personality, CharacterVoiceAddress Address, CharacterVoiceAddress? Fallback = null);

// AA2Play 0x4EF800: changing the buffer frequency changes pitch and duration together.
internal static class CharacterVoice
{
    internal static AudioStream? LoadClip(Assets assets, CharacterVoiceClip? clip)
    {
        if (clip is not { } request)
            return null;

        return LoadAddress(request.Address) ?? (request.Fallback is { } fallback ? LoadAddress(fallback) : null);

        AudioStream? LoadAddress(CharacterVoiceAddress address)
        {
            return address.Source switch
            {
                CharacterVoiceSource.Member => LoadMember(assets, request.Personality, address.Name),
                CharacterVoiceSource.Suffix => LoadLine(assets, request.Personality, address.Name),
                _ => throw new ArgumentOutOfRangeException(nameof(address)),
            };
        }
    }

    internal static AudioStream? LoadMember(Assets assets, int personality, string file, string? archivedVoiceCode = null)
    {
        string? voiceCode = string.IsNullOrEmpty(archivedVoiceCode) ? assets.Personalities.Find(personality)?.VoiceCode : archivedVoiceCode;
        if (voiceCode is null || Path.GetExtension(file).ToLowerInvariant() is not (".wav" or ".ogg"))
            return null;

        return assets.VoiceAsset(OriginalPersonalityCatalog.VoicePack(personality, voiceCode), file);
    }

    internal static AudioStream? LoadLine(Assets assets, int personality, string suffix)
    {
        return assets.Personalities.Find(personality) is { } entry ? assets.VoiceAsset(OriginalPersonalityCatalog.VoicePack(personality, entry.VoiceCode), entry.VoiceCode + suffix + ".wav") : null;
    }

    internal static float PitchScale(int selector)
    {
        int pitchBits = selector switch
        {
            0 => 0x3f7139eb,
            1 => 0x3f78811b,
            3 => 0x3f83dc9c,
            4 => 0x3f87d70a,
            _ => 0x3f800000,
        };

        return BitConverter.Int32BitsToSingle(pitchBits);
    }

    internal static float PitchScale(RosterMember member)
    {
        return member.NativeCard is { } card ? PitchScale(RosterCard.ReadVoicePitchSelector(card.AsSpan(RosterCard.PreviewLength(card)))) : 1f;
    }
}
