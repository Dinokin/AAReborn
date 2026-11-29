using System.Buffers;
using System.Buffers.Binary;
using Concentus;
using Godot;

namespace AAReborn.Audio;

internal static class AudioDecoder
{
    private enum OggPageFlags : byte
    {
        None = 0,
        Continuation = 1,
        Beginning = 2,
        End = 4
    }

    private readonly ref struct OpusPacket(ReadOnlySpan<byte> encodedPayload, OggPageFlags flags)
    {
        internal ReadOnlySpan<byte> EncodedPayload { get; } = encodedPayload;
        internal OggPageFlags Flags { get; } = flags;
    }

    private const int RiffLengthOffset = 4;
    private const int RiffPrefixBytes = 8;
    private const int WaveHeaderBytes = 12;
    private const int WaveChunkHeaderBytes = 8;
    private const int WaveChunkLengthOffset = 4;
    private const int OpusRate = 48000;
    private const int MaxPacketFrames = 5760;
    private const int StereoChannels = 2;
    private const int PcmFrameBytes = StereoChannels * sizeof(short);
    private const int OpusHeaderBytes = 19;
    private const int OpusVersionOffset = 8;
    private const int OpusVersion = 1;
    private const int OpusChannelsOffset = 9;
    private const int OpusPreSkipOffset = 10;
    private const int OpusGainOffset = 16;
    private const int OpusMappingFamilyOffset = 18;
    private const int OggMinimumPageBytes = 28;
    private const int OggFlagsOffset = 5;
    private const int OggSerialOffset = 14;
    private const int OggSequenceOffset = 18;
    private const int OggSegmentCountOffset = 26;
    private const int OggHeaderBytes = 27;
    private const int OggFullSegmentBytes = byte.MaxValue;

    static AudioDecoder()
    {
        OpusCodecFactory.AttemptToUseNativeLibrary = false;
    }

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

    public static AudioStream Decode(byte[] bytes, string name)
    {
        try
        {
            ReadOnlySpan<byte> encodedAudioSpan = bytes;
            AudioStream? stream;

            if (encodedAudioSpan.Length >= WaveHeaderBytes && encodedAudioSpan.StartsWith("RIFF"u8) && encodedAudioSpan[RiffPrefixBytes..].StartsWith("WAVE"u8))
            {
                var normalizedWaveBytes = NormalizeWave(bytes);
                stream = AudioStreamWav.LoadFromBuffer(normalizedWaveBytes);
            }
            else if (encodedAudioSpan.StartsWith("OggS"u8))
            {
                var firstPacket = encodedAudioSpan.Length > OggHeaderBytes && encodedAudioSpan.Length >= OggHeaderBytes + encodedAudioSpan[OggSegmentCountOffset]
                    ? encodedAudioSpan[(OggHeaderBytes + encodedAudioSpan[OggSegmentCountOffset])..]
                    : ReadOnlySpan<byte>.Empty;

                if (firstPacket.StartsWith("OpusHead"u8))
                    stream = DecodeOpus(encodedAudioSpan);
                else if (firstPacket.StartsWith("\x01vorbis"u8))
                    stream = AudioStreamOggVorbis.LoadFromBuffer(bytes);
                else
                    throw new InvalidDataException("Unsupported or truncated Ogg audio header.");
            }
            else
            {
                throw new InvalidDataException("Expected RIFF/WAVE, Ogg Vorbis, or MiniPPX Opus audio.");
            }

            if (stream is null)
                throw new InvalidDataException("Godot could not load the audio stream.");

            stream.ResourceName = name;

            return stream;
        }
        catch (Exception error) when (error is InvalidDataException or OpusException)
        {
            var decodeFailureMessage = $"Could not decode '{name}'. {error.Message}";
            throw new InvalidDataException(decodeFailureMessage, error);
        }
    }

