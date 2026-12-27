using System.Buffers.Binary;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Audio;

// AA2Play 0x5FE010/0x5FE1D0: sample the unattenuated voice at its playback cursor.
internal sealed class VoiceMouth
{
    private const int StereoChannels = 2;
    private const int PcmSampleBytes = sizeof(short);
    private const int StereoFrameBytes = StereoChannels * PcmSampleBytes;
    private const int PcmAmplitudeScale = 32768;
    private readonly int _channels;
    private readonly bool _eightBit;
    private readonly byte[] _pcm;
    private readonly int _rate;
    private float _previousLevel;

    internal VoiceMouth(AudioStream stream, byte[]? decodedSamples = null)
    {
        if (stream is AudioStreamWav { Format: var format } wave && format is AudioStreamWav.FormatEnum.Format16Bits or AudioStreamWav.FormatEnum.Format8Bits)
        {
            _eightBit = format == AudioStreamWav.FormatEnum.Format8Bits;
            _pcm = decodedSamples ?? wave.Data;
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
            const int mixFrames = 8192;
            var pcm = new byte[checked(frameCount * StereoFrameBytes)];
            var written = 0;

            while (written < frameCount)
            {
                int request = Math.Min(mixFrames, frameCount - written);
                Vector2[] samples = playback.MixAudio(1, request);

                foreach (Vector2 frame in samples)
                {
                    for (var channel = 0; channel < StereoChannels; channel++)
                    {
                        int channelOffset = written * StereoFrameBytes + channel * PcmSampleBytes;
                        var scaledSample = (int)(frame[channel] * PcmAmplitudeScale);
                        var sample = (short)Math.Clamp(scaledSample, short.MinValue, short.MaxValue);
                        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(channelOffset), sample);
                    }

                    written++;
                }

                if (samples.Length < request)
                    break;
            }

            if (written != frameCount)
                Array.Resize(ref pcm, written * StereoFrameBytes);

            _pcm = pcm;
            playback.Stop();
        }
    }

    internal void Reset()
    {
        _previousLevel = 0;
    }

    internal float? Sample(AudioStreamPlayer player)
    {
        var voice = new NativePlayback.Voice(player.GetInstanceId(), _pcm.Length, _rate, _channels, _eightBit ? 1 : 0, _previousLevel);
        float level = NativePlayback.SampleVoice(voice, _pcm);

        if (level < 0)
            return null;

        _previousLevel = level;

        return _previousLevel;
    }
}