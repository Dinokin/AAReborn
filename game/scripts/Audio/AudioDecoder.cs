using System.Buffers.Binary;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Audio;

internal static class AudioDecoder
{
    private const int RiffLengthOffset = 4;
    private const int RiffPrefixBytes = 8;
    private const int WaveHeaderBytes = 12;
    private const int WaveChunkHeaderBytes = 8;
    private const int WaveChunkLengthOffset = 4;
    private const int WavePcmFormatBytes = 16;
    private const int WaveChannelsOffset = 2;
    private const int WaveRateOffset = 4;
    private const int WaveBitsPerSampleOffset = 14;
    private const int BitsPerByte = 8;
    private const int OpusRate = 48000;
    private const int StereoChannels = 2;
    private const int OggSegmentCountOffset = 26;
    private const int OggHeaderBytes = 27;
    private const int OpusSignatureLength = 8;
    internal const int EncodingProbeBytes = OggHeaderBytes + byte.MaxValue + OpusSignatureLength;

    internal static void LoopWaveToEnd(AudioStreamWav wave, int firstFrame)
    {
        // Godot's WAV mixer can read the loop's end frame.
        int lastFrame = (int)Math.Round(wave.GetLength() * wave.MixRate) - 1;

        if (lastFrame <= 0)
        {
            wave.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;

            return;
        }

        wave.LoopBegin = firstFrame >= 0 && firstFrame < lastFrame ? firstFrame : 0;
        wave.LoopEnd = lastFrame;
        wave.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
    }

    public static AudioStream Decode(byte[] bytes, string name, bool externalSoundtrack = false) => DecodeClip(bytes, name, false, externalSoundtrack).Stream;

