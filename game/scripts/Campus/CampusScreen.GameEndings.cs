using Godot;

public partial class CampusScreen
{
    private const double PlayerAttackFadeSeconds = 1.3;
    private const double NpcAttackFadeSeconds = 1.2;
    private const double SpecialAttackHoldSeconds = 1.5;
    private const double PlayerAttackRevealSeconds = 0.6;
    private const float NpcAttackRed = 0.8392f;
    private const int PlayerAttackSound = 5;
    private const int NpcAttackSound = 7;
    private CampusSpecialAttackRequest? _playerSpecialAttack;
    private CampusSpecialRemoval[]? _npcSpecialAttackRemovals;
    private ColorRect? _specialAttackCover;
    private AudioStreamPlayer? _specialAttackSound;
    private double _specialAttackElapsed;
    private bool _terminalRequestPending;

    internal double TerminalDayRevealSeconds => _specialAttackCover is null ? PeriodRevealSeconds : _playerSpecialAttack is null ? NpcAttackFadeSeconds : PlayerAttackRevealSeconds;
    internal bool TerminalHasAttackFade => _specialAttackCover is not null;
    internal Color TerminalDayTint => _playerSpecialAttack is null ? new Color(NpcAttackRed, 0, 0) : Colors.Red;
    internal bool TerminalDayAdvanced
    {
        get; private set;
    }

    private bool OpenPlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        if (!CanCommitEncounterTerminal() || !LockEncounterTerminal(returnToTitle: true))
        {
            return false;
        }

        _playerSpecialAttack = request;
        ClassSaves.Instance.Social.BeginPlayerSpecialAttack(request);
        int partnerSeat = request.Initiator == _details.PlayerSeat ? request.Recipient : request.Initiator;
        int actionId = (int)request.Action;
        OpenEndingConversation(
            actionId,
            partnerSeat,
            () => BeginSpecialAttackFade(PlayerAttackSound));

        return true;
    }

    private bool OpenPlayerPregnancyReveal(CampusPregnancyReveal reveal)
    {
        if (!CanCommitEncounterTerminal() || !LockEncounterTerminal(returnToTitle: true))
        {
            return false;
        }

        ClassSaves.Instance.Social.BeginPregnancyReveal(reveal);
        OpenEndingConversation(
            (int)CampusAction.RevealPregnancy,
            reveal.MotherSeat,
            FinishEncounterTerminal);

        return true;
    }

    private void OpenEndingConversation(int actionId, int partner, Action finished)
    {
        var conversation = new CampusConversation
        {
            Name = "EndingConversation",
            RoomId = _currentRoom,
            Period = _period,
        };
        var social = ClassSaves.Instance.Social;
        conversation.Configure(_details, social, partner);
        conversation.ConfigureGameEnding(actionId, finished);
        _conversation = conversation;
        AddChild(conversation);
        conversation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void QueueNpcSpecialAttack(CampusSpecialAttackRequest request, CampusSpecialRemoval[] removals)
    {
        _terminalRequestPending = true;
        Callable.From(
            () =>
            {
                _terminalRequestPending = false;
                if (!IsInsideTree() || !LockEncounterTerminal(returnToTitle: false))
                {
                    return;
                }

                _npcSpecialAttackRemovals = removals;
                BeginSpecialAttackFade(NpcAttackSound);
            }).CallDeferred();
    }

    private void BeginSpecialAttackFade(int sound)
    {
        _specialAttackElapsed = 0;
        _specialAttackCover = new ColorRect
        {
            Name = "SpecialAttackCover",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Stop,
        };
        AddChild(_specialAttackCover);
        _specialAttackCover.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        string file = $"dse_00_{sound:D2}.wav";
        if (Assets.Instance.Sound(file) is { } effect)
        {
            _specialAttackSound = new AudioStreamPlayer
            {
                Name = "SpecialAttackSound",
                Stream = effect,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects"),
            };
            AddChild(_specialAttackSound);
            _specialAttackSound.Play();
        }
    }

    private void ProcessSpecialAttack(double delta)
    {
        if (_specialAttackCover is not { } cover || _encounterTerminalComplete)
        {
            return;
        }

        _specialAttackElapsed += delta;
        double fade = _playerSpecialAttack is null ? NpcAttackFadeSeconds : PlayerAttackFadeSeconds;
        float alpha = (float)Math.Clamp(_specialAttackElapsed / fade, 0, 1);
        cover.Color = new Color(TerminalDayTint, alpha);
        if (_specialAttackElapsed < fade + SpecialAttackHoldSeconds || _specialAttackSound?.Playing == true)
        {
            return;
        }

        if (_playerSpecialAttack is { } attack)
        {
            var saves = ClassSaves.Instance;
            var social = saves.Social;
            if (social.PlayerSurvivesSpecialAttack(attack))
            {
                saves.ReturnFromCampus();
                saves.TrySleep();
                TerminalDayAdvanced = true;
            }

            var outcome = social.CompletePlayerSpecialAttack(attack);
            _encounterTerminalReturnsTitle = outcome.ReturnToTitle;
            if (outcome.Removal is { } removal)
            {
                ApplySpecialRemoval(removal);
            }
        }
        else
        {
            foreach (var removal in _npcSpecialAttackRemovals!)
            {
                ApplySpecialRemoval(removal);
            }
        }

        FinishEncounterTerminal();
    }
}
