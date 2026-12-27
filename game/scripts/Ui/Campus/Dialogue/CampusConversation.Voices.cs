using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Personalities;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private QueuedDialogueVoice? _currentLineVoice;
    private Task<byte[]?>? _lineCamera;
    private QueuedDialogueVoice? _nextLineVoice;
    private Action<PreparedDialogueVoice?>? _presentLineVoice;
    private int _voiceClassGeneration;
    private bool HasPendingLineVoice => _presentLineVoice is not null || _pendingObserverChallenge is not null;
    private bool LineVoiceActive => HasPendingLineVoice || _voice.Playing;
    private bool VoiceOwnerExpired => IsQueuedForDeletion() || _voiceClassGeneration != Assets.Instance.ClassCacheGeneration;

    private void PrepareLineVoice(int lineIndex, int personality, Action<PreparedDialogueVoice?> present)
    {
        if (VoiceOwnerExpired)
            return;

        _currentLineVoice?.Discard();
        PersonalityResource? current = Resolve(lineIndex);

        if (_nextLineVoice is { } next && (lineIndex == 0 || next.Resource != current))
        {
            next.Discard();
            _nextLineVoice = null;
        }

        _currentLineVoice = _nextLineVoice ?? Queue(current);
        _nextLineVoice = Queue(Resolve(lineIndex + 1));
        _presentLineVoice = present;

        if (!AwaitingOpeningFrame)
            TickPreparedLineVoice();

        PersonalityResource? Resolve(int index)
        {
            if (index >= _lines.Length || string.IsNullOrEmpty(_lines[index].File))
                return null;

            return CharacterVoice.ResolveMember(Assets.Instance, personality, _lines[index].File, _teacherDismissalFinished is not null ? _teacherDismissalIdentity.VoiceCode : null);
        }

        QueuedDialogueVoice? Queue(PersonalityResource? resource) => resource is null ? null : new QueuedDialogueVoice(resource, _teacherDismissalFinished is null);
    }

    private bool TickPreparedLineVoice()
    {
        if (VoiceOwnerExpired)
        {
            StopLineVoice();
            _manualContestChallengeVoice?.Stop();

            return true;
        }

        if (!HasPendingLineVoice)
            return false;

        if (_lineCamera is { IsCompleted: false } || _currentLineVoice is { Ready: false } || _pendingObserverChallenge is { Ready: false })
            return true;

        _lineCamera = null;
        PreparedDialogueVoice? challenge = _pendingObserverChallenge?.Take();
        _pendingObserverChallenge = null;

        if (challenge is not null)
            StartObserverChallenge(challenge);

        PreparedDialogueVoice? voice = _currentLineVoice?.Take();
        _currentLineVoice = null;
        Action<PreparedDialogueVoice?>? present = _presentLineVoice;
        _presentLineVoice = null;
        present?.Invoke(voice);

        return true;
    }

    private void StopLineVoice(bool keepObserverChallenge = false)
    {
        _lineCamera = null;
        _voice.Stop();
        _currentLineVoice?.Discard();
        _nextLineVoice?.Discard();
        _currentLineVoice = null;
        _nextLineVoice = null;
        _presentLineVoice = null;

        if (!keepObserverChallenge)
            DiscardObserverChallenge();
    }

    private void DiscardObserverChallenge()
    {
        _pendingObserverChallenge?.Discard();
        _pendingObserverChallenge = null;
    }
}