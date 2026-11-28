using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Audio;

internal static class KaraokeAudio
{
    internal static AudioStream? LoadRandomTrack(Assets assets, int personality)
    {
        return assets.LoadKaraokeTrack(personality, Random.Shared.Next);
    }
}
