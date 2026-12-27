using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _greetingStartled = [];
    private readonly Dictionary<int, ManualGreetingContact> _manualGreetingRoutines = [];

    internal CampusGreetingContext CaptureGreetingContext(int speaker)
    {
        int[] occupants = OtherRoomSeats(speaker).ToArray();
        CampusAiActivity activity = ReadAiActivity(speaker);
        bool wasFollowing = activity.ActionId == (int)CampusAction.FollowMe;
        int[] perceived = _aggregatePerceivedSeats.GetValueOrDefault(speaker, []);

        return new CampusGreetingContext(activity.RoomId ?? NoRoutineRoom, occupants, perceived, wasFollowing, activity.Startled, activity.ObservationPoseActive, activity.IdlePosePhase);
    }

    internal CampusGreetingContext BeginManualGreetingContact(int partner)
    {
        ProduceGreetingStartled(partner);
        CampusGreetingContext greetingContext = CaptureGreetingContext(partner);
        Routine? routine = _routines.GetValueOrDefault(partner);
        CampusAiActivity activity = ReadAiActivity(partner);
        bool retainDeparture = activity.PreserveActivity || (routine is { FollowingPlayer: true } && _doorFollower == partner);

        if (activity.AiState == (int)CampusAiState.ContactPursuit && !retainDeparture)
        {
            _routines.Remove(partner);
            _world.SetMotion(partner, new CampusActorMotion(false));
            routine = null;
        }

        _manualGreetingRoutines[partner] = new ManualGreetingContact(routine, retainDeparture);
        ClearIdleGreetingPose(partner);

        return greetingContext;
    }

    private void ProduceGreetingStartled(int actorSeat)
    {
        int[] perceived = _aggregatePerceivedSeats.GetValueOrDefault(actorSeat, []);

        if (perceived.Length == 0)
            _greetingStartled.Add(actorSeat);
    }

    internal void ConsumeGreetingStartled(int actorSeat)
    {
        _greetingStartled.Remove(actorSeat);
    }

    internal void CompleteManualGreeting(int actorSeat)
    {
        if (!_manualGreetingRoutines.Remove(actorSeat, out ManualGreetingContact? contact))
            return;

        Routine? currentRoutine = _routines.GetValueOrDefault(actorSeat);

        if (currentRoutine != contact.Routine || contact.RetainDeparture || IsEncounterParticipant(actorSeat))
            return;

        ClearIdleGreetingPose(actorSeat);

        if (currentRoutine is not null)
        {
            FinishRoutine(currentRoutine, true);
        }
        else
        {
            _world.SetMotion(actorSeat, new CampusActorMotion(false));
            _ready[actorSeat] = Clock + IdleDelay(actorSeat, suppressTurn: true);
        }
    }

    private void TryEveningAcknowledgement(int actorSeat, int room)
    {
        if (_period != CampusPeriod.Evening || !_routines.TryGetValue(actorSeat, out Routine? routine) || routine.Plan is not { Action: (int)CampusAction.None, TargetSeat: null, Room: (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome } || routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Departing) || !_aggregatePerceivedSeats.TryGetValue(actorSeat, out int[]? perceived) || !perceived.Contains(_class.PlayerSeat))
            return;

        CampusAiActivity activity = ReadControllerActivity(actorSeat);
        // The final station exit is still part of the home-bound travel.
        bool travellingHome = activity.AiState == (int)CampusAiState.RoomTravel || (routine.Stage == RoutineStage.Departing && room == (int)CampusRoom.Station && activity.AiState == (int)CampusAiState.Unknown);

        if (activity.ActionId == (int)CampusAction.None && travellingHome && _social.TryRecordEveningAcknowledgement(actorSeat, _class.PlayerSeat))
            PlayPublicVoiceCue(actorSeat, room, CampusLowTalk.PublicVoiceCue.EveningAcknowledgement);
    }

    private sealed record ManualGreetingContact(Routine? Routine, bool RetainDeparture);
}