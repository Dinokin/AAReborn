using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed class PoserPlaybackClock
{
    private const double ClockResponseSeconds = .10;
    private const double ClockResyncSeconds = .5;
    internal readonly AudioStreamPlayer Soundtrack = new();
    private double _outputLatency;
    private double _soundBoundary;
    private double _soundOrigin;
    private double _soundRate;
    private double _soundSpeed;

    internal unsafe bool Sync(PoserPerformance? performance, double seconds, double soundLength, bool playing)
    {
        Soundtrack.Stop();
        _soundBoundary = double.PositiveInfinity;

        if (!playing || Soundtrack.Stream is null)
            return false;

        AssignmentTiming? timing = performance?.AudioTiming;

        if (timing is not null && seconds + PoserSequence.TimeTolerance < timing.Start)
        {
            _soundBoundary = timing.Start;

            return false;
        }

        double end = timing?.End ?? soundLength;

        if (timing is { Repeat: false })
            end = Math.Min(end, timing.Start + (timing.Out - timing.In) / timing.Speed);

        if (seconds + PoserSequence.TimeTolerance >= end)
            return false;

        double sample = timing is null ? seconds : NativeSequence.Runtime->SourceTime(timing.Timing, seconds);
        _soundSpeed = timing?.Speed ?? 1;
        _soundOrigin = seconds - sample / _soundSpeed;
        _soundBoundary = Math.Min(end, _soundOrigin + (timing?.Out ?? soundLength) / _soundSpeed);

        if (sample >= soundLength)
            return false;

        _outputLatency = AudioServer.GetOutputLatency();
        _soundRate = (performance?.Sequence ?? PoserSequence.Empty).Speed;
        Soundtrack.PitchScale = (float)(_soundRate * _soundSpeed);
        Soundtrack.Play((float)sample);

        return true;
    }

    internal bool AtBoundary(double seconds) => seconds + PoserSequence.TimeTolerance >= _soundBoundary;

    internal Step Advance(double delta, double seconds, double speed)
    {
        double next = seconds + delta * speed;
        var discontinuity = false;

        if (next < _soundBoundary && Soundtrack.Playing)
        {
            double audible = _soundOrigin + Soundtrack.GetPlaybackPosition() / _soundSpeed + (AudioServer.GetTimeSinceLastMix() - _outputLatency) * speed;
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

        return new Step(next * VmdMotion.FramesPerSecond, discontinuity);
    }

    internal readonly record struct Step(double Frame, bool Discontinuity);
}