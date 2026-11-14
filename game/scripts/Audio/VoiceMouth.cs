using System.Buffers.Binary;
using Godot;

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
    private readonly byte[] _pcm;
    private readonly int _rate;
    private readonly int _channels;
    private float _previous;

    internal VoiceMouth(AudioStream stream)
    {
        if (stream is AudioStreamWav wave && wave.Format is AudioStreamWav.FormatEnum.Format16Bits)
        {
            _pcm = wave.Data;
            _rate = wave.MixRate;
            _channels = wave.Stereo ? StereoChannels : 1;
        }
        else if (stream is AudioStreamWav eight && eight.Format is AudioStreamWav.FormatEnum.Format8Bits)
        {
            var bytes = eight.Data;
            _pcm = new byte[bytes.Length * PcmSampleBytes];
            for (int i = 0; i < bytes.Length; i++)
            {
                int offset = i * PcmSampleBytes;
                var target = _pcm.AsSpan(offset, PcmSampleBytes);
                short sample = (short)((sbyte)bytes[i] << EightBitPcmShift);
                BinaryPrimitives.WriteInt16LittleEndian(target, sample);
            }

            _rate = eight.MixRate;
            _channels = eight.Stereo ? StereoChannels : 1;
        }
        else
        {
            // Godot decodes compressed alternatives without touching audible playback.
            _rate = (int)AudioServer.GetMixRate();
            _channels = StereoChannels;
            using var playback = stream.InstantiatePlayback();
            playback.Start();
            double sampleCount = stream.GetLength() * _rate;
            int frameCount = checked((int)Math.Ceiling(sampleCount));
            var samples = playback.MixAudio(1, frameCount);
            _pcm = new byte[samples.Length * StereoFrameBytes];
            for (int i = 0; i < samples.Length; i++)
            {
                for (int channel = 0; channel < StereoChannels; channel++)
                {
                    int offset = i * StereoFrameBytes + channel * PcmSampleBytes;
                    var target = _pcm.AsSpan(offset, PcmSampleBytes);
                    int scaledSample = (int)(samples[i][channel] * PcmAmplitudeScale);
                    short sample = (short)Math.Clamp(scaledSample, short.MinValue, short.MaxValue);
                    BinaryPrimitives.WriteInt16LittleEndian(target, sample);
                }
            }

            playback.Stop();
        }
    }

    internal float Sample(double seconds, bool playing)
    {
        if (!playing)
        {
            return 0;
        }

        long cursor = (long)(Math.Max(0, seconds) * _rate * _channels) * PcmSampleBytes;
        int amplitude = 0;
        if (cursor < _pcm.LongLength - SamplingTailBytes)
        {
            int sum = 0;
            for (int i = 0; i < SamplingWindowSamples; i++)
            {
                int offset = (int)cursor + i * PcmSampleBytes;
                var source = _pcm.AsSpan(offset, PcmSampleBytes);
                short sample = BinaryPrimitives.ReadInt16LittleEndian(source);
                int signedSample = sample;
                sum += Math.Abs(signedSample);
            }

            amplitude = sum / AmplitudeDivisor;
        }
        float target = (amplitude / MouthAmplitudeStep) * MouthAmplitudeScale;
        float respondedLevel = target > _previous ? target - (target - _previous) * MouthResponseWeight
            : target + (_previous - target) * MouthResponseWeight;
        _previous = Math.Min(MaximumMouthLevel, respondedLevel);

        return _previous;
    }
}
