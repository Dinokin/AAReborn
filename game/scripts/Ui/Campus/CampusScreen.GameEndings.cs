using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double PlayerAttackFadeSeconds = 1.3;
    private const double NpcAttackFadeSeconds = 1.2;
    private const double SpecialAttackHoldSeconds = 1.5;
    private const double PlayerAttackRevealSeconds = 0.6;
    private const float NpcAttackRed = 0.8392f;
    private const int PlayerAttackSound = 5;
    private const int NpcAttackSound = 7;
    private CampusSpecialRemoval[]? _npcSpecialAttackRemovals;
    private CampusSpecialAttackRequest? _playerSpecialAttack;
    private ColorRect? _specialAttackCover;
    private double _specialAttackElapsed;
    private AudioStreamPlayer? _specialAttackSound;
    private bool _terminalRequestPending;

    internal double TerminalDayRevealSeconds => _specialAttackCover is null ? PeriodRevealSeconds : _playerSpecialAttack is null ? NpcAttackFadeSeconds : PlayerAttackRevealSeconds;
    internal bool TerminalHasAttackFade => _specialAttackCover is not null;
    internal Color TerminalDayTint => _playerSpecialAttack is null ? new Color(NpcAttackRed, 0, 0) : Colors.Red;
    internal bool TerminalDayAdvanced => _events.DayAdvanced;

    private bool OpenPlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        if (!CanCommitEncounterTerminal() || !LockEncounterTerminal(true))
            return false;

        _playerSpecialAttack = request;
        GameSession.Instance.Social.BeginPlayerSpecialAttack(request);
        int partnerSeat = request.Initiator == _details.PlayerSeat ? request.Recipient : request.Initiator;
        var actionId = (int)request.Action;
        OpenEndingConversation(actionId, partnerSeat, () => BeginSpecialAttackFade(PlayerAttackSound));

        return true;
    }

    private bool OpenPlayerPregnancyReveal(CampusPregnancyReveal reveal)
    {
        if (!CanCommitEncounterTerminal() || !LockEncounterTerminal(true))
            return false;

        GameSession.Instance.Social.BeginPregnancyReveal(reveal);
        OpenEndingConversation((int)CampusAction.RevealPregnancy, reveal.MotherSeat, FinishEncounterTerminal);

        return true;
    }

    private void OpenEndingConversation(int actionId, int partner, Action finished)
    {
        var conversation = new CampusConversation
        {
            Name = "EndingConversation",
            RoomId = _currentRoom,
            RoomWind = _population.WindForRoom(_currentRoom),
            Period = Period
        };

        CampusSocialState social = GameSession.Instance.Social;
        conversation.Configure(_details, social, partner);
        conversation.ConfigureGameEnding(actionId, _events.AwaitCue(finished));
        _conversation = conversation;
        AddChild(conversation);
    }

    private void QueueNpcSpecialAttack(CampusSpecialRemoval[] removals)
    {
        _terminalRequestPending = true;

        Callable.From(_events.AwaitCue(() =>
        {
            _terminalRequestPending = false;

            if (!IsInsideTree() || !LockEncounterTerminal(false))
                return;

            _npcSpecialAttackRemovals = removals;
            BeginSpecialAttackFade(NpcAttackSound);
        })).CallDeferred();
    }

    private void BeginSpecialAttackFade(int sound)
    {
        _specialAttackElapsed = 0;

        _specialAttackCover = new ColorRect
        {
            Name = "SpecialAttackCover",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Stop
        };

        AddChild(_specialAttackCover);
        _specialAttackCover.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var file = $"dse_00_{sound:D2}.wav";

        if (Assets.Instance.Sound(file) is { } effect)
        {
            _specialAttackSound = new AudioStreamPlayer
            {
                Name = "SpecialAttackSound",
                Stream = effect,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects")
            };

            AddChild(_specialAttackSound);
            _specialAttackSound.Play();
        }
    }

    private void ProcessSpecialAttack(double delta)
    {
        if (_specialAttackCover is not { } cover || _encounterTerminalComplete)
            return;

        _specialAttackElapsed += delta;
        double fade = _playerSpecialAttack is null ? NpcAttackFadeSeconds : PlayerAttackFadeSeconds;
        var alpha = (float)Math.Clamp(_specialAttackElapsed / fade, 0, 1);
        cover.Color = new Color(TerminalDayTint, alpha);

        if (_specialAttackElapsed < fade + SpecialAttackHoldSeconds || _specialAttackSound?.Playing == true)
            return;

        if (_playerSpecialAttack is { } attack)
        {
            CampusSpecialAttackResolution outcome = _events.ResolvePlayerEnding(GameSession.Instance, attack);
            _encounterTerminalReturnsTitle = outcome.ReturnToTitle;

            if (outcome.Removal is { } removal)
                ApplySpecialRemoval(removal);
        }
        else
        {
            foreach (CampusSpecialRemoval removal in _npcSpecialAttackRemovals!)
                ApplySpecialRemoval(removal);
        }

        FinishEncounterTerminal();
    }
}