    internal static DecodedAudio DecodeClip(byte[] bytes, string name, bool keepSamples, bool externalSoundtrack = false)
    {
        try
        {
            AudioEncoding encoding = ReadEncoding(bytes);
            DecodedAudio decoded = encoding == AudioEncoding.Opus ? DecodeOpus(bytes, externalSoundtrack, keepSamples) : new DecodedAudio(LoadStream(bytes, encoding));
            decoded.Stream.ResourceName = name;

            return decoded;
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"Could not decode '{name}'. {error.Message}", error);
        }
    }

    internal static double ReadDuration(byte[] bytes, string name)
    {
        try
        {
            AudioEncoding encoding = ReadEncoding(bytes);

            switch (encoding)
            {
                case AudioEncoding.Wave when ReadPcmWaveDuration(bytes) is { } duration:
                    return duration;
                case AudioEncoding.Opus:
                    return (double)NativeAnimation.ReadOpus(bytes, false).Frames / OpusRate;
                case AudioEncoding.Wave or AudioEncoding.Vorbis:
                    using (AudioStream stream = LoadStream(bytes, encoding))
                    {
                        return stream.GetLength();
                    }
                default:
                    throw new ArgumentOutOfRangeException(nameof(encoding));
            }
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"Could not decode '{name}'. {error.Message}", error);
        }
    }

    internal static bool IsVorbis(ReadOnlySpan<byte> header) => header.StartsWith("OggS"u8) && FirstPacket(header).StartsWith("\x01vorbis"u8);

    private static ReadOnlySpan<byte> FirstPacket(ReadOnlySpan<byte> bytes) => bytes.Length > OggHeaderBytes && bytes.Length >= OggHeaderBytes + bytes[OggSegmentCountOffset] ? bytes[(OggHeaderBytes + bytes[OggSegmentCountOffset])..] : [];

    private static AudioEncoding ReadEncoding(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= WaveHeaderBytes && bytes.StartsWith("RIFF"u8) && bytes[RiffPrefixBytes..].StartsWith("WAVE"u8))
            return AudioEncoding.Wave;

        if (!bytes.StartsWith("OggS"u8))
            throw new InvalidDataException("Expected RIFF/WAVE, Ogg Vorbis, or Ogg Opus audio.");

        ReadOnlySpan<byte> firstPacket = FirstPacket(bytes);

        if (firstPacket.StartsWith("OpusHead"u8))
            return AudioEncoding.Opus;

        if (firstPacket.StartsWith("\x01vorbis"u8))
            return AudioEncoding.Vorbis;

        throw new InvalidDataException("Unsupported or truncated Ogg audio header.");
    }

    private static AudioStream LoadStream(byte[] bytes, AudioEncoding encoding)
    {
        AudioStream? stream = encoding switch
        {
            AudioEncoding.Wave => AudioStreamWav.LoadFromBuffer(NormalizeWave(bytes)),
            AudioEncoding.Vorbis => AudioStreamOggVorbis.LoadFromBuffer(bytes),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };

        return stream ?? throw new InvalidDataException("Godot could not load the audio stream.");
    }

    private static double? ReadPcmWaveDuration(ReadOnlySpan<byte> wave)
    {
        ReadOnlySpan<byte> formatChunk = wave[WaveHeaderBytes..];

        if (formatChunk.Length < WaveChunkHeaderBytes + WavePcmFormatBytes + WaveChunkHeaderBytes || !formatChunk.StartsWith("fmt "u8) || BinaryPrimitives.ReadUInt32LittleEndian(formatChunk[WaveChunkLengthOffset..]) != WavePcmFormatBytes)
            return null;

        ReadOnlySpan<byte> format = formatChunk[WaveChunkHeaderBytes..];
        ReadOnlySpan<byte> dataChunk = format[WavePcmFormatBytes..];

        if (!dataChunk.StartsWith("data"u8))
            return null;

        uint dataBytes = BinaryPrimitives.ReadUInt32LittleEndian(dataChunk[WaveChunkLengthOffset..]);
        int remainingBytes = dataChunk.Length - WaveChunkHeaderBytes;

        if (remainingBytes != dataBytes && remainingBytes != (long)dataBytes + (dataBytes & 1))
            return null;

        int channels = BinaryPrimitives.ReadUInt16LittleEndian(format[WaveChannelsOffset..]);
        int rate = BinaryPrimitives.ReadInt32LittleEndian(format[WaveRateOffset..]);
        int bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(format[WaveBitsPerSampleOffset..]);

        bool supported = (WaveEncoding)BinaryPrimitives.ReadUInt16LittleEndian(format) switch
        {
            WaveEncoding.Pcm => bitsPerSample is 8 or 16 or 24 or 32,
            WaveEncoding.IeeeFloat => bitsPerSample is 32 or 64,
            _ => false
        };

        if (!supported || channels is not (1 or StereoChannels) || rate <= 0)
            return null;

        return (double)(dataBytes / channels / (bitsPerSample / BitsPerByte)) / rate;
    }

    private static byte[] NormalizeWave(byte[] bytes)
    {
        if ((bytes.Length & 1) == 0)
        {
            Span<byte> originalRiffLengthField = bytes.AsSpan(RiffLengthOffset);

            if (BinaryPrimitives.ReadUInt32LittleEndian(originalRiffLengthField) == bytes.Length - RiffPrefixBytes)
                return bytes;
        }

        // Some original effects underreport the RIFF size or omit the final chunk's pad byte.
        // Validate the chunk boundaries before repairing the container in memory.
        var needsPadding = false;

        for (int chunkOffset = WaveHeaderBytes; chunkOffset < bytes.Length;)
        {
            Span<byte> chunk = bytes.AsSpan(chunkOffset);

            if (chunk.Length < WaveChunkHeaderBytes)
                throw new InvalidDataException("Truncated WAV chunk header.");

            Span<byte> chunkLengthField = chunk[WaveChunkLengthOffset..];
            uint chunkPayloadLength = BinaryPrimitives.ReadUInt32LittleEndian(chunkLengthField);

            if (chunkPayloadLength > chunk.Length - WaveChunkHeaderBytes)
                throw new InvalidDataException("Truncated WAV chunk payload.");

            chunkOffset += WaveChunkHeaderBytes + (int)chunkPayloadLength;

            if ((chunkPayloadLength & 1) != 0)
            {
                if (chunkOffset == bytes.Length)
                    needsPadding = true;
                else
                    chunkOffset++;
            }
        }

        var normalized = new byte[checked(bytes.Length + (needsPadding ? 1 : 0))];
        bytes.CopyTo(normalized, 0);
        Span<byte> riffLengthField = normalized.AsSpan(RiffLengthOffset);
        int riffPayloadLength = normalized.Length - RiffPrefixBytes;
        BinaryPrimitives.WriteInt32LittleEndian(riffLengthField, riffPayloadLength);

        return normalized;
    }

    private static DecodedAudio DecodeOpus(ReadOnlySpan<byte> bytes, bool soundtrack, bool keepSamples)
    {
        if (keepSamples)
            return DecodeOpusWithSamples(bytes, soundtrack);

        var stream = new AudioStreamWav();

        try
        {
            NativeAnimation.ReadOpus(bytes, soundtrack, stream: stream);

            return new DecodedAudio(stream);
        }
        catch
        {
            stream.Dispose();

            throw;
        }
    }

    private static DecodedAudio DecodeOpusWithSamples(ReadOnlySpan<byte> bytes, bool soundtrack)
    {
        NativeAnimation.OpusLength audio = NativeAnimation.ReadOpus(bytes, soundtrack);
        byte[] pcm = GC.AllocateUninitializedArray<byte>(checked(audio.Frames * audio.Channels * sizeof(short)));

        if (NativeAnimation.ReadOpus(bytes, soundtrack, pcm) != audio)
            throw new InvalidDataException("Unexpected Ogg Opus sample count.");

        var stream = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = OpusRate,
            Stereo = audio.Channels == StereoChannels,
            Data = pcm
        };

        return new DecodedAudio(stream, pcm);
    }

    internal readonly record struct DecodedAudio(AudioStream Stream, byte[]? Pcm = null);

    private enum AudioEncoding
    {
        Wave,
        Vorbis,
        Opus
    }

    private enum WaveEncoding : ushort
    {
        Pcm = 1,
        IeeeFloat = 3
    }
}