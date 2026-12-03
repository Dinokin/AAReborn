using AAReborn.Audio;
using AAReborn.Formats.Mmd;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Mmd;

public sealed partial class MmdPlayer
{
    private static readonly bool SupportsMp3 = ClassDB.ClassExists(nameof(AudioStreamMP3));
    private static readonly string[] AudioFilters = [SupportsMp3 ? "*.wav,*.ogg,*.mp3;Audio files" : "*.wav,*.ogg;Audio files"];
    private readonly AudioStreamPlayer _soundtrack = new();
    private double _audioEndFrame;
    private double _outputLatency;

    private void LoadSoundtrack(Stream source, string name)
    {
        byte[] bytes;
        if (source.CanSeek)
        {
            long length = source.Length;
            if (length > Array.MaxLength)
                throw new InvalidDataException("The audio file is too large.");

            bytes = GC.AllocateUninitializedArray<byte>((int)length);
            source.ReadExactly(bytes);
        }
        else
        {
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        AudioStream? stream;
        if (bytes.AsSpan().StartsWith("RIFF"u8) || bytes.AsSpan().StartsWith("OggS"u8))
            stream = AudioDecoder.Decode(bytes, name, externalSoundtrack: true);
        else if (SupportsMp3 && (bytes.AsSpan().StartsWith("ID3"u8) || bytes is [0xff, >= 0xe0, ..]))
            stream = AudioStreamMP3.LoadFromBuffer(bytes);
        else
            throw new InvalidDataException("Unsupported audio file.");

        double lengthSeconds = stream?.GetLength() ?? 0;
        if (stream is null || !double.IsFinite(lengthSeconds) || lengthSeconds <= 0)
            throw new InvalidDataException("The audio file has no playable sound.");

        if (stream is AudioStreamWav wave)
            wave.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        else if (stream is AudioStreamOggVorbis vorbis)
            vorbis.Loop = false;

        _soundtrack.Stream = stream;
        _audioEndFrame = lengthSeconds * VmdMotion.FramesPerSecond;
    }

    private void SyncSoundtrack()
    {
        if (!_playing || _dragging || _frame >= _audioEndFrame)
        {
            _soundtrack.Stop();
            return;
        }

        _soundtrack.VolumeDb = GameSettings.Instance?.ChannelVolumeDb("bgm") ?? 0;
        _outputLatency = AudioServer.GetOutputLatency();
        _soundtrack.Play((float)(_frame / VmdMotion.FramesPerSecond));
    }

    private double SoundtrackFrame()
    {
        // The mix cursor leads the speakers by the device latency and can jitter between physics ticks.
        double audibleSeconds = _soundtrack.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - _outputLatency;

        return Math.Max(_frame, Math.Min(audibleSeconds * VmdMotion.FramesPerSecond, _audioEndFrame));
    }
}
