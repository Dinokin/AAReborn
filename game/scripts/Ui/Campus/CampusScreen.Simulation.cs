using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private IEnumerable<int> ManualInteractionSeats()
    {
        if (_conversation is { } conversation)
        {
            yield return _details.PlayerSeat;
            foreach (int participantSeat in conversation.SimulationParticipants)
            {
                yield return participantSeat;
            }
        }
        if (_incomingGroup is { } incoming)
        {
            yield return _details.PlayerSeat;
            yield return incoming.Initiator;
            foreach (int participantSeat in incoming.Participants)
            {
                yield return participantSeat;
            }
        }
        if (_fight is { } fight)
        {
            yield return fight.InitiatorSeat;
            yield return fight.RecipientSeat;
        }
        if (_gesturePose is { } gesture)
        {
            yield return _details.PlayerSeat;
            yield return gesture.Partner;
        }
        if (_outing is { } outing)
        {
            yield return outing.Initiator;
            foreach (int participantSeat in outing.Participants)
            {
                yield return participantSeat;
            }
        }
        if (_playerActivity && _autonomy?.ManualPlayerFollowingActivity != true || _dismissalDestination is not null)
        {
            yield return _details.PlayerSeat;
        }
    }

    private void RefreshSimulationReservations()
    {
        if (_autonomy is null)
        {
            return;
        }

        if ((_fight ?? _fightResult) is { } fight)
        {
            int initiatorGestureId = (int)CampusMotion.FightStance(GameSession.Instance.Social.FightStyle(fight.InitiatorSeat));
            int recipientGestureId = (int)CampusMotion.FightStance(GameSession.Instance.Social.FightStyle(fight.RecipientSeat));
            if (_fightStep >= (int)ManualFightPhase.FadeIn && _fightPartnerWon is { } partnerWon)
            {
                int partner = fight.InitiatorSeat == _details.PlayerSeat ? fight.RecipientSeat : fight.InitiatorSeat;
                int loser = partnerWon ? _details.PlayerSeat : partner;
                if (loser == fight.InitiatorSeat)
                {
                    initiatorGestureId = (int)CampusGesture.FightFall;
                }
                else
                {
                    recipientGestureId = (int)CampusGesture.FightFall;
                }
            }
            _autonomy.SetManualFightContext(
                fight.InitiatorSeat,
                fight.RecipientSeat,
                initiatorGestureId,
                recipientGestureId);
        }
        else if (_conversation is { ManualIntervention: { } intervention })
        {
            _autonomy.SetManualInterventionContext(intervention);
        }
        else if (_conversation is { } conversation)
        {
            _autonomy.SetManualConversationContext(
                _details.PlayerSeat,
                conversation.PartnerSeat,
                conversation.SimulationActionId,
                conversation.SimulationOther);
        }
        else if (_dismissalDestination is not null)
        {
            _autonomy.SetManualDismissalContext(_details.PlayerSeat);
        }
        else
        {
            _autonomy.ClearManualAiContext();
        }

        var seats = ManualInteractionSeats().ToHashSet();
        _autonomy.SetManualInteractionSeats(seats);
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
            HasActiveEncounter || !CampusSchedule.IsFreeTime(_period))
        {
            return;
        }

        RefreshSimulationReservations();
        TickPopulation(delta);
        if (_activityTravelDestination is not null && _autonomy?.ManualPlayerFollowingActivity == true)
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
        return _currentRoom == room && _route.Count == 0 && _waypoints.Count == 0;
    }

    private void TickPopulation(double delta)
    {
        var settings = GameSettings.Instance;
        float npcSpeed = settings.GetValue("additional", "npc_speed_enabled").AsBool()
            ? settings.GetValue("additional", "npc_speed").AsSingle() : 1f;
        _world.TickMorning(
            delta,
            _period,
            _details.Weekday,
            _currentRoom);
        _autonomy?.Update(
            delta,
            _period,
            npcSpeed,
            _currentRoom);
    }
}
