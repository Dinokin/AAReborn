using AAReborn.Characters.Rendering.Shared;
using PlaybackEvent = AAReborn.Characters.Rendering.Shared.NativeSequence.Event;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private NativeSequence.Clock _clock;

    private unsafe void SetFrame(double frame)
    {
        NativeSequence.Runtime->Seek(ref _clock, frame, _lastFrame);
    }

    private unsafe void SyncMusic()
    {
        bool enabled = _sequenceAudio && _playing && !_scrubbing && !_capturing;
        var music = new NativeSequence.Music(_soundtrack.GetInstanceId(), _soundLength, Sequence.Speed, enabled ? 1 : 0);
        NativeSequence.Timing? timing = _performance?.AudioTiming?.Timing;
        NativeSequence.Timing clip = timing.GetValueOrDefault();

        if (NativeSequence.Runtime->SyncMusic(ref _clock, music, timing.HasValue ? &clip : null) == 0)
            return;

        SetMusicEnabled(_music.ButtonPressed);
        ApplySequenceVolume();
    }

    public override unsafe void _PhysicsProcess(double delta)
    {
        if (!_playing || _scrubbing || _capturing)
            return;

        var tick = new NativeSequence.Tick(_soundtrack.GetInstanceId(), delta, Sequence.Speed, _lastFrame);

        if (RangeActive || Sequence.Loop)
            tick = tick with
            {
                Loop = 1,
                Start = LoopStart,
                End = LoopEnd
            };

        PlaybackEvent playback = NativeSequence.Runtime->Advance(ref _clock, tick);

        if (playback == PlaybackEvent.Seek)
        {
            SeekPerformance(_frame);

            return;
        }

        bool discontinuity = playback is PlaybackEvent.Resync or PlaybackEvent.ResyncFinish or PlaybackEvent.ResyncMusic;

        if (discontinuity)
            _clearance.Frame = double.NaN;

        SampleProps();

        foreach (Performer performer in _performers.Values)
        {
            if (!performer.Eligible || performer.Playback.Holding || performer.Actor is null)
                continue;

            if (discontinuity)
            {
                SeekPerformer(performer);

                if (performer.Playback.Holding)
                    SetPerformerPhysics(performer, false);

                continue;
            }

            SamplePerformer(performer, false);

            if (performer.Playback.Step(NativeSequence.PerformanceAction.Finish, _frame))
                HoldAfterPhysics(performer);
        }

        SampleSequence();

        if (playback is PlaybackEvent.Finish or PlaybackEvent.ResyncFinish)
            FinishPerformance(true);
        else if (playback is PlaybackEvent.Music or PlaybackEvent.ResyncMusic)
            SyncMusic();

        DisplayFrame();
    }
}