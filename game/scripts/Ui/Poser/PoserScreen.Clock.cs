using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const double ClockResponseSeconds = .10;
    private const double ClockResyncSeconds = .5;
    private double _outputLatency;
    private double _soundBoundary;
    private double _soundOrigin;
    private double _soundRate;
    private double _soundSpeed;

    private unsafe void SyncMusic()
    {
        _soundtrack.Stop();
        _soundBoundary = double.PositiveInfinity;

        if (!_playing || _scrubbing || _capturing || _soundtrack.Stream is null)
            return;

        AssignmentTiming? timing = _performance?.AudioTiming;
        double seconds = Seconds;

        if (timing is not null && seconds + PoserSequence.TimeTolerance < timing.Start)
        {
            _soundBoundary = timing.Start;

            return;
        }

        double soundLength = _playback.Sources.SoundLength;
        double end = timing?.End ?? soundLength;

        if (timing is { Repeat: false })
            end = Math.Min(end, timing.Start + (timing.Out - timing.In) / timing.Speed);

        if (seconds + PoserSequence.TimeTolerance >= end)
            return;

        double sample = timing is null ? seconds : NativeSequence.Runtime->SourceTime(timing.Timing, seconds);
        _soundSpeed = timing?.Speed ?? 1;
        _soundOrigin = seconds - sample / _soundSpeed;
        _soundBoundary = Math.Min(end, _soundOrigin + (timing?.Out ?? soundLength) / _soundSpeed);

        if (sample >= soundLength)
            return;

        _outputLatency = AudioServer.GetOutputLatency();
        _soundRate = Sequence.Speed;
        _soundtrack.PitchScale = (float)(_soundRate * _soundSpeed);
        _soundtrack.Play((float)sample);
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

        double seconds = Seconds;
        double speed = Sequence.Speed;
        double next = seconds + delta * speed;
        var discontinuity = false;

        if (next < _soundBoundary && _soundtrack.Playing)
        {
            double audible = _soundOrigin + _soundtrack.GetPlaybackPosition() / _soundSpeed + (AudioServer.GetTimeSinceLastMix() - _outputLatency) * speed;
            double clock = Math.Clamp(audible, 0, _soundBoundary);
            next = seconds + delta * _soundRate;
            double error = clock - next;
            discontinuity = error > ClockResyncSeconds;

            if (discontinuity)
            {
                next = clock;
                _soundRate = speed;
            }
            else if (delta > 0)
            {
                // Follow the audio clock without passing its block-sized jumps into the springs.
                double response = 1 - Math.Exp(-delta / ClockResponseSeconds);
                next += response * error;
                _soundRate = Math.Clamp(_soundRate + response * response * error / (4 * delta), 0, Engine.MaxPhysicsStepsPerFrame);
            }

            next = Math.Max(next, seconds);
        }

        double nextFrame = next * VmdMotion.FramesPerSecond;

        if (Sequence.Loop && _lastFrame > 0 && nextFrame >= _lastFrame)
        {
            _frame = nextFrame % _lastFrame;
            SeekPerformance(_frame);

            return;
        }

        _frame = Math.Min(nextFrame, _lastFrame);
        bool finished = _frame >= _lastFrame;
        bool musicBoundary = !finished && Seconds + PoserSequence.TimeTolerance >= _soundBoundary;

        if (discontinuity)
            _clearance.Frame = double.NaN;

        SampleScene(discontinuity);

        if (finished)
            FinishPerformance();
        else if (musicBoundary)
            SyncMusic();

        DisplayFrame();
    }
}