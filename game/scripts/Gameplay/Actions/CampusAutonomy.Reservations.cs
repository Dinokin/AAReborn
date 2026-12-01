using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed record CampusConversationReservation(int Partner, int Action, int? OtherSeat, IEnumerable<int> Participants)
{
    internal CampusManualIntervention? Intervention
    {
        get; init;
    }
}

internal sealed record CampusManualReservations
{
    internal CampusConversationReservation? Conversation
    {
        get; init;
    }
    internal CampusGroupTask? IncomingGroup
    {
        get; init;
    }
    internal CampusManualFight? Fight
    {
        get; init;
    }
    internal int? GesturePartner
    {
        get; init;
    }
    internal StationDeparture? Outing
    {
        get; init;
    }
    internal bool ShowFightFall
    {
        get; init;
    }
    internal bool PlayerBusy
    {
        get; init;
    }
    internal bool Dismissing
    {
        get; init;
    }
}

internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _manualInteractionSeats = [];

    internal void SetManualInteractionSeats(IEnumerable<int> seats)
    {
        _manualInteractionSeats.Clear();
        _manualInteractionSeats.UnionWith(seats.Where(_class.Roster.ContainsKey));
    }

    internal HashSet<int> UpdateManualReservations(CampusManualReservations reservations)
    {
        int player = _class.PlayerSeat;
        if (reservations.Fight is { } manualFight)
        {
            var fight = manualFight.Outcome;
            var initiatorGesture = FightStance(_social.FightStyle(fight.InitiatorSeat));
            var recipientGesture = FightStance(_social.FightStyle(fight.RecipientSeat));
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

        var seats = ManualInteractionSeats(reservations, player).ToHashSet();
        SetManualInteractionSeats(seats);

        return seats;
    }

    private IEnumerable<int> ManualInteractionSeats(CampusManualReservations reservations, int player)
    {
        if (reservations.Conversation is { } conversation)
        {
            yield return player;
            foreach (int seat in conversation.Participants)
                yield return seat;
        }

        if (reservations.IncomingGroup is { } group)
        {
            yield return player;
            yield return group.Initiator;
            foreach (int seat in group.Participants)
                yield return seat;
        }

        if (reservations.Fight is { InProgress: true } fight)
        {
            yield return fight.Outcome.InitiatorSeat;
            yield return fight.Outcome.RecipientSeat;
        }

        if (reservations.GesturePartner is { } partner)
        {
            yield return player;
            yield return partner;
        }

        if (reservations.Outing is { } outing)
        {
            yield return outing.Initiator;
            foreach (int seat in outing.Participants)
                yield return seat;
        }

        if (reservations.PlayerBusy && !ManualPlayerFollowingActivity || reservations.Dismissing)
            yield return player;
    }

    private bool IsApproachingManualIntervention(Routine routine)
    {
        return routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction &&
            routine.Stage != RoutineStage.PlayerPrompt && routine.Plan.TargetSeat is { } selected && routine.Plan.AboutSeat is { } aboutSeat &&
            (IsManualPlayer(selected) || IsManualPlayer(aboutSeat));
    }

    private bool IsManualRoutineHeld(Routine routine)
    {
        if (_manualInteractionSeats.Contains(routine.Seat))
            return true;

        if (IsApproachingManualIntervention(routine) || IsOrdinaryLink(routine))
            return false;

        if (routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } aboutSeat && _manualInteractionSeats.Contains(aboutSeat))
            return true;

        if (routine.ObservingFight || routine.Plan.TargetSeat is not { } targetSeat || !_manualInteractionSeats.Contains(targetSeat))
            return false;

        if (routine.FollowingPlayer && _doorFollower == routine.Seat || routine.FollowsActivityLeader && targetSeat == _class.PlayerSeat)
            return false;

        // 55BF20 advances the pursuer using its own controller. 5745E0 checks the target at contact.
        return routine.Stage is not (RoutineStage.PendingRoute or RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach) ||
            !UsesPublicContactPursuit(routine) || IsEncounterGroupApproach(routine);
    }
}
