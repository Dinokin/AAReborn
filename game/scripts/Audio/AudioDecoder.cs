using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Concentus;
using Concentus.Oggfile;
using Concentus.Structs;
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
    private const byte OpusCountedFramesCode = 0b11;
    private const byte OpusPaddingFlag = 0x40;
    private const byte OpusVariableSizesFlag = 0x80;
    private const byte OpusExtendedFrameSize = 252;
    private const int OpusCountedHeaderBytes = 2;
    private const int MaxOpusFrameBytes = 1275;
    private const int OggMinimumPageBytes = 28;
    private const int OggFlagsOffset = 5;
    private const int OggSerialOffset = 14;
    private const int OggSequenceOffset = 18;
    private const int OggSegmentCountOffset = 26;
    private const int OggHeaderBytes = 27;
    private const int OggFullSegmentBytes = byte.MaxValue;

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

    public static AudioStream Decode(byte[] bytes, string name, bool externalSoundtrack = false)
    {
        try
        {
            AudioEncoding encoding = ReadEncoding(bytes);
            AudioStream stream = externalSoundtrack && encoding == AudioEncoding.Opus ? DecodeOpusSoundtrack(bytes) : LoadStream(bytes, encoding);
            stream.ResourceName = name;

            return stream;
        }
        catch (Exception error) when (error is InvalidDataException or OpusException)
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
                    return (double)ReadOpus(bytes, null).Frames / OpusRate;
                case AudioEncoding.Wave or AudioEncoding.Vorbis:
                    using (AudioStream stream = LoadStream(bytes, encoding))
                    {
                        return stream.GetLength();
                    }
                default:
                    throw new ArgumentOutOfRangeException(nameof(encoding));
            }
        }
        catch (Exception error) when (error is InvalidDataException or OpusException)
        {
            throw new InvalidDataException($"Could not decode '{name}'. {error.Message}", error);
        }
    }

    private static AudioEncoding ReadEncoding(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= WaveHeaderBytes && bytes.StartsWith("RIFF"u8) && bytes[RiffPrefixBytes..].StartsWith("WAVE"u8))
            return AudioEncoding.Wave;

        if (!bytes.StartsWith("OggS"u8))
            throw new InvalidDataException("Expected RIFF/WAVE, Ogg Vorbis, or Ogg Opus audio.");

        ReadOnlySpan<byte> firstPacket = bytes.Length > OggHeaderBytes && bytes.Length >= OggHeaderBytes + bytes[OggSegmentCountOffset] ? bytes[(OggHeaderBytes + bytes[OggSegmentCountOffset])..] : ReadOnlySpan<byte>.Empty;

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
            AudioEncoding.Opus => DecodeOpus(bytes),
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

    private static AudioStreamWav DecodeOpusSoundtrack(byte[] bytes)
    {
        var pageOffset = 0;
        OpusPacket identification = ReadOpusPacket(bytes, ref pageOffset, 0);
        ReadOnlySpan<byte> head = identification.EncodedPayload;

        if (identification.Flags != OggPageFlags.Beginning || head.Length < OpusHeaderBytes || head[OpusVersionOffset] != OpusVersion || head[OpusChannelsOffset] is not (1 or StereoChannels) || head[OpusMappingFamilyOffset] != 0)
            throw new InvalidDataException("Expected a mono or stereo Ogg Opus soundtrack.");

        using var input = new MemoryStream(bytes, false);
        var reader = new OpusOggReadStream(null, input);

        try
        {
            if (reader.LastError is not null || reader.Tags is null)
                throw new InvalidDataException(reader.LastError ?? "Missing Ogg Opus tags.");

            if (reader.Tags.Comment.StartsWith("PPeX ", StringComparison.Ordinal))
                return DecodeOpus(bytes);

            // Check the claimed granule count against real packets before allocating the full PCM track.
            var packets = new List<byte[]>();
            long firstAudioPage = reader.PagePosition;
            long firstGranule = reader.PageGranulePosition;
            long firstPageFrames = 0;
            long encodedFrames = 0;

            while (reader.HasNextPacket)
            {
                long page = reader.PagePosition;
                byte[] packet = reader.ReadNextRawPacket();
                int frames = packet is { Length: > 0 } ? OpusPacketInfo.GetNumSamples(packet, OpusRate) : 0;

                if (frames <= 0 || frames > MaxPacketFrames)
                    throw new InvalidDataException("Invalid Ogg Opus audio packet.");

                packets.Add(packet);
                encodedFrames += frames;

                if (page == firstAudioPage)
                    firstPageFrames += frames;
            }

            // A cropped stream can start at a nonzero granule. The last granule excludes encoder padding.
            long firstFrame = Math.Max(0, firstGranule - firstPageFrames);
            int preSkip = BinaryPrimitives.ReadUInt16LittleEndian(head[OpusPreSkipOffset..]);

            if (reader.GranuleCount < firstFrame)
                throw new InvalidDataException("Invalid Ogg Opus granule positions.");

            long endFrame = reader.GranuleCount - firstFrame;
            int channels = head[OpusChannelsOffset];
            long playableFrames = endFrame - preSkip;

            if (endFrame > encodedFrames || playableFrames <= 0 || playableFrames > Array.MaxLength / (channels * sizeof(short)))
                throw new InvalidDataException("Invalid or unsupported Ogg Opus duration.");

            using IOpusDecoder decoder = OpusCodecFactory.CreateDecoder(OpusRate, channels);
            decoder.Gain = BinaryPrimitives.ReadInt16LittleEndian(head[OpusGainOffset..]);
            byte[] pcm = GC.AllocateUninitializedArray<byte>((int)playableFrames * channels * sizeof(short));
            Span<byte> remaining = pcm.AsSpan();
            var samples = new short[MaxPacketFrames * channels];

            foreach (byte[] packet in packets)
            {
                int frames = decoder.Decode(packet, samples, MaxPacketFrames);
                int skipped = Math.Min(preSkip, frames);
                preSkip -= skipped;
                int keptSamples = Math.Min((frames - skipped) * channels, remaining.Length / sizeof(short));
                CopyOpusSamples(samples.AsSpan(skipped * channels, keptSamples), remaining);
                remaining = remaining[(keptSamples * sizeof(short))..];

                if (remaining.IsEmpty)
                    break;
            }

            if (!remaining.IsEmpty)
                throw new InvalidDataException("Truncated Ogg Opus audio.");

            return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = OpusRate, Stereo = channels == StereoChannels, Data = pcm };
        }
        finally
        {
            reader.Close();
        }
    }

    private static AudioStreamWav DecodeOpus(ReadOnlySpan<byte> oggOpusBytes)
    {
        int initialCapacity = Math.Min(oggOpusBytes.Length, MaxPacketFrames) * PcmFrameBytes;
        var pcmOutput = new ArrayBufferWriter<byte>(initialCapacity);
        OpusAudioLength audio = ReadOpus(oggOpusBytes, pcmOutput);

        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = OpusRate, Stereo = audio.Channels == StereoChannels, Data = pcmOutput.WrittenSpan.ToArray() };
    }

    private static OpusAudioLength ReadOpus(ReadOnlySpan<byte> oggOpusBytes, ArrayBufferWriter<byte>? pcmOutput)
    {
        var pageOffset = 0;
        var sequence = 0;
        int headerSequence = sequence++;
        OpusPacket headPacket = ReadOpusPacket(oggOpusBytes, ref pageOffset, headerSequence);
        ReadOnlySpan<byte> head = headPacket.EncodedPayload;
        OggPageFlags flags = headPacket.Flags;

        if (flags != OggPageFlags.Beginning || head.Length != OpusHeaderBytes || !head.StartsWith("OpusHead"u8) || head[OpusVersionOffset] != OpusVersion || head[OpusChannelsOffset] is not (1 or StereoChannels) || head[OpusGainOffset] != 0 || head[OpusGainOffset + 1] != 0 || head[OpusMappingFamilyOffset] != 0)
            throw new InvalidDataException("Unsupported MiniPPX Opus identification packet.");

        int channels = head[OpusChannelsOffset];
        ReadOnlySpan<byte> preSkipBytes = head[OpusPreSkipOffset..];
        int skip = BinaryPrimitives.ReadUInt16LittleEndian(preSkipBytes);
        int tagsSequence = sequence++;
        OpusPacket tagsPacket = ReadOpusPacket(oggOpusBytes, ref pageOffset, tagsSequence);
        ReadOnlySpan<byte> tags = tagsPacket.EncodedPayload;

        flags = tagsPacket.Flags;

        if (flags != OggPageFlags.None || !tags.StartsWith("OpusTags"u8))
            throw new InvalidDataException("Missing MiniPPX Opus tags.");

        using IOpusDecoder? decoder = pcmOutput is null ? null : OpusCodecFactory.CreateDecoder(OpusRate, channels);
        short[] samples = pcmOutput is null ? [] : new short[MaxPacketFrames * channels];
        long totalFrames = 0;

        while (pageOffset < oggOpusBytes.Length)
        {
            int packetSequence = sequence++;
            OpusPacket packet = ReadOpusPacket(oggOpusBytes, ref pageOffset, packetSequence);

            flags = packet.Flags;

            if (flags is not (OggPageFlags.None or OggPageFlags.End) || flags == OggPageFlags.End != (pageOffset == oggOpusBytes.Length))
            {
                var invalidPageFlagsMessage = $"Invalid Opus page flags at page {sequence - 1}.";

                throw new InvalidDataException(invalidPageFlagsMessage);
            }

            int frames = decoder is null ? ReadOpusFrames(packet.EncodedPayload) : decoder.Decode(packet.EncodedPayload, samples, MaxPacketFrames);
            int sampleCount = frames * channels;

            if (sampleCount <= skip || skip % channels != 0)
            {
                var invalidAudioSamplesMessage = $"Invalid Opus audio at page {sequence - 1} ({frames} frames, preskip {skip}).";

                throw new InvalidDataException(invalidAudioSamplesMessage);
            }

            // MiniPPX skips scalar samples only at the start and keeps the encoded tail padding.
            // This also preserves the length of clips with the original encoder's short granule clock.
            int keptSamples = sampleCount - skip;
            totalFrames += keptSamples / channels;

            if (pcmOutput is not null)
                WriteOpusSamples(pcmOutput, samples.AsSpan(skip, keptSamples));

            skip = 0;
        }

        if (flags != OggPageFlags.End || totalFrames == 0)
            throw new InvalidDataException("Missing MiniPPX Opus end page.");

        return new OpusAudioLength(channels, totalFrames);
    }

    private static int ReadOpusFrames(ReadOnlySpan<byte> packet)
    {
        int sampleFrames = OpusPacketInfo.GetNumSamples(packet, OpusRate);

        if (sampleFrames > 0 && !HasSimpleOpusFrameTable(packet))
            OpusPacketInfo.ParseOpusPacket(packet);

        return sampleFrames;
    }

    // Concentus copies every compressed frame when parsing a packet. Most MiniPPX packets
    // have an unpadded frame table whose lengths can be validated in place.
    private static bool HasSimpleOpusFrameTable(ReadOnlySpan<byte> packet)
    {
        if ((packet[0] & OpusCountedFramesCode) != OpusCountedFramesCode || (packet[1] & OpusPaddingFlag) != 0)
            return false;

        int frameCount = OpusPacketInfo.GetNumFrames(packet);
        ReadOnlySpan<byte> body = packet[OpusCountedHeaderBytes..];

        if ((packet[1] & OpusVariableSizesFlag) == 0)
            return body.Length % frameCount == 0 && body.Length / frameCount <= MaxOpusFrameBytes;

        int storedSizes = frameCount - 1;

        if (body.Length < storedSizes)
            return false;

        int lastFrameBytes = body.Length - storedSizes;

        foreach (byte frameBytes in body[..storedSizes])
        {
            if (frameBytes >= OpusExtendedFrameSize)
                return false;

            lastFrameBytes -= frameBytes;
        }

        return lastFrameBytes is >= 0 and <= MaxOpusFrameBytes;
    }

    private static void WriteOpusSamples(ArrayBufferWriter<byte> pcmOutput, ReadOnlySpan<short> samples)
    {
        int byteCount = samples.Length * sizeof(short);
        CopyOpusSamples(samples, pcmOutput.GetSpan(byteCount));
        pcmOutput.Advance(byteCount);
    }

    private static void CopyOpusSamples(ReadOnlySpan<short> samples, Span<byte> pcmBytes)
    {
        if (BitConverter.IsLittleEndian)
            MemoryMarshal.AsBytes(samples).CopyTo(pcmBytes);
        else
            for (var i = 0; i < samples.Length; i++)
                BinaryPrimitives.WriteInt16LittleEndian(pcmBytes[(i * sizeof(short))..], samples[i]);
    }

    // The original MiniPPX encoder writes one complete packet per Ogg page.
    private static OpusPacket ReadOpusPacket(ReadOnlySpan<byte> oggOpusBytes, ref int pageOffset, int sequence)
    {
        ReadOnlySpan<byte> page = oggOpusBytes[pageOffset..];
        bool invalidPage = page.Length < OggMinimumPageBytes || !page.StartsWith("OggS\0"u8);

        if (!invalidPage)
        {
            ReadOnlySpan<byte> sequenceField = page[OggSequenceOffset..];
            invalidPage = BinaryPrimitives.ReadInt32LittleEndian(sequenceField) != sequence;

            if (!invalidPage)
            {
                ReadOnlySpan<byte> pageSerial = page.Slice(OggSerialOffset, sizeof(uint));
                ReadOnlySpan<byte> streamSerial = oggOpusBytes.Slice(OggSerialOffset, sizeof(uint));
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
        int header = OggHeaderBytes + segments;

        if (segments == 0 || page.Length < header)
        {
            var truncatedLacingMessage = $"Truncated Ogg lacing at page {sequence}.";

            throw new InvalidDataException(truncatedLacingMessage);
        }

        for (int i = OggHeaderBytes; i < header - 1; i++)
        {
            if (page[i] != OggFullSegmentBytes)
            {
                var singlePacketRequiredMessage = $"Expected one MiniPPX Opus packet at page {sequence}.";

                throw new InvalidDataException(singlePacketRequiredMessage);
            }
        }

        int tail = page[header - 1];
        int packetLength = (segments - 1) * OggFullSegmentBytes + tail;

        if (tail == OggFullSegmentBytes || packetLength == 0 || page.Length - header < packetLength)
        {
            var truncatedPacketMessage = $"Truncated Opus packet at page {sequence}.";

            throw new InvalidDataException(truncatedPacketMessage);
        }

        pageOffset += header + packetLength;

        ReadOnlySpan<byte> packet = page.Slice(header, packetLength);

        return new OpusPacket(packet, flags);
    }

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

    private readonly record struct OpusAudioLength(int Channels, long Frames);
}