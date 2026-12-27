namespace AAReborn.Audio;

internal enum CharacterVoiceSource
{
    Member = 0,
    Suffix = 1
}

internal readonly record struct CharacterVoiceAddress(string Name, CharacterVoiceSource Source);
internal readonly record struct CharacterVoiceClip(int Personality, CharacterVoiceAddress Address, CharacterVoiceAddress? Fallback = null);