using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Actions.Reactions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double FightFadeDuration = 0.5;
    private const double FightFadeRate = 2;
    private const int FightEffectSlot = 6;
    private const double ActivityResultHoldSeconds = 2;

    private Control? _activityResult;
    private int? _activityResultCue;
    private double _activityResultRemaining;

    private Control? _effortPrompt;
    private ColorRect? _fightFade;
    private double _fightRemaining;
    private int _fightStep;
    private CampusManualFight? ActiveFight => _simulation.ActiveFight;

    private void StartFight(CampusSocialOutcome outcome)
    {
        PlayPlayerGesture(_simulation.BeginFight(outcome));
        _fightStep = (int)ManualFightPhase.FadeOut;
        _fightRemaining = FightFadeDuration;

        _fightFade = new ColorRect
        {
            Name = "FightFade",
            Color = Colors.Transparent
        };

        AddChild(_fightFade);
        _fightFade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private bool ProcessFight(double delta)
    {
        if (ActiveFight is not { } fight)
            return false;

        _fightRemaining -= delta;

        if (_fightStep is (int)ManualFightPhase.FadeOut or (int)ManualFightPhase.FadeIn && _fightFade is { } fade)
        {
            double fadeProgress = _fightStep == (int)ManualFightPhase.FadeOut ? 1 - FightFadeRate * _fightRemaining : FightFadeRate * _fightRemaining;
            var alpha = (float)Math.Clamp(fadeProgress, 0, 1);
            fade.Color = new Color(0, 0, 0, alpha);
        }

        if (_fightRemaining > 0)
            return true;

        switch ((ManualFightPhase)(++_fightStep))
        {
            case ManualFightPhase.Effect:
                // 45CAD0 and 45CB40 use 500 ms fades and wait for effect slot 6.
                _fightRemaining = PlayActivitySound(FightEffectSlot);

                break;
            case ManualFightPhase.FadeIn:
                CompleteManualFightStep();

                break;
            case ManualFightPhase.FadeOut:
            case ManualFightPhase.Complete:
            default:
                FinishManualFight(fight);

                break;
        }

        return true;
    }

    private void CompleteManualFightStep()
    {
        if (_simulation.ResolveFightImpact() is not { } playerFell)
            return;

        if (playerFell)
            PlayPlayerGesture(CampusGesture.FightFall);

        _fightRemaining = FightFadeDuration;
    }

    private void FinishManualFight(CampusManualFight fight)
    {
        _simulation.FinishFightPresentation();
        _fightFade?.QueueFree();
        _fightFade = null;

        if (fight.PartnerWon is not { } won ||
            !OpenConversation(fight.Partner, new ConversationPresentation(CampusContactKind.FightReply)
            {
                Fight = new CampusConversation.FightReply(fight.Outcome, won)
            }))
        {
            _avatar?.ClearGesture();
            _simulation.EndFightWithoutReply();
        }

        RefreshHud();
    }

    private double PlayActivitySound(int slot)
    {
        Assets assets = Assets.Instance;
        var file = $"dse_00_{slot:00}.wav";

        if (assets.Sound(file) is not { } stream)
            return 0;

        var player = new AudioStreamPlayer
        {
            Stream = stream,
            VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects")
        };

        player.Finished += player.QueueFree;
        AddChild(player);

        if (slot == FightEffectSlot && ActiveFight is not null)
            _manualFightEffect = player;

        player.Play();

        return stream.GetLength();
    }

    private void StartPairedGesture(CampusSocialOutcome outcome)
    {
        if (_avatar is not null && _world.StageAffection(outcome) is { } gesture)
            PlayPairedGesture(gesture);
    }

    private void StopPairedGesture()
    {
        if (!_world.RestorePairedGesture())
            return;

        _actor.Transform = _world.PlayerLocation.Pose;
        _avatar?.ClearGesture();
    }

    private void PlayPairedGesture(CampusGesture playerGesture)
    {
        _actor.Transform = _world.PlayerLocation.Pose;
        PlayPlayerGesture(playerGesture, _world.Motion(_details.PlayerSeat).EyeExpression);
    }

    private void StartEffortPrompt(int actionId, int initiator, int recipient)
    {
        StartEffortPrompt(actionId, initiator, recipient, choice => _autonomy?.ChooseEffort(choice));
    }

    private void StartEffortPrompt(int actionId, int initiator, int recipient, Action<int> applyEffort)
    {
        // 59ED90 uses TriSelect mode 1 and defaults to the third choice after 10 seconds.
        _activities.RequestEffort(applyEffort);
        // Native AD0 is initialized to AD4: the readiness wait is already
        // satisfied here. The fade, not a second 2/4-second delay, gates UI.
        _activities.BeginEffortPrompt();

        if (_world.StageMassage(actionId, initiator, recipient) is { } gesture)
            PlayPairedGesture(gesture);

        BeginActivityPresentation(CampusGroupRules.UsesRoomArrival(actionId));

        _effortPrompt = new Control
        {
            Name = "ActivityEffort",
            MouseFilter = MouseFilterEnum.Stop,
            Visible = false
        };

        _activityPresentation!.AddChild(_effortPrompt);
        UiLayout.CenterFrame(_effortPrompt);
        AddEffortChoices(_effortPrompt, ChooseEffort);
    }

    private static void AddEffortChoices(Control prompt, Action<int> choose)
    {
        // 45DD90 and 59ED90 both use TriSelect mode 1 (GATU, GUDA, HODO).
        AddChoice(CampusEffortChoice.WorkHard, "Work hard!", ChoicePosition.Left);
        AddChoice(CampusEffortChoice.WorkQuick, "Work quick!", ChoicePosition.Right);
        AddChoice(CampusEffortChoice.WorkNormally, "Work normally!", ChoicePosition.Bottom);

        void AddChoice(CampusEffortChoice choice, string fallback, ChoicePosition position)
        {
            string text = Assets.Instance.Strings.Get($"campus.effort.{choice}", fallback);
            CampusChoices.Add(prompt, $"Choice{(int)choice}", text, position).Pressed += () => choose((int)choice);
        }
    }

    private bool ProcessEffortPrompt(double delta)
    {
        if (_effortPrompt is not { } prompt)
            return false;

        if (!ActivityBlack)
            return true;

        if (!prompt.Visible)
            prompt.Show();
        else if (_activities.TickEffortPrompt(delta) is { } choice)
            ChooseEffort((int)choice);

        return true;
    }

    private void ChooseEffort(int choice)
    {
        if (_effortPrompt is not { Visible: true } prompt)
            return;

        _effortPrompt = null;
        prompt.Hide();
        prompt.QueueFree();
        StopPairedGesture();

        _activities.ChooseEffort(choice);
    }

    private bool ShowActivityResult(int actionId, int initiator, int outcomeTier)
    {
        if (OriginalActivityResults.ActivityRow(actionId, initiator == _details.PlayerSeat, outcomeTier) is not { } resultTextRow)
            return false;

        BeginActivityPresentation();

        var panel = new Control
        {
            Name = "ActivityOutcome",
            Visible = false
        };

        _activityResult = panel;
        _activityResultRemaining = ActivityResultHoldSeconds;
        _activityPresentation!.AddChild(panel);
        AddActivityResultText(panel, resultTextRow);
        _activityResultCue = OriginalActivityResults.ResultEffect(outcomeTier);

        return true;
    }

    private bool ProcessActivityResult(double delta)
    {
        if (_activityResult is not { } resultPanel)
            return false;

        if (!ActivityBlack)
            return true;

        if (!resultPanel.Visible)
        {
            resultPanel.Show();

            if (_activityResultCue is { } cue)
                PlayActivitySound(cue);

            _activityResultCue = null;
        }

        _activityResultRemaining -= delta;

        if (_activityResultRemaining <= 0)
        {
            _activityResult = null;
            resultPanel.Hide();
            resultPanel.QueueFree();
            RevealActivity();
        }

        return true;
    }

    private void FinishPlayerActivity(CampusActivityResult result)
    {
        ClearPlayerGroupLine();

        if (!result.Success && Travel.ActivityDestination is not null)
            StopWalking();

        if (result.Initiator == _details.PlayerSeat && CampusGroupRules.Supports(result.ActionId))
            ClearPlayerGroupCall();

        switch (_activities.ContinueActivity(result, _world, _autonomy!, _details.PlayerSeat))
        {
            case CampusActivityContinuation.SpecialDoor:
                BeginSpecialDoorEncounter(CampusPlayerActivities.SpecialDoorInvitation(_world, result.Initiator, _details.PlayerSeat, _currentRoom));

                return;
            case CampusActivityContinuation.SkipClass:
                BeginSkipClassActivity(_activities.SkipClassActivity);
                _activities.ClearSkipClass();

                return;
            case CampusActivityContinuation.GroupOuting:
                BeginCompletedGroupOuting(result.ActionId, result.Initiator, result.Participants);

                return;
            case CampusActivityContinuation.Departure:
                CompleteStationDeparture(new StationDeparture(result.ActionId, result.Initiator, result.Participants));

                return;
            case CampusActivityContinuation.WalkToExit:
                _avatar?.SetRunning(Travel.ManualMotion.Running);
                _hud.Show();
                RefreshHud();

                return;
            case CampusActivityContinuation.StopTravel:
                StopWalking();

                break;
            case CampusActivityContinuation.Finish:
                if (result.Success && result.Outcome is { } score && ShowActivityResult(result.ActionId, result.Initiator, score))
                    return;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }

        if (_activityPresentation is not null)
        {
            RevealActivity();

            return;
        }

        _simulation.ReleasePlayer();

        if (result.Initiator == _details.PlayerSeat && CampusGroupRules.Supports(result.ActionId))
            _hud.Show();

        RefreshHud();
    }

    private void CompleteStationDeparture(StationDeparture departure)
    {
        _autonomy?.ReleaseStationDeparture(departure);
        StopPlayerRunning();
        RefreshHud();

        if (departure.EndsDay)
        {
            _simulation.ReleasePlayer();
            Advance(false);
        }
        else
        {
            BeginOuting(departure);
        }
    }

    private void StartPlayerGroup(int actionId)
    {
        if (!CanNavigate || InDoorway)
            return;

        if (actionId == (int)CampusAction.GroupBefriend)
        {
            if (CampusGroupRules.CanIntroduce(_details.Roster.Count))
                OpenGroupSubject();

            return;
        }

        StartPlayerGroup(actionId, null);
    }

    private void OpenGroupSubject()
    {
        StopWalking();
        StopNpcVoice();
        PauseRoomActors(true);
        _hud.Hide();
        RosterScreen roster = GD.Load<PackedScene>(RosterScreen.ScenePath).Instantiate<RosterScreen>();
        roster.Name = "GroupSubject";
        roster.ConfigureConversationSubjects(seat => seat != _details.PlayerSeat && _details.Roster.ContainsKey(seat));

        roster.CampusTargetSelected += seat =>
        {
            CloseGroupSubject();
            StartPlayerGroup((int)CampusAction.GroupBefriend, seat);
        };

        roster.Closed += CloseGroupSubject;
        _groupSubject = roster;
        AddChild(roster);
        CueRequested?.Invoke(CampusCue.Open);
    }

    private void CloseGroupSubject()
    {
        if (_groupSubject is not { } roster)
            return;

        _groupSubject = null;
        RemoveChild(roster);
        roster.QueueFree();
        PauseRoomActors(false);
        _hud.Show();
        RefreshHud();
    }

    private void StartPlayerGroup(int actionId, int? subject)
    {
        if (!CanNavigate || InDoorway || _autonomy is not { } autonomy)
            return;

        if (autonomy.PreparePlayerGroup(actionId, _currentRoom, Period, subject) is not { } group)
        {
            ShowNotice("No one agreed to join.");

            return;
        }

        StopWalking();
        CueRequested?.Invoke(CampusCue.Confirm);

        if (actionId != (int)CampusAction.GroupBefriend)
            _hud.Hide();

        _simulation.StartPlayerGroup(group);
        RefreshHud();
    }

    private enum ManualFightPhase
    {
        FadeOut = 0,
        Effect = 1,
        FadeIn = 2,
        Complete = 3
    }
}