using AAReborn.AssetLoading;
using AAReborn.Characters.Personalities;
using Godot;

namespace AAReborn.Audio;

internal sealed record PreparedDialogueVoice(AudioStream Stream, VoiceMouth? Mouth);

internal sealed class QueuedDialogueVoice
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task<PreparedDialogueVoice?> _preparation;

    internal QueuedDialogueVoice(PersonalityResource resource, bool animateMouth)
    {
        Resource = resource;
        _preparation = Assets.Instance.PrepareDialogueVoice(resource, animateMouth, _cancellation.Token);
    }

    internal PersonalityResource Resource { get; }
    internal bool Ready => _preparation.IsCompleted;

    internal PreparedDialogueVoice? Take()
    {
        _cancellation.Dispose();

        return _preparation.GetAwaiter().GetResult();
    }

    internal PreparedDialogueVoice? TakeIfReady()
    {
        if (_preparation.IsCompletedSuccessfully)
            return Take();

        Discard();

        return null;
    }

    internal void Discard()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
        _ = _preparation.ContinueWith(Release, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        static void Release(Task<PreparedDialogueVoice?> finished)
        {
            if (finished.IsCompletedSuccessfully)
                finished.Result?.Stream.Dispose();
            else if (finished.IsFaulted)
                _ = finished.Exception;
        }
    }
}