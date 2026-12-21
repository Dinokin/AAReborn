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

        if (!_sequenceAudio || !_playing || _scrubbing || _capturing || _soundtrack.Stream is null)
            return;

        AssignmentTiming? timing = _performance?.AudioTiming;
        double seconds = Seconds;

        if (timing is not null && seconds + PoserSequence.TimeTolerance < timing.Start)
        {
            _soundBoundary = timing.Start;

            return;
        }

        double end = timing?.End ?? _soundLength;

        if (timing is { Repeat: false })
            end = Math.Min(end, timing.Start + (timing.Out - timing.In) / timing.Speed);

        if (seconds + PoserSequence.TimeTolerance >= end)
            return;

        double sample = timing is null ? seconds : NativeSequence.Runtime->SourceTime(timing.Timing, seconds);
        _soundSpeed = timing?.Speed ?? 1;
        _soundOrigin = seconds - sample / _soundSpeed;
        _soundBoundary = Math.Min(end, _soundOrigin + (timing?.Out ?? _soundLength) / _soundSpeed);

        if (sample >= _soundLength)
            return;

        _outputLatency = AudioServer.GetOutputLatency();
        _soundRate = Sequence.Speed;
        _soundtrack.PitchScale = (float)(_soundRate * _soundSpeed);
        _soundtrack.Play((float)sample);
        ApplySequenceVolume();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_playing || _scrubbing || _capturing)
            return;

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
        PlaybackRange range = CurrentRange();

        if (range.Loop && range.End > range.Start && (nextFrame < range.Start || nextFrame >= range.End))
        {
            _frame = nextFrame < range.Start ? range.Start : range.Start + (nextFrame - range.End) % (range.End - range.Start);
            SeekPerformance(_frame);

            return;
        }

        _frame = Math.Min(nextFrame, _lastFrame);
        bool finished = _frame >= _lastFrame;
        bool musicBoundary = !finished && Seconds + PoserSequence.TimeTolerance >= _soundBoundary;

        if (discontinuity)
            _clearance.Frame = double.NaN;

        SampleProps();

        foreach (Performer performer in _performers.Values)
        {
            if (!performer.Eligible || performer.Holding || performer.Actor is null)
                continue;

            if (discontinuity)
            {
                SeekPerformer(performer);

                if (performer.Holding)
                    SetPerformerPhysics(performer, false);

                continue;
            }

            if (_frame >= performer.EndFrame)
            {
                performer.Holding = true;
                performer.PendingHold = performer.Running;
            }

            SamplePerformer(performer, false);

            if (performer.PendingHold)
                HoldAfterPhysics(performer);
        }

        SampleSequence();

        if (finished)
            FinishPerformance(true);
        else if (musicBoundary)
            SyncMusic();

        DisplayFrame();
    }
}