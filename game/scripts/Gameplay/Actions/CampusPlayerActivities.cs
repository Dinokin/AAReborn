using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed record SpecialDoorTrip(int Destination, int Follower, CampusSocialOutcome Outcome);

internal sealed record StationDeparture(int ActionId, int Initiator, IReadOnlyList<int> Participants)
{
    internal bool EndsDay => ActionId == (int)CampusAction.GoHome;

    internal int Partner(int player) => Initiator == player ? Participants[0] : Initiator;
}

internal readonly record struct CampusOutingResult(int Tier, bool Group);

internal readonly record struct CampusActivityResult(int ActionId, int Initiator, IReadOnlyList<int> Participants, bool Success)
{
    internal int? Outcome { get; init; }
}

internal enum CampusActivityContinuation
{
    Finish,
    StopTravel,
    SpecialDoor,
    SkipClass,
    GroupOuting,
    Departure,
    WalkToExit
}

internal sealed record CampusPlayerActivitiesCheckpoint(StationDeparture? Departure, int? PromisedDateOutcome)
{
    internal CampusSocialOutcome? HomeActivity { get; init; }
    internal CampusSocialOutcome? SkipClass { get; init; }
    internal CampusEncounterRequest? HomeEncounter { get; init; }
}

internal sealed partial class CampusPlayerActivities(CampusSocialState social)
{
    private const int FirstSpecialDoorRoom = 45;
    private const int LastSpecialDoorRoom = 52;

    internal const double EffortChoiceTimeoutSeconds = 10;
    private Action<int>? _effort;
    private double _effortElapsed;
    private CampusSocialOutcome? _homeActivity;
    private CampusEncounterRequest? _homeEncounter;
    private CampusSocialOutcome? _skipClass;

    internal StationDeparture? Departure { get; private set; }

    internal StationDeparture? Outing { get; private set; }

    internal int? PromisedDateOutcome { get; private set; }

    internal CampusGroupInvitation? IncomingGroup { get; private set; }

    internal CampusSocialOutcome SkipClassActivity => _skipClass!;

    internal static bool IsSpecialDoor(int destination) => destination is >= FirstSpecialDoorRoom and <= LastSpecialDoorRoom;

    internal static CampusEncounterRequest ArriveAtSpecialDoor(SpecialDoorTrip trip, int player, CampusPeriodClock clock, bool timed)
    {
        clock.ChargeConversation(trip.Outcome, timed);

        return new CampusEncounterRequest((int)CampusAction.SpecialDoorEncounter, player, trip.Follower, trip.Destination, CampusEncounterRoute.Invitation)
        {
            ModuleRoute = trip.Outcome.ModuleRoute
        };
    }

    internal static bool AdvanceAfterOuting(DayOfWeek weekday, CampusPeriod period) => weekday != DayOfWeek.Sunday && period != CampusPeriod.Evening;

    internal void BeginEffortPrompt()
    {
        _effortElapsed = 0;
    }

    internal CampusEffortChoice? TickEffortPrompt(double delta)
    {
        _effortElapsed += delta;

        return _effortElapsed >= EffortChoiceTimeoutSeconds ? CampusEffortChoice.WorkNormally : null;
    }

    internal CampusPlayerActivitiesCheckpoint CaptureCheckpoint() => new(Departure, PromisedDateOutcome)
    {
        HomeActivity = _homeActivity,
        SkipClass = _skipClass,
        HomeEncounter = _homeEncounter
    };

    internal void RestoreCheckpoint(CampusPlayerActivitiesCheckpoint checkpoint)
    {
        Departure = checkpoint.Departure;
        PromisedDateOutcome = checkpoint.PromisedDateOutcome;
        _homeActivity = checkpoint.HomeActivity;
        _skipClass = checkpoint.SkipClass;
        _homeEncounter = checkpoint.HomeEncounter;
    }

