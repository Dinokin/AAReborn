using AAReborn.Audio;
using AAReborn.Formats.Mmd;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed record PoserTrackAsset(string Source, VmdMotion? Motion, AudioStream? Sound)
{
    internal static bool SupportsMp3 { get; } = ClassDB.ClassExists(nameof(AudioStreamMP3));

    internal static PoserTrackAsset LoadMotion(string path)
    {
        using var source = new PoserAssetSource(path);
        using Stream input = source.OpenRead();

        return new PoserTrackAsset(path, VmdMotion.Read(input), null);
    }

    internal static PoserTrackAsset LoadSound(string path)
    {
        using var source = new PoserAssetSource(path);
        byte[] bytes = source.Read();
        AudioStream? sound;

        if (bytes.AsSpan().StartsWith("RIFF"u8) || bytes.AsSpan().StartsWith("OggS"u8))
            sound = AudioDecoder.Decode(bytes, source.Name, true);
        else if (SupportsMp3 && (bytes.AsSpan().StartsWith("ID3"u8) || bytes is [0xff, >= 0xe0, ..]))
            sound = AudioStreamMP3.LoadFromBuffer(bytes);
        else
            throw new InvalidDataException("Unsupported soundtrack format.");

        if (sound is null || !double.IsFinite(sound.GetLength()) || sound.GetLength() <= 0)
            throw new InvalidDataException("The soundtrack has no playable audio.");

        if (sound is AudioStreamWav wave)
            wave.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        else if (sound is AudioStreamOggVorbis vorbis)
            vorbis.Loop = false;

        return new PoserTrackAsset(path, null, sound);
    }
}