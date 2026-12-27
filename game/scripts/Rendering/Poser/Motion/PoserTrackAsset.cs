using AAReborn.Audio;
using AAReborn.Formats.Mmd;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser.Motion;

internal sealed record PoserTrackAsset(string Source, VmdMotion? Motion, AudioStream? Sound, double SoundLength = 0)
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
        AudioStream? sound = source.Virtual ? LoadBuffer(source.Read(), source.Name) : LoadLocal(source);
        double length = sound?.GetLength() ?? 0;

        if (sound is null || !double.IsFinite(length) || length <= 0)
            throw new InvalidDataException("The soundtrack has no playable audio.");

        if (sound is AudioStreamWav wave)
            wave.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        else if (sound is AudioStreamOggVorbis vorbis)
            vorbis.Loop = false;

        return new PoserTrackAsset(path, null, sound, length);
    }

    private static AudioStream? LoadLocal(PoserAssetSource source)
    {
        using Stream input = source.OpenRead();
        Span<byte> probe = stackalloc byte[AudioDecoder.EncodingProbeBytes];
        int count = input.ReadAtLeast(probe, probe.Length, false);
        ReadOnlySpan<byte> header = probe[..count];

        if (SupportsMp3 && IsMp3(header))
            return AudioStreamMP3.LoadFromFile(source.Reference);

        if (AudioDecoder.IsVorbis(header))
        {
            var vorbis = AudioStreamOggVorbis.LoadFromFile(source.Reference);

            if (vorbis is null)
                throw new InvalidDataException($"Could not decode '{source.Name}'. Godot could not load the audio stream.");

            vorbis.ResourceName = source.Name;

            return vorbis;
        }

        long length = input.Length;

        if (length > Array.MaxLength || length < count)
            throw new IOException($"Invalid soundtrack length for '{source.Name}'.");

        byte[] bytes = GC.AllocateUninitializedArray<byte>((int)length);
        header.CopyTo(bytes);
        input.ReadExactly(bytes.AsSpan(count));

        return LoadBuffer(bytes, source.Name);
    }

    private static AudioStream? LoadBuffer(byte[] bytes, string name)
    {
        if (bytes.AsSpan().StartsWith("RIFF"u8) || bytes.AsSpan().StartsWith("OggS"u8))
            return AudioDecoder.Decode(bytes, name, true);

        if (SupportsMp3 && IsMp3(bytes))
            return AudioStreamMP3.LoadFromBuffer(bytes);

        throw new InvalidDataException("Unsupported soundtrack format.");
    }

    private static bool IsMp3(ReadOnlySpan<byte> header) => header.StartsWith("ID3"u8) || header is [0xff, >= 0xe0, ..];
}