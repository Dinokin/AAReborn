using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Poser.Playback;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly PoserPlaybackClock _clock = new();

    private double Seconds => _frame / VmdMotion.FramesPerSecond;

    private void SyncMusic()
    {
        if (_clock.Sync(_performance, Seconds, _playback.Sources.SoundLength, _playing && !_scrubbing && !_capturing))
            ApplySequenceVolume();
    }

    private void AdvancePerformance(double delta)
    {
        if (!_playing || _scrubbing || _capturing)
            return;

        if (_resumeAfterCapture)
        {
            _resumeAfterCapture = false;
            SyncMusic();
            delta = Math.Min(delta, .1);
        }

        PoserPlaybackClock.Step step = _clock.Advance(delta, Seconds, Sequence.Speed);

        if (Sequence.Loop && _lastFrame > 0 && step.Frame >= _lastFrame)
        {
            _frame = step.Frame % _lastFrame;
            SeekPerformance(_frame);

            return;
        }

        _frame = Math.Min(step.Frame, _lastFrame);
        bool finished = _frame >= _lastFrame;
        bool musicBoundary = !finished && _clock.AtBoundary(Seconds);

        if (step.Discontinuity)
            _motionCamera.Clearance.Frame = double.NaN;

        SampleScene(step.Discontinuity);

        if (finished)
            FinishPerformance();
        else if (musicBoundary)
            SyncMusic();

        DisplayFrame();
    }
}