using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Activities;

internal sealed record StationDeparture(int ActionId, int Initiator, IReadOnlyList<int> Participants)
{
    internal bool EndsDay => ActionId == (int)CampusAction.GoHome;

    internal int Partner(int player) => Initiator == player ? Participants[0] : Initiator;
}

internal readonly record struct CampusOutingResult(int Tier, bool Group);

internal enum CampusOutingStep
{
    Cancel,
    DateResult,
    DateReturn,
    HomeReturn,
    HomeConversation,
    Study,
    Karaoke,
    KaraokeOutro,
    KaraokeReturn,
    Result,
    Finish
}

internal readonly record struct CampusHomeVisit(int Partner, int Room, CampusSocialOutcome Outcome);
internal readonly record struct CampusDateReturn(int Partner, int Outcome, int Initiator, NpcPlan Greeting);

internal sealed partial class CampusPlayerActivities
{
    private CampusSocialOutcome? _homeActivity;
    private CampusEncounterRequest? _homeEncounter;

    private OutingPhase _outingPhase;

    internal StationDeparture? Departure { get; private set; }
    internal StationDeparture? Outing { get; private set; }
    internal int? PromisedDateOutcome { get; private set; }

    internal static bool AdvanceAfterOuting(DayOfWeek weekday, CampusPeriod period) => weekday != DayOfWeek.Sunday && period != CampusPeriod.Evening;

    internal StationDeparture? TakeDeparture()
    {
        StationDeparture? departure = Departure;
        Departure = null;

        return departure;
    }

    internal StationDeparture? CancelOutingDeparture(int initiator) => Departure is { } departure && departure.Initiator == initiator && CampusGroupRules.IsOuting(departure.ActionId) ? TakeDeparture() : null;

    internal StationDeparture PromisedDateDeparture(int companion, int initiator, int player, CampusAutonomy autonomy)
    {
        int recipient = initiator == player ? companion : player;
        PromisedDateOutcome = null;
        autonomy.BeginPromisedDateDeparture(companion);

        return new StationDeparture((int)CampusAction.PromisedDate, initiator, [recipient]);
    }

    internal CampusDateReturn DateReturn(StationDeparture outing, int player)
    {
        var greeting = new NpcPlan((int)CampusAction.PromisedDate, player, (int)CampusRoom.Station);

        return new CampusDateReturn(outing.Partner(player), PromisedDateOutcome!.Value, outing.Initiator, greeting);
    }

    internal CampusHomeVisit TakeHomeVisit(StationDeparture outing, ClassData details)
    {
        int room = (int)CampusRoom.MaleHome + details.Roster[outing.Initiator].Gender;
        CampusSocialOutcome outcome = _homeActivity!;
        _homeActivity = null;

        return new CampusHomeVisit(outing.Partner(details.PlayerSeat), room, outcome);
    }

    internal CampusOutingStep AdvanceOuting(int room, CampusAutonomy autonomy)
    {
        StationDeparture outing = Outing!;

        if (outing.ActionId == (int)CampusAction.PromisedDate)
        {
            if (_outingPhase != OutingPhase.Departing)
                return CampusOutingStep.DateReturn;

            if (!ResolvePromisedDate(outing, autonomy))
                return CampusOutingStep.Cancel;

            _outingPhase = OutingPhase.Result;

            return CampusOutingStep.DateResult;
        }

        if (_outingPhase == OutingPhase.Returning && room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
        {
            EndOuting();

            return CampusOutingStep.HomeReturn;
        }

        switch ((CampusAction)outing.ActionId)
        {
            case CampusAction.StudyAtHomeWithEncounter or CampusAction.LewdReward:
                EndOuting();

                return CampusOutingStep.HomeConversation;
            case CampusAction.StudyAtHome:
                EndOuting();

                return CampusOutingStep.Study;
            case CampusAction.GoToKaraoke or CampusAction.GroupGoToKaraoke when _outingPhase == OutingPhase.Departing:
                return CampusOutingStep.Karaoke;
        }

        switch (_outingPhase)
        {
            case OutingPhase.Karaoke:
                _outingPhase = OutingPhase.Returning;

                return CampusOutingStep.KaraokeOutro;
            case OutingPhase.Returning:
                return CampusOutingStep.KaraokeReturn;
            case OutingPhase.Departing:
                return CampusOutingStep.Result;
            case OutingPhase.Result:
                EndOuting();

                return CampusOutingStep.Finish;
            default:
                throw new InvalidOperationException();
        }
    }

    internal void StartKaraoke()
    {
        _outingPhase = OutingPhase.Karaoke;
    }

    internal void BeginOuting(StationDeparture outing, bool returning = false)
    {
        Outing = outing;
        _outingPhase = returning ? OutingPhase.Returning : OutingPhase.Departing;
    }

    private void EndOuting()
    {
        Outing = null;
    }

    internal CampusOutingResult? ResolveOuting(StationDeparture outing, ClassData details, CampusPeriod period)
    {
        _outingPhase = OutingPhase.Result;
        bool group = outing.ActionId >= (int)CampusAction.GroupHaveFun;
        int? tier = group ? social.CompletePlayerGroupOuting(outing.ActionId, outing.Initiator, outing.Participants, details, period) : social.CompletePlayerOuting(outing.ActionId, outing.Initiator, outing.Participants[0], details, period);

        return tier.HasValue ? new CampusOutingResult(tier.Value, group) : null;
    }

    private bool ResolvePromisedDate(StationDeparture outing, CampusAutonomy autonomy)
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

    private enum OutingPhase
    {
        Departing = 0,
        Karaoke = 1,
        Returning = 2,
        Result = 3
    }
}