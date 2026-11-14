using System.Buffers;
using System.Buffers.Binary;
using Concentus;
using Godot;

internal static class AudioDecoder
{
    private enum OggPageFlags : byte
    {
        None = 0,
        Continuation = 1,
        Beginning = 2,
        End = 4
    }

    private readonly ref struct OpusPacket(ReadOnlySpan<byte> data, OggPageFlags flags)
    {
        internal ReadOnlySpan<byte> Data
        {
            get;
        } = data;
        internal OggPageFlags Flags
        {
            get;
        } = flags;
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

    public static AudioStream Decode(byte[] bytes, string name)
    {
        try
        {
            ReadOnlySpan<byte> data = bytes;
            AudioStream? stream;
            if (data.Length >= WaveHeaderBytes && data.StartsWith("RIFF"u8) && data[RiffPrefixBytes..].StartsWith("WAVE"u8))
            {
                byte[] computedStreamData = NormalizeWave(bytes);
                stream = AudioStreamWav.LoadFromBuffer(computedStreamData);
            }
            else if (data.StartsWith("OggS"u8))
            {
                var firstPacket = data.Length > OggHeaderBytes && data.Length >= OggHeaderBytes + data[OggSegmentCountOffset]
                    ? data[(OggHeaderBytes + data[OggSegmentCountOffset])..]
                    : ReadOnlySpan<byte>.Empty;
                if (firstPacket.StartsWith("OpusHead"u8))
                {
                    stream = DecodeOpus(data);
                }
                else if (firstPacket.StartsWith("\x01vorbis"u8))
                {
                    stream = AudioStreamOggVorbis.LoadFromBuffer(bytes);
                }
                else
                {
                    throw new InvalidDataException("Unsupported or truncated Ogg audio header.");
                }
            }
            else
            {
                throw new InvalidDataException("Expected RIFF/WAVE, Ogg Vorbis, or MiniPPX Opus audio.");
            }

            if (stream is null)
            {
                throw new InvalidDataException("Godot could not load the audio stream.");
            }

            stream.ResourceName = name;

            return stream;
        }
        catch (Exception error) when (error is InvalidDataException or OpusException)
        {
            string computedMessage4 = $"Could not decode '{name}'. {error.Message}";
            throw new InvalidDataException(computedMessage4, error);
        }
    }

    private static byte[] NormalizeWave(byte[] bytes)
    {
        if ((bytes.Length & 1) == 0)
        {
            var originalRiffLengthField = bytes.AsSpan(RiffLengthOffset);
            if (BinaryPrimitives.ReadUInt32LittleEndian(originalRiffLengthField) == bytes.Length - RiffPrefixBytes)
            {
                return bytes;
            }
        }

        // Some original effects underreport the RIFF size or omit the final chunk's pad byte.
        // Validate the chunk boundaries before repairing the container in memory.
        bool needsPadding = false;
        for (int offset = WaveHeaderBytes; offset < bytes.Length;)
        {
            var chunk = bytes.AsSpan(offset);
            if (chunk.Length < WaveChunkHeaderBytes)
            {
                throw new InvalidDataException("Truncated WAV chunk header.");
            }

            var chunkLengthField = chunk[WaveChunkLengthOffset..];
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunkLengthField);
            if (length > chunk.Length - WaveChunkHeaderBytes)
            {
                throw new InvalidDataException("Truncated WAV chunk payload.");
            }

            offset += WaveChunkHeaderBytes + (int)length;
            if ((length & 1) != 0)
            {
                if (offset == bytes.Length)
                {
                    needsPadding = true;
                }
                else
                {
                    offset++;
                }
            }
        }

        var normalized = new byte[checked(bytes.Length + (needsPadding ? 1 : 0))];
        bytes.CopyTo(normalized, 0);
        var riffLengthField = normalized.AsSpan(RiffLengthOffset);
        int riffPayloadLength = normalized.Length - RiffPrefixBytes;
        BinaryPrimitives.WriteInt32LittleEndian(riffLengthField, riffPayloadLength);

        return normalized;
    }

