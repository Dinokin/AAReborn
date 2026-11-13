using System.Buffers.Binary;
using Godot;

// AA2Play 0x5FE010/0x5FE1D0: sample the unattenuated voice at its playback cursor.
internal sealed class VoiceMouth
{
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
            _channels = wave.Stereo ? 2 : 1;
        }
        else if (stream is AudioStreamWav eight && eight.Format is AudioStreamWav.FormatEnum.Format8Bits)
        {
            var bytes = eight.Data;
            _pcm = new byte[bytes.Length * 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(_pcm.AsSpan(i * 2, 2), (short)((sbyte)bytes[i] << 8));
            }

            _rate = eight.MixRate;
            _channels = eight.Stereo ? 2 : 1;
        }
        else
        {
            // Godot decodes compressed alternatives without touching audible playback.
            _rate = (int)AudioServer.GetMixRate();
            _channels = 2;
            using var playback = stream.InstantiatePlayback();
            playback.Start();
            var samples = playback.MixAudio(1, checked((int)Math.Ceiling(stream.GetLength() * _rate)));
            _pcm = new byte[samples.Length * 4];
            for (int i = 0; i < samples.Length; i++)
            {
                for (int channel = 0; channel < 2; channel++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(_pcm.AsSpan(i * 4 + channel * 2, 2),
                        (short)Math.Clamp((int)(samples[i][channel] * 32768), short.MinValue, short.MaxValue));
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

        long cursor = (long)(Math.Max(0, seconds) * _rate * _channels) * 2;
        int amplitude = 0;
        if (cursor < _pcm.LongLength - 443)
        {
            int sum = 0;
            for (int i = 0; i < 220; i++)
            {
                sum += Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(_pcm.AsSpan((int)cursor + i * 2, 2)));
            }

            amplitude = sum / 110;
        }
        float target = (amplitude / 512) * 0.5f;
        _previous = Math.Min(9, target > _previous ? target - (target - _previous) * 0.35f
            : target + (_previous - target) * 0.35f);

        return _previous;
    }
}