    private static byte[] NormalizeWave(byte[] bytes)
    {
        if ((bytes.Length & 1) == 0)
        {
            var originalRiffLengthField = bytes.AsSpan(RiffLengthOffset);
            if (BinaryPrimitives.ReadUInt32LittleEndian(originalRiffLengthField) == bytes.Length - RiffPrefixBytes)
                return bytes;
        }

        // Some original effects underreport the RIFF size or omit the final chunk's pad byte.
        // Validate the chunk boundaries before repairing the container in memory.
        var needsPadding = false;
        for (var chunkOffset = WaveHeaderBytes; chunkOffset < bytes.Length;)
        {
            var chunk = bytes.AsSpan(chunkOffset);
            if (chunk.Length < WaveChunkHeaderBytes)
                throw new InvalidDataException("Truncated WAV chunk header.");

            var chunkLengthField = chunk[WaveChunkLengthOffset..];
            var chunkPayloadLength = BinaryPrimitives.ReadUInt32LittleEndian(chunkLengthField);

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
        var riffLengthField = normalized.AsSpan(RiffLengthOffset);
        var riffPayloadLength = normalized.Length - RiffPrefixBytes;
        BinaryPrimitives.WriteInt32LittleEndian(riffLengthField, riffPayloadLength);

        return normalized;
    }

    private static AudioStreamWav DecodeOpus(ReadOnlySpan<byte> oggOpusBytes)
    {
        var pageOffset = 0;
        var sequence = 0;
        var headerSequence = sequence++;
        var headPacket = ReadOpusPacket(oggOpusBytes, ref pageOffset, headerSequence);
        var head = headPacket.EncodedPayload;
        var flags = headPacket.Flags;
        if (flags != OggPageFlags.Beginning || head.Length != OpusHeaderBytes || !head.StartsWith("OpusHead"u8) ||
            head[OpusVersionOffset] != OpusVersion || head[OpusChannelsOffset] is not (1 or StereoChannels) ||
            head[OpusGainOffset] != 0 || head[OpusGainOffset + 1] != 0 || head[OpusMappingFamilyOffset] != 0)
            throw new InvalidDataException("Unsupported MiniPPX Opus identification packet.");

        int channels = head[OpusChannelsOffset];
        var preSkipBytes = head[OpusPreSkipOffset..];
        int skip = BinaryPrimitives.ReadUInt16LittleEndian(preSkipBytes);
        var tagsSequence = sequence++;
        var tagsPacket = ReadOpusPacket(oggOpusBytes, ref pageOffset, tagsSequence);
        var tags = tagsPacket.EncodedPayload;

        flags = tagsPacket.Flags;
        if (flags != OggPageFlags.None || !tags.StartsWith("OpusTags"u8))
            throw new InvalidDataException("Missing MiniPPX Opus tags.");

        using var decoder = OpusCodecFactory.CreateDecoder(OpusRate, channels);
        var initialCapacity = Math.Min(oggOpusBytes.Length, MaxPacketFrames) * PcmFrameBytes;
        var pcmOutput = new ArrayBufferWriter<byte>(initialCapacity);
        var samples = new short[MaxPacketFrames * channels];
        while (pageOffset < oggOpusBytes.Length)
        {
            var packetSequence = sequence++;
            var packet = ReadOpusPacket(oggOpusBytes, ref pageOffset, packetSequence);

            flags = packet.Flags;
            if (flags is not (OggPageFlags.None or OggPageFlags.End) || (flags == OggPageFlags.End) != (pageOffset == oggOpusBytes.Length))
            {
                var invalidPageFlagsMessage = $"Invalid Opus page flags at page {sequence - 1}.";
                throw new InvalidDataException(invalidPageFlagsMessage);
            }

            var frames = decoder.Decode(packet.EncodedPayload, samples, MaxPacketFrames);
            var sampleCount = frames * channels;

            if (sampleCount <= skip || skip % channels != 0)
            {
                var invalidAudioSamplesMessage = $"Invalid Opus audio at page {sequence - 1} ({frames} frames, preskip {skip}).";
                throw new InvalidDataException(invalidAudioSamplesMessage);
            }

            // MiniPPX skips scalar samples only at the start and keeps the encoded tail padding.
            // This also preserves the length of clips with the original encoder's short granule clock.
            var byteCount = (sampleCount - skip) * sizeof(short);
            var pcmBytes = pcmOutput.GetSpan(byteCount);

            for (var i = skip; i < sampleCount; i++)
            {
                var sampleOffset = (i - skip) * sizeof(short);
                var sampleBytes = pcmBytes[sampleOffset..];
                BinaryPrimitives.WriteInt16LittleEndian(sampleBytes, samples[i]);
            }

            pcmOutput.Advance(byteCount);
            skip = 0;
        }

        if (flags != OggPageFlags.End || pcmOutput.WrittenCount == 0)
            throw new InvalidDataException("Missing MiniPPX Opus end page.");

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = OpusRate,
            Stereo = channels == StereoChannels,
            Data = pcmOutput.WrittenSpan.ToArray(),
        };
    }

    // The original MiniPPX encoder writes one complete packet per Ogg page.
    private static OpusPacket ReadOpusPacket(ReadOnlySpan<byte> oggOpusBytes, ref int pageOffset, int sequence)
    {
        var page = oggOpusBytes[pageOffset..];
        var invalidPage = page.Length < OggMinimumPageBytes || !page.StartsWith("OggS\0"u8);

        if (!invalidPage)
        {
            var sequenceField = page[OggSequenceOffset..];
            invalidPage = BinaryPrimitives.ReadInt32LittleEndian(sequenceField) != sequence;

            if (!invalidPage)
            {
                var pageSerial = page.Slice(OggSerialOffset, sizeof(uint));
                var streamSerial = oggOpusBytes.Slice(OggSerialOffset, sizeof(uint));
                invalidPage = !pageSerial.SequenceEqual(streamSerial);
            }
        }

        if (invalidPage)
        {
            var invalidOggPageMessage = $"Invalid Ogg page {sequence}.";
            throw new InvalidDataException(invalidOggPageMessage);
        }

        var flags = (OggPageFlags)page[OggFlagsOffset];
        int segments = page[OggSegmentCountOffset];
        var header = OggHeaderBytes + segments;

        if (segments == 0 || page.Length < header)
        {
            var truncatedLacingMessage = $"Truncated Ogg lacing at page {sequence}.";
            throw new InvalidDataException(truncatedLacingMessage);
        }

        for (var i = OggHeaderBytes; i < header - 1; i++)
            if (page[i] != OggFullSegmentBytes)
            {
                var singlePacketRequiredMessage = $"Expected one MiniPPX Opus packet at page {sequence}.";
                throw new InvalidDataException(singlePacketRequiredMessage);
            }

        int tail = page[header - 1];
        var packetLength = (segments - 1) * OggFullSegmentBytes + tail;
        if (tail == OggFullSegmentBytes || packetLength == 0 || page.Length - header < packetLength)
        {
            var truncatedPacketMessage = $"Truncated Opus packet at page {sequence}.";
            throw new InvalidDataException(truncatedPacketMessage);
        }

        pageOffset += header + packetLength;

        var packet = page.Slice(header, packetLength);

        return new OpusPacket(packet, flags);
    }
}