    private static AudioStreamWav DecodeOpus(ReadOnlySpan<byte> data)
    {
        int offset = 0;
        int sequence = 0;
        int headerSequence = sequence++;
        var headPacket = ReadOpusPacket(data, ref offset, headerSequence);
        var head = headPacket.Data;
        var flags = headPacket.Flags;
        if (flags != OggPageFlags.Beginning || head.Length != OpusHeaderBytes || !head.StartsWith("OpusHead"u8) ||
            head[OpusVersionOffset] != OpusVersion || head[OpusChannelsOffset] is not (1 or StereoChannels) ||
            head[OpusGainOffset] != 0 || head[OpusGainOffset + 1] != 0 || head[OpusMappingFamilyOffset] != 0)
        {
            throw new InvalidDataException("Unsupported MiniPPX Opus identification packet.");
        }

        int channels = head[OpusChannelsOffset];
        var preSkipBytes = head[OpusPreSkipOffset..];
        int skip = BinaryPrimitives.ReadUInt16LittleEndian(preSkipBytes);
        int tagsSequence = sequence++;
        var tagsPacket = ReadOpusPacket(data, ref offset, tagsSequence);
        var tags = tagsPacket.Data;
        flags = tagsPacket.Flags;
        if (flags != OggPageFlags.None || !tags.StartsWith("OpusTags"u8))
        {
            throw new InvalidDataException("Missing MiniPPX Opus tags.");
        }

        using var decoder = OpusCodecFactory.CreateDecoder(OpusRate, channels);
        int initialCapacity = Math.Min(data.Length, MaxPacketFrames) * PcmFrameBytes;
        var output = new ArrayBufferWriter<byte>(initialCapacity);
        var samples = new short[MaxPacketFrames * channels];
        while (offset < data.Length)
        {
            int packetSequence = sequence++;
            var packet = ReadOpusPacket(data, ref offset, packetSequence);
            flags = packet.Flags;
            if (flags is not (OggPageFlags.None or OggPageFlags.End) || (flags == OggPageFlags.End) != (offset == data.Length))
            {
                string computedMessage5 = $"Invalid Opus page flags at page {sequence - 1}.";
                throw new InvalidDataException(computedMessage5);
            }

            int frames = decoder.Decode(packet.Data, samples, MaxPacketFrames);
            int sampleCount = frames * channels;
            if (sampleCount <= skip || skip % channels != 0)
            {
                string computedMessage6 = $"Invalid Opus audio at page {sequence - 1} ({frames} frames, preskip {skip}).";
                throw new InvalidDataException(computedMessage6);
            }

            // MiniPPX skips scalar samples only at the start and keeps the encoded tail padding.
            // This also preserves the length of clips with the original encoder's short granule clock.
            int byteCount = (sampleCount - skip) * sizeof(short);
            var target = output.GetSpan(byteCount);
            for (int i = skip; i < sampleCount; i++)
            {
                int sampleOffset = (i - skip) * sizeof(short);
                var sampleBytes = target[sampleOffset..];
                BinaryPrimitives.WriteInt16LittleEndian(sampleBytes, samples[i]);
            }

            output.Advance(byteCount);
            skip = 0;
        }
        if (flags != OggPageFlags.End || output.WrittenCount == 0)
        {
            throw new InvalidDataException("Missing MiniPPX Opus end page.");
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = OpusRate,
            Stereo = channels == StereoChannels,
            Data = output.WrittenSpan.ToArray(),
        };
    }

    // The original MiniPPX encoder writes one complete packet per Ogg page.
    private static OpusPacket ReadOpusPacket(
        ReadOnlySpan<byte> data,
        ref int offset,
        int sequence)
    {
        var page = data[offset..];
        bool invalidPage = page.Length < OggMinimumPageBytes || !page.StartsWith("OggS\0"u8);
        if (!invalidPage)
        {
            var sequenceField = page[OggSequenceOffset..];
            invalidPage = BinaryPrimitives.ReadInt32LittleEndian(sequenceField) != sequence;
            if (!invalidPage)
            {
                var pageSerial = page.Slice(OggSerialOffset, sizeof(uint));
                var streamSerial = data.Slice(OggSerialOffset, sizeof(uint));
                invalidPage = !pageSerial.SequenceEqual(streamSerial);
            }
        }
        if (invalidPage)
        {
            string computedMessage7 = $"Invalid Ogg page {sequence}.";
            throw new InvalidDataException(computedMessage7);
        }

        var flags = (OggPageFlags)page[OggFlagsOffset];
        int segments = page[OggSegmentCountOffset];
        int header = OggHeaderBytes + segments;
        if (segments == 0 || page.Length < header)
        {
            string computedMessage8 = $"Truncated Ogg lacing at page {sequence}.";
            throw new InvalidDataException(computedMessage8);
        }

        for (int i = OggHeaderBytes; i < header - 1; i++)
        {
            if (page[i] != OggFullSegmentBytes)
            {
                string computedMessage9 = $"Expected one MiniPPX Opus packet at page {sequence}.";
                throw new InvalidDataException(computedMessage9);
            }
        }

        int tail = page[header - 1];
        int length = (segments - 1) * OggFullSegmentBytes + tail;
        if (tail == OggFullSegmentBytes || length == 0 || page.Length - header < length)
        {
            string computedMessage10 = $"Truncated Opus packet at page {sequence}.";
            throw new InvalidDataException(computedMessage10);
        }

        offset += header + length;

        var packet = page.Slice(header, length);

        return new(packet, flags);
    }
}
