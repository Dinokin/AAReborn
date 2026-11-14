using System.Buffers;
using System.Buffers.Binary;
using Concentus;
using Godot;

internal static class AudioDecoder
{
    private const int OpusRate = 48000;
    private const int MaxPacketFrames = 5760;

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
            if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WAVE"u8))
            {
                stream = AudioStreamWav.LoadFromBuffer(NormalizeWave(bytes));
            }
            else if (data.StartsWith("OggS"u8))
            {
                var firstPacket = data.Length > 27 && data.Length >= 27 + data[26]
                    ? data[(27 + data[26])..]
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
            throw new InvalidDataException($"Could not decode '{name}'. {error.Message}", error);
        }
    }

    private static byte[] NormalizeWave(byte[] bytes)
    {
        if ((bytes.Length & 1) == 0 && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) == bytes.Length - 8)
        {
            return bytes;
        }

        // Some original effects underreport the RIFF size or omit the final chunk's pad byte.
        // Validate the chunk boundaries before repairing the container in memory.
        bool needsPadding = false;
        for (int offset = 12; offset < bytes.Length;)
        {
            var chunk = bytes.AsSpan(offset);
            if (chunk.Length < 8)
            {
                throw new InvalidDataException("Truncated WAV chunk header.");
            }

            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (length > chunk.Length - 8)
            {
                throw new InvalidDataException("Truncated WAV chunk payload.");
            }

            offset += 8 + (int)length;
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
        BinaryPrimitives.WriteInt32LittleEndian(normalized.AsSpan(4), normalized.Length - 8);

        return normalized;
    }

    private static AudioStreamWav DecodeOpus(ReadOnlySpan<byte> data)
    {
        int offset = 0;
        int sequence = 0;
        var head = ReadOpusPacket(
            data,
            ref offset,
            sequence++,
            out byte flags);
        if (flags != 2 || head.Length != 19 || !head.StartsWith("OpusHead"u8) ||
            head[8] != 1 || head[9] is not (1 or 2) || head[16] != 0 || head[17] != 0 || head[18] != 0)
        {
            throw new InvalidDataException("Unsupported MiniPPX Opus identification packet.");
        }

        int channels = head[9];
        int skip = BinaryPrimitives.ReadUInt16LittleEndian(head[10..]);
        var tags = ReadOpusPacket(
            data,
            ref offset,
            sequence++,
            out flags);
        if (flags != 0 || !tags.StartsWith("OpusTags"u8))
        {
            throw new InvalidDataException("Missing MiniPPX Opus tags.");
        }

        using var decoder = OpusCodecFactory.CreateDecoder(OpusRate, channels);
        var output = new ArrayBufferWriter<byte>(Math.Min(data.Length, MaxPacketFrames) * 4);
        var samples = new short[MaxPacketFrames * channels];
        while (offset < data.Length)
        {
            var packet = ReadOpusPacket(
                data,
                ref offset,
                sequence++,
                out flags);
            if (flags is not (0 or 4) || (flags == 4) != (offset == data.Length))
            {
                throw new InvalidDataException($"Invalid Opus page flags at page {sequence - 1}.");
            }

            int frames = decoder.Decode(packet, samples, MaxPacketFrames);
            int sampleCount = frames * channels;
            if (sampleCount <= skip || skip % channels != 0)
            {
                throw new InvalidDataException($"Invalid Opus audio at page {sequence - 1} ({frames} frames, preskip {skip}).");
            }

            // MiniPPX skips scalar samples only at the start and keeps the encoded tail padding.
            // This also preserves the length of clips with the original encoder's short granule clock.
            int byteCount = (sampleCount - skip) * sizeof(short);
            var target = output.GetSpan(byteCount);
            for (int i = skip; i < sampleCount; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(target[((i - skip) * sizeof(short))..], samples[i]);
            }

            output.Advance(byteCount);
            skip = 0;
        }
        if (flags != 4 || output.WrittenCount == 0)
        {
            throw new InvalidDataException("Missing MiniPPX Opus end page.");
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = OpusRate,
            Stereo = channels == 2,
            Data = output.WrittenSpan.ToArray(),
        };
    }

    // The original MiniPPX encoder writes one complete packet per Ogg page.
    private static ReadOnlySpan<byte> ReadOpusPacket(
        ReadOnlySpan<byte> data,
        ref int offset,
        int sequence,
        out byte flags)
    {
        var page = data[offset..];
        if (page.Length < 28 || !page.StartsWith("OggS\0"u8) ||
            BinaryPrimitives.ReadInt32LittleEndian(page[18..]) != sequence ||
            !page.Slice(14, 4).SequenceEqual(data.Slice(14, 4)))
        {
            throw new InvalidDataException($"Invalid Ogg page {sequence}.");
        }

        flags = page[5];
        int segments = page[26];
        int header = 27 + segments;
        if (segments == 0 || page.Length < header)
        {
            throw new InvalidDataException($"Truncated Ogg lacing at page {sequence}.");
        }

        for (int i = 27; i < header - 1; i++)
        {
            if (page[i] != 255)
            {
                throw new InvalidDataException($"Expected one MiniPPX Opus packet at page {sequence}.");
            }
        }

        int tail = page[header - 1];
        int length = (segments - 1) * 255 + tail;
        if (tail == 255 || length == 0 || page.Length - header < length)
        {
            throw new InvalidDataException($"Truncated Opus packet at page {sequence}.");
        }

        offset += header + length;

        return page.Slice(header, length);
    }
}
