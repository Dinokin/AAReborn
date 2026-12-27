using Godot;

namespace AAReborn.Audio;

internal static class AudioStreamLoop
{
    internal static bool TryConfigure(AudioStream stream, int? firstWaveFrame = null)
    {
        switch (stream)
        {
            case AudioStreamWav wave:
                LoopWaveToEnd(wave, firstWaveFrame ?? wave.LoopBegin);

                return true;
            case AudioStreamOggVorbis vorbis:
                vorbis.Loop = true;

                return true;
            default:
                return false;
        }
    }

    private static void LoopWaveToEnd(AudioStreamWav wave, int firstFrame)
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
}