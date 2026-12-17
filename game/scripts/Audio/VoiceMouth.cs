using System.Buffers.Binary;
using Godot;

namespace AAReborn.Audio;

// AA2Play 0x5FE010/0x5FE1D0: sample the unattenuated voice at its playback cursor.
internal sealed class VoiceMouth
{
    private const int StereoChannels = 2;
    private const int PcmSampleBytes = sizeof(short);
    private const int StereoFrameBytes = StereoChannels * PcmSampleBytes;
    private const int EightBitPcmShift = 8;
    private const int PcmAmplitudeScale = 32768;
    private const int SamplingTailBytes = 443;
    private const int SamplingWindowSamples = 220;
    private const int AmplitudeDivisor = 110;
    private const int MouthAmplitudeStep = 512;
    private const float MouthAmplitudeScale = 0.5f;
    private const float MouthResponseWeight = 0.35f;
    private const int MaximumMouthLevel = 9;
    private readonly int _channels;
    private readonly bool _eightBit;
    private readonly byte[] _pcm;
    private readonly int _rate;
    private float _previousLevel;

    internal VoiceMouth(AudioStream stream)
    {
        if (stream is AudioStreamWav wave && wave.Format is AudioStreamWav.FormatEnum.Format16Bits or AudioStreamWav.FormatEnum.Format8Bits)
        {
            _eightBit = wave.Format == AudioStreamWav.FormatEnum.Format8Bits;
            _pcm = wave.Data;
            _rate = wave.MixRate;
            _channels = wave.Stereo ? StereoChannels : 1;
        }
        else
        {
            // Godot decodes compressed alternatives without touching audible playback.
            _rate = (int)AudioServer.GetMixRate();
            _channels = StereoChannels;

            using AudioStreamPlayback playback = stream.InstantiatePlayback();
            playback.Start();

            double sampleCount = stream.GetLength() * _rate;
            var frameCount = checked((int)Math.Ceiling(sampleCount));
            Vector2[] samples = playback.MixAudio(1, frameCount);

            _pcm = new byte[samples.Length * StereoFrameBytes];

            for (var frameIndex = 0; frameIndex < samples.Length; frameIndex++)
            {
                for (var channel = 0; channel < StereoChannels; channel++)
                {
                    int channelSampleOffset = frameIndex * StereoFrameBytes + channel * PcmSampleBytes;
                    Span<byte> channelSampleBytes = _pcm.AsSpan(channelSampleOffset, PcmSampleBytes);
                    var scaledSample = (int)(samples[frameIndex][channel] * PcmAmplitudeScale);
                    var sample = (short)Math.Clamp(scaledSample, short.MinValue, short.MaxValue);
                    BinaryPrimitives.WriteInt16LittleEndian(channelSampleBytes, sample);
                }
            }

            playback.Stop();
        }
    }

    internal void Reset()
    {
        _previousLevel = 0;
    }

    internal float Sample(double seconds, bool playing)
    {
        if (!playing)
            return 0;

        var cursor = (long)(Math.Max(0, seconds) * _rate * _channels);
        var amplitude = 0;

        long pcmLength = _eightBit ? _pcm.LongLength * PcmSampleBytes : _pcm.LongLength;

        if (cursor * PcmSampleBytes < pcmLength - SamplingTailBytes)
        {
            var sum = 0;

            if (_eightBit)
            {
                foreach (byte sample in _pcm.AsSpan((int)cursor, SamplingWindowSamples))
                    sum += Math.Abs((sbyte)sample << EightBitPcmShift);
            }
            else
            {
                var offset = (int)(cursor * PcmSampleBytes);

                for (var sample = 0; sample < SamplingWindowSamples; sample++)
                    sum += Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(_pcm.AsSpan(offset + sample * PcmSampleBytes)));
            }

            amplitude = sum / AmplitudeDivisor;
        }

        float targetMouthLevel = amplitude / MouthAmplitudeStep * MouthAmplitudeScale;
        float respondedLevel = targetMouthLevel + (_previousLevel - targetMouthLevel) * MouthResponseWeight;

        _previousLevel = Math.Min(MaximumMouthLevel, respondedLevel);

        return _previousLevel;
    }
}