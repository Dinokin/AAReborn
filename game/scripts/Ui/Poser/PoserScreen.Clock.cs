using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const double ClockResponseSeconds = .10;
    private const double ClockResyncSeconds = .5;
    private double _soundRate;
    private double _soundOrigin;
    private double _soundBoundary;

    private void SyncMusic()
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

        if (seconds + PoserSequence.TimeTolerance >= (timing?.AudioEnd ?? _soundLength))
            return;

        double sample = timing?.Sample(seconds) ?? seconds;
        double speed = timing?.Speed ?? 1;
        _soundOrigin = seconds - sample / speed;
        _soundBoundary = Math.Min(timing?.AudioEnd ?? _soundLength, _soundOrigin + (timing?.Out ?? _soundLength) / speed);

        if (sample >= _soundLength)
            return;

        SetMusicEnabled(_music.ButtonPressed);
        _outputLatency = AudioServer.GetOutputLatency();
        _soundRate = Sequence.Speed;
        _soundtrack.PitchScale = (float)(Sequence.Speed * speed);
        _soundtrack.Play((float)sample);
        ApplySequenceVolume();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_playing || _scrubbing || _capturing)
            return;

        double seconds = Seconds;
        double next = seconds + delta * Sequence.Speed;
        var discontinuity = false;

        if (next < _soundBoundary && _soundtrack.Playing)
        {
            double speed = _performance?.AudioTiming?.Speed ?? 1;
            double audible = _soundOrigin + _soundtrack.GetPlaybackPosition() / speed + (AudioServer.GetTimeSinceLastMix() - _outputLatency) * Sequence.Speed;
            double clock = Math.Clamp(audible, 0, _soundBoundary);
            next = seconds + delta * _soundRate;
            double error = clock - next;
            discontinuity = error > ClockResyncSeconds;

            if (discontinuity)
            {
                next = clock;
                _soundRate = Sequence.Speed;
            }
            else
            {
                // Follow the audio clock without passing its block-sized jumps into the springs.
                double response = 1 - Math.Exp(-delta / ClockResponseSeconds);
                next += response * error;
                _soundRate = Math.Clamp(_soundRate + response * response * error / (4 * delta), 0, Engine.MaxPhysicsStepsPerFrame);
            }

            next = Math.Max(next, seconds);
        }

        double nextFrame = next * VmdMotion.FramesPerSecond;

        if (RangeActive || Sequence.Loop)
        {
            double start = LoopStart;
            double end = LoopEnd;

            if (nextFrame < start || nextFrame >= end)
            {
                SeekPerformance(nextFrame < start ? start : start + (nextFrame - end) % (end - start));

                return;
            }
        }

        _frame = Math.Min(nextFrame, _lastFrame);

        if (discontinuity)
            _cameraSightlineFrame = double.NaN;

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

            SamplePerformer(performer, false);

            if (_frame < performer.EndFrame)
                continue;

            performer.Holding = true;

            if (performer.Running)
                HoldAfterPhysics(performer);
        }

        SampleSequence();

        if (_frame >= _lastFrame)
            FinishPerformance(true);
        else if (Seconds + PoserSequence.TimeTolerance >= _soundBoundary)
            SyncMusic();

        DisplayFrame();
    }
}
