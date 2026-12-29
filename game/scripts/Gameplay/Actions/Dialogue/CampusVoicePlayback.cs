using AAReborn.Audio;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal readonly record struct CampusSpeechCue(int SpeakerSeat, int Room, CharacterVoiceClip Clip, int? AboutSeat = null)
{
    internal CampusExchangeItemNames? ExchangeItemNames { get; init; }
    internal CampusRoom? MeetingRoom { get; init; }
}

internal sealed class CampusVoicePlayback(Task preparation, Func<CampusVoicePlayback, double, double> start)
{
    private Action? _onStart;
    private Task? _preparation = preparation;
    private double? _requestedAt;
    private Func<CampusVoicePlayback, double, double>? _start = start;
    private double? _until;
    internal Func<bool>? IsPendingForOwner { get; set; }

    internal double? Remaining(double clock)
    {
        if (_until is { } until)
            return Math.Max(0, until - clock);

        if (_requestedAt.HasValue && IsPendingForOwner?.Invoke() == false)
        {
            _until = clock;
            ReleasePreparation();

            return 0;
        }

        _requestedAt ??= clock;

        // DEVIATION: original loaded speech synchronously before starting its timer; now the speaking controller waits for preparation. Reason: other campus actors can keep moving during asset reads and decoding.
        if (!_preparation!.IsCompleted)
            return null;

        double duration = _start!(this, clock - _requestedAt.Value);
        _until = clock + duration;
        _onStart?.Invoke();
        ReleasePreparation();

        return duration;
    }

    private void ReleasePreparation()
    {
        _preparation = null;
        _start = null;
        _onStart = null;
        IsPendingForOwner = null;
    }

    internal void WhenStarted(Action action)
    {
        if (_until.HasValue)
            action();
        else
            _onStart += action;
    }
}