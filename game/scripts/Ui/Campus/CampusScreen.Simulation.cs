using Godot;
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

        CampusConversationReservation? conversation = _conversation is { } current
            ? new(current.PartnerSeat, current.SimulationActionId, current.SimulationOther, current.SimulationParticipants)
            {
                Intervention = current.ManualIntervention
            }
            : null;
        var reservations = new CampusManualReservations
        {
            Conversation = conversation,
            IncomingGroup = _activities.IncomingGroup?.Task,
            Fight = _manualFight,
            GesturePartner = _gesturePose?.Partner,
            Outing = _activities.Outing,
            ShowFightFall = _fightStep >= (int)ManualFightPhase.FadeIn,
            PlayerBusy = _playerActivity,
            Dismissing = _dismissalDestination is not null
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
        ClearAssetPreparation();
        _events.Cancel();
        GameSettings.Instance.ValueChanged -= ApplyEncounterBackgroundSettings;
        _autonomy?.DetachAiActivitySource();
        if (_ambienceSocial is { } social && ReferenceEquals(social.AmbienceCategorySource?.Target, this))
        {
            social.AmbienceCategorySource = null;
        }

        _ambienceSocial = null;
    }

    private void TickCampusSimulation(double delta)
    {
        if (!RoomAvailable || _map.Visible || _goingHome || _groupSubject is not null ||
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
        MirrorAutoPlayer();
    }

    private CampusActorLocation ReadPlayerLocation()
    {
        return new(_currentRoom, _actor.Transform);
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
        _world.TickMorning(
            delta,
            Period,
            _details.Weekday,
            _currentRoom);
        _autonomy?.Update(
            delta,
            Period,
            npcSpeed,
            _currentRoom);
    }
}
