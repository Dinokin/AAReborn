using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Actions.Reactions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal readonly record struct CampusConversationReservation(int Partner, int Action, int? OtherSeat, int? AdditionalParticipant)
{
    internal CampusManualIntervention? Intervention { get; init; }

    internal bool Includes(int seat) => Partner == seat || AdditionalParticipant == seat;
}

internal readonly record struct CampusManualReservations
{
    internal CampusConversationReservation? Conversation { get; init; }

    internal CampusGroupTask? IncomingGroup { get; init; }

    internal CampusManualFight? Fight { get; init; }

    internal int? GesturePartner { get; init; }

    internal StationDeparture? Outing { get; init; }

    internal bool ShowFightFall { get; init; }

    internal bool PlayerBusy { get; init; }

    internal bool Dismissing { get; init; }
}

internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _manualInteractionSeats = [];
    private readonly HashSet<int> _reservedActors = [];

    internal HashSet<int> UpdateManualReservations(in CampusManualReservations reservations)
    {
        int player = _class.PlayerSeat;

        if (reservations.Fight is { } manualFight)
        {
            CampusSocialOutcome fight = manualFight.Outcome;
            CampusGesture initiatorGesture = FightStance(_social.FightStyle(fight.InitiatorSeat));
            CampusGesture recipientGesture = FightStance(_social.FightStyle(fight.RecipientSeat));

            if (reservations.ShowFightFall && manualFight.PartnerWon is { } partnerWon)
            {
                int loser = partnerWon ? player : manualFight.Partner;

                if (loser == fight.InitiatorSeat)
                    initiatorGesture = CampusGesture.FightFall;
                else
                    recipientGesture = CampusGesture.FightFall;
            }

            SetManualFightContext(fight.InitiatorSeat, fight.RecipientSeat, (int)initiatorGesture, (int)recipientGesture);
        }
        else if (reservations.Conversation is { Intervention: { } intervention })
        {
            SetManualInterventionContext(intervention);
        }
        else if (reservations.Conversation is { } conversation)
        {
            SetManualConversationContext(player, conversation.Partner, conversation.Action, conversation.OtherSeat);
        }
        else if (reservations.Dismissing)
        {
            SetManualDismissalContext(player);
        }
        else
        {
            ClearManualAiContext();
        }

        _reservedActors.Clear();

        if (reservations.Conversation is { } talk)
        {
            _reservedActors.Add(player);
            _reservedActors.Add(talk.Partner);

            if (talk.AdditionalParticipant is { } participant)
                _reservedActors.Add(participant);
        }

        if (reservations.IncomingGroup is { } group)
        {
            _reservedActors.Add(player);
            _reservedActors.Add(group.Initiator);

            foreach (int seat in group.Participants)
                _reservedActors.Add(seat);
        }

        if (reservations.Fight is { InProgress: true } activeFight)
        {
            _reservedActors.Add(activeFight.Outcome.InitiatorSeat);
            _reservedActors.Add(activeFight.Outcome.RecipientSeat);
        }

        if (reservations.GesturePartner is { } partner)
        {
            _reservedActors.Add(player);
            _reservedActors.Add(partner);
        }

        if (reservations.Outing is { } outing)
        {
            _reservedActors.Add(outing.Initiator);

            foreach (int seat in outing.Participants)
                _reservedActors.Add(seat);
        }

        if ((reservations.PlayerBusy && !ManualPlayerFollowingActivity) || reservations.Dismissing)
            _reservedActors.Add(player);

        _manualInteractionSeats.Clear();

        foreach (int seat in _reservedActors)
        {
            if (_class.Roster.ContainsKey(seat))
                _manualInteractionSeats.Add(seat);
        }

        return _reservedActors;
    }

    private bool IsApproachingManualIntervention(Routine routine) => routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Stage != RoutineStage.PlayerPrompt && routine.Plan.TargetSeat is { } selected && routine.Plan.AboutSeat is { } aboutSeat && (IsManualPlayer(selected) || IsManualPlayer(aboutSeat));

    private bool IsManualRoutineHeld(Routine routine)
    {
        if (_manualInteractionSeats.Contains(routine.Seat))
            return true;

        if (IsApproachingManualIntervention(routine) || IsOrdinaryLink(routine))
            return false;

        if (routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat is { } aboutSeat && _manualInteractionSeats.Contains(aboutSeat))
            return true;

        if (routine.ObservingFight || routine.Plan.TargetSeat is not { } targetSeat || !_manualInteractionSeats.Contains(targetSeat))
            return false;

        if ((routine.FollowingPlayer && _doorFollower == routine.Seat) || (routine.FollowsActivityLeader && targetSeat == _class.PlayerSeat))
            return false;

        // 55BF20 advances the pursuer using its own controller. 5745E0 checks the target at contact.
        return routine.Stage is not (RoutineStage.PendingRoute or RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach) || !UsesPublicContactPursuit(routine) || IsEncounterGroupApproach(routine);
    }

    private void FillReservedSeats(HashSet<int> busy)
    {
        busy.Clear();

        busy.UnionWith(_manualInteractionSeats);
        busy.UnionWith(_encounterParticipants);

        foreach (int seat in _class.Roster.Keys)
        {
            if (_social.ActorAt(seat)?.NpcStatusOverride is { } status && status != CampusAiState.Idle)
                busy.Add(seat);
        }

        foreach (Routine routine in _routines.Values)
        {
            busy.Add(routine.Seat);

            if (routine is { FollowingPlayer: false, ObservingFight: false } && !IsOrdinaryLink(routine) && routine.Plan.TargetSeat is { } targetSeat)
                busy.Add(targetSeat);

            if (routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat is { } thirdSeat)
                busy.Add(thirdSeat);
        }

        foreach (Gathering gathering in _gatherings)
        {
            if (gathering.Includes(_class.PlayerSeat))
            {
                busy.Add(_class.PlayerSeat);

                break;
            }
        }
    }

    private void InterruptForPlayer(int interruptedSeat)
    {
        foreach (Routine routine in _routines.Values.ToArray())
        {
            if (routine.Seat == interruptedSeat || (!IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == interruptedSeat || (routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter && routine.Plan.AboutSeat == interruptedSeat))))
                Finish(routine);
        }
    }

    internal void RetireManualConversation(int partner)
    {
        _manualGreetingRoutines.Remove(partner, out ManualGreetingContact? greeting);

        if (_routines.TryGetValue(partner, out Routine? routine) && (routine.Stage == RoutineStage.PlayerPrompt || (greeting is { RetainDeparture: false } && greeting.Routine == routine)))
        {
            RestoreNpcTouch(routine);
            ForgetPublicAffection(routine);
            _routines.Remove(partner);
        }
    }

    internal void CloseConversationInterruption(CampusEncounterRequest? encounter, CampusEncounterInterruptionResult? result, int partner, int? secondParticipant)
    {
        if (encounter is not null && result is null)
            CancelPlayerEncounterInterruption(encounter);

        if (secondParticipant is { } seat)
            CompleteInterruption(partner, seat);
    }

    internal void ReleaseConversationReservation(int partner, CampusSocialOutcome? outcome)
    {
        if (outcome is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Accepted } && outcome.RecipientSeat == _class.PlayerSeat)
            RetireManualConversation(partner);
        else
            ReleasePlayerPrompt(partner);
    }
}