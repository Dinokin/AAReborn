using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed record SpecialDoorTrip(int Destination, int Follower, CampusSocialOutcome Outcome);
internal sealed record StationDeparture(int ActionId, int Initiator, IReadOnlyList<int> Participants);
internal readonly record struct CampusOutingResult(int Tier, bool Group);

internal sealed record CampusPlayerActivitiesCheckpoint(StationDeparture? Departure, int? PromisedDateOutcome)
{
    internal CampusSocialOutcome? HomeActivity { get; init; }
    internal CampusSocialOutcome? SkipClass { get; init; }
    internal CampusEncounterRequest? HomeEncounter { get; init; }
}

internal sealed class CampusPlayerActivities(CampusSocialState social)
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

    internal CampusSocialOutcome TakeHomeActivity()
    {
        CampusSocialOutcome outcome = _homeActivity!;
        _homeActivity = null;

        return outcome;
    }

    internal void ClearSkipClass()
    {
        _skipClass = null;
    }

    internal void QueueDeparture(StationDeparture departure)
    {
        Departure = departure;
    }

    internal StationDeparture? TakeDeparture()
    {
        StationDeparture? departure = Departure;
        Departure = null;

        return departure;
    }

    internal StationDeparture? CancelOutingDeparture(int initiator) => Departure is { } departure && departure.Initiator == initiator && CampusGroupRules.IsOuting(departure.ActionId) ? TakeDeparture() : null;

    internal void BeginOuting(StationDeparture outing)
    {
        Outing = outing;
    }

    internal void EndOuting()
    {
        Outing = null;
    }

    internal CampusOutingResult? ResolveOuting(StationDeparture outing, ClassData details, CampusPeriod period)
    {
        bool group = outing.ActionId >= (int)CampusAction.GroupHaveFun;
        int? tier = group ? social.CompletePlayerGroupOuting(outing.ActionId, outing.Initiator, outing.Participants, details, period) : social.CompletePlayerOuting(outing.ActionId, outing.Initiator, outing.Participants[0], details, period);

        return tier.HasValue ? new CampusOutingResult(tier.Value, group) : null;
    }

    internal bool ResolvePromisedDate(StationDeparture outing, CampusAutonomy autonomy)
    {
        if (social.CompletePromisedDate(outing.Initiator, outing.Participants[0]) is not { } outcome)
        {
            EndOuting();

            return false;
        }

        PromisedDateOutcome = outcome;
        autonomy.SetPromisedDateOutcome(outcome);

        return true;
    }

    internal void ResetPromisedDateOutcome()
    {
        PromisedDateOutcome = null;
    }

    internal void FinishPromisedDate(CampusAutonomy autonomy, int companion, int outcome)
    {
        autonomy.ResumePromisedDateReturn(companion, outcome);
        EndOuting();
        PromisedDateOutcome = null;
    }

    internal int? ResolveHomeStudy(StationDeparture outing, int choice) => social.ApplyPairedActivity((int)CampusAction.StudyAtHome, outing.Initiator, outing.Participants[0], CampusRandom.Draw, choice);

    internal void RememberHomeEncounter(CampusEncounterRequest request)
    {
        _homeEncounter = request.EncounterRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome ? request : null;
    }

    internal StationDeparture? TakeHomeEncounterReturn()
    {
        if (_homeEncounter is not { } request)
            return null;

        _homeEncounter = null;

        return new StationDeparture(request.ActionId, request.InitiatorSeat, [request.RecipientSeat]);
    }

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