    internal void OpenGroupInvitation(CampusGroupTask group)
    {
        IncomingGroup = new CampusGroupInvitation(group);
    }

    internal void CloseGroupInvitation()
    {
        IncomingGroup = null;
    }

    internal bool CanPardonGroupInvitation(int player) => social.HasTrait(player, CampusConversationSession.DeafInterruptionTrait);

    internal void RememberActivity(CampusSocialOutcome outcome)
    {
        switch ((CampusAction)outcome.Action)
        {
            case CampusAction.StudyAtHomeWithEncounter:
            case CampusAction.LewdReward:
                _homeActivity = outcome;

                break;
            case >= CampusAction.SkipClass and <= CampusAction.SkipClassSurpriseEncounter:
                _skipClass = outcome;

                break;
        }
    }

    internal void ClearSkipClass()
    {
        _skipClass = null;
    }

    internal CampusActivityContinuation ContinueActivity(CampusActivityResult result, CampusWorld world, CampusAutonomy autonomy, int player)
    {
        if (result.ActionId == (int)CampusAction.GatherAround)
            world.PlayerTravel.ActivityDestination = null;

        if (!result.Success)
            return result.ActionId == (int)CampusAction.SpecialDoorEncounter || CampusGroupRules.IsOuting(result.ActionId) ? CampusActivityContinuation.StopTravel : CampusActivityContinuation.Finish;

        if (CampusGroupRules.IsOuting(result.ActionId))
            return CampusActivityContinuation.GroupOuting;

        switch ((CampusAction)result.ActionId)
        {
            case CampusAction.SpecialDoorEncounter:
                return CampusActivityContinuation.SpecialDoor;
            case >= CampusAction.SkipClass and <= CampusAction.SkipClassSurpriseEncounter:
                return CampusActivityContinuation.SkipClass;
            case >= CampusAction.GoHome and <= CampusAction.StudyAtHomeWithEncounter or CampusAction.LewdReward:
                if (result.Initiator != player)
                    return CampusActivityContinuation.Departure;

                int exit = autonomy.PairStationExitRoom(result.ActionId, result.Initiator);
                IReadOnlyList<Vector3> path = world.Routes.PathToActivityStationExit(world.PlayerLocation.Pose.Origin, exit, CampusRandom.Draw);

                if (path.Count == 0)
                    return CampusActivityContinuation.Finish;

                foreach (int companion in result.Participants)
                    autonomy.FollowPlayerToStationExit(companion, result.ActionId);

                Departure = new StationDeparture(result.ActionId, result.Initiator, result.Participants);
                world.PlayerTravel.QueueWaypoints(path);

                return CampusActivityContinuation.WalkToExit;
            default:
                return CampusActivityContinuation.Finish;
        }
    }

    internal static CampusEncounterRequest SpecialDoorInvitation(CampusWorld world, int initiator, int player, int currentRoom)
    {
        int stagingRoom = world.Location(initiator)?.Room ?? currentRoom;
        var privateRoom = (int)CampusSpecialDoorRules.PrivateRoom((CampusRoom)stagingRoom);

        return new CampusEncounterRequest((int)CampusAction.SpecialDoorEncounter, initiator, player, privateRoom, CampusEncounterRoute.Invitation);
    }

    internal StationDeparture? TakeDeparture()
    {
        StationDeparture? departure = Departure;
        Departure = null;

        return departure;
    }

    internal StationDeparture? CancelOutingDeparture(int initiator) => Departure is { } departure && departure.Initiator == initiator && CampusGroupRules.IsOuting(departure.ActionId) ? TakeDeparture() : null;

    internal void RequestEffort(Action<int> resolve)
    {
        _effort = resolve;
    }

    internal void CancelEffort()
    {
        _effort = null;
    }

    internal void ChooseEffort(int choice)
    {
        Action<int>? resolve = _effort;
        _effort = null;
        resolve?.Invoke(choice);
    }
}