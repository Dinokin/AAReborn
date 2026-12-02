using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private void RefreshSimulationReservations()
    {
        if (_autonomy is not { } autonomy)
            return;

        var reservations = new CampusManualReservations
        {
            Conversation = _conversation?.Reservation,
            IncomingGroup = _activities.IncomingGroup?.Task,
            Fight = _manualFight,
            GesturePartner = _world.PairedGesturePartner,
            Outing = _activities.Outing,
            ShowFightFall = _fightStep >= (int)ManualFightPhase.FadeIn,
            PlayerBusy = _playerActivity,
            Dismissing = Travel.DismissalDestination is not null
        };
        var seats = autonomy.UpdateManualReservations(reservations);
        // The native free-time update continues55BA10 with an ADV controller
        // present. Only the interaction's controllers are held, not the roster.
        if (!_map.Visible && _groupSubject is null && _periodTransition is null && !HasActiveEncounter &&
            _room.ActorRoot is { } actorRoot)
        {
            actorRoot.ProcessMode = ProcessModeEnum.Inherit;
        }

        _population.SetManualInteractionActors(seats);
        _actor.ProcessMode = ProcessModeEnum.Inherit;
    }

    public override void _ExitTree()
    {
        CancelConversationPartner();
        GameSession.Instance.DetachCampusClock(_periodClock);
        ClearAssetPreparation();
        _events.Cancel();
        GameSettings.Instance.ValueChanged -= ApplyAutoPlayerSettings;
        GameSettings.Instance.ValueChanged -= ApplyEncounterBackgroundSettings;
        _autonomy?.DetachCampusSources();
    }

    // DEVIATION: the original updates the roster once per frame; use the physics tick so rendering FPS cannot change how often NPCs perceive or act.
    public override void _PhysicsProcess(double delta)
    {
        if (_preparingDeparture || !RoomAvailable || _encounterTerminalActive || TryBeginCalendarEnding())
            return;

        ApplyModuleRoster();
        SyncAutoPlayerControl();
        if (_clubPicker is not null || _clothesSelector is not null)
            return;

        AdvanceCampusSimulation(delta);
        CancelAbandonedConversationPreparation();
        // DEVIATION: original sampled campus music each render frame; now it samples each physics tick. Reason: its decisions read the updated NPC states.
        if (_periodTransition is null && !_encounterTerminalActive)
            UpdateCampusMusic(delta);
    }

    private void AdvanceCampusSimulation(double delta)
    {
        if (HasActiveEncounter && _periodTransition is null)
        {
            // 43AC30 continues the roster update (55BA10) during the player's encounter.
            TickPopulation(delta);

            return;
        }

        if (_map.Visible || _goingHome || _groupSubject is not null ||
            _periodTransition is not null && (_events.Phase != CampusEventPhase.FadingOut || _events.Prepared) ||
            HasActiveEncounter || !CampusSchedule.IsFreeTime(Period))
        {
            return;
        }

        RefreshSimulationReservations();
        TickPopulation(delta);
        if (Travel.ActivityDestination is not null && _autonomy?.ManualPlayerFollowingActivity == true)
            StopWalking();

        UpdatePublicSlapPose();
        ProjectPlayerLocation();
    }

    private Transform3D PlayerTransform
    {
        get => _world?.PlayerLocation.Pose ?? _actor.Transform;
        set
        {
            _world?.SetPlayerPose(value);
            _actor.Transform = value;
        }
    }

    private Vector3 PlayerPosition
    {
        get => PlayerTransform.Origin;
        set => PlayerTransform = new(PlayerTransform.Basis, value);
    }

    private void FacePlayer(float yaw)
    {
        _world.FacePlayer(yaw);
        _actor.Transform = _world.PlayerLocation.Pose;
    }

    private void StopPlayerRunning()
    {
        Travel.SetRunning(false);
        _avatar?.SetRunning(Travel.ManualMotion.Running);
    }

    private CampusAnimationPresentation ReadAnimationPresentation()
    {
        return new(_avatar, _conversation is not null && _map?.Visible != true);
    }

    private void PlayPlayerGesture(CampusGesture gesture, CampusEyeExpression eyes = CampusEyeExpression.Neutral)
    {
        Travel.SetRunning(false);
        if (_avatar is { } avatar && avatar.HasGesture(gesture))
        {
            avatar.PlayGesture(gesture);
            avatar.SetEyeExpression(eyes);
        }
    }

    private CampusActorLocation ReadPlayerLocation()
    {
        return _world?.PlayerLocation ?? new(_currentRoom, _actor.Transform);
    }

    private bool PlayerArrived(int room)
    {
        return Travel.Arrived(_currentRoom, room);
    }

    private void TickPopulation(double delta)
    {
        var settings = GameSettings.Instance;
        float npcSpeed = settings.GetValue("additional", "npc_speed_enabled").AsBool()
            ? settings.GetValue("additional", "npc_speed").AsSingle() : 1f;
        int playerRoom = _world.PlayerLocation.Room;
        Travel.SetRate(_world.PlayerAnimationRate(GameSession.Instance.Social));
        _world.TickMorning(
            delta,
            Period,
            _details.Weekday,
            playerRoom);
        _autonomy?.Update(
            delta,
            Period,
            npcSpeed,
            playerRoom);
    }
}
