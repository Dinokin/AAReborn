namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    // 51A500(room,1) checks the NPC reservation vectors at status1AC and1CC.
    internal bool HasRoomReservation(int ownerSeat, int room)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.HasRoomReservation(room);
    }

    internal bool HasAnyRoomReservation(int ownerSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.HasAnyRoomReservation;
    }

    internal bool HasOutgoingRoomReservation(int ownerSeat, int? room = null)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.HasOutgoingRoomReservation(room);
    }

    internal bool HasTrainingRecommendation(int ownerSeat, int assessmentKind)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.HasTrainingRecommendation(assessmentKind);
    }

    internal IEnumerable<int> OutgoingRoomReservationSeats(int ownerSeat, int room)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) ? actor.Status.OutgoingRoomReservationSeats(room) : [];
    }

    internal int PeriodConversationAcceptances(int ownerSeat, int action, bool sent)
    {
        long acceptanceCount = _recent.Where(
            entry => entry.Key.Action == action &&
                (sent ? entry.Key.Initiator == ownerSeat : entry.Key.Recipient == ownerSeat))
            .Sum(
                entry => (long)entry.Value.Acceptances);

        return (int)Math.Min(int.MaxValue, acceptanceCount);
    }

    // 5852F0/5872A0 inspect status84/94, retained across periods and cleared by 519FD0.
    internal int DailyConversationAcceptances(int ownerSeat, int action, bool sent)
    {
        long acceptanceCount = _daily.Where(
            entry => entry.Key.Action == action &&
                (sent ? entry.Key.Initiator == ownerSeat : entry.Key.Recipient == ownerSeat))
            .Sum(
                entry => (long)entry.Value.Acceptances);

        return (int)Math.Min(int.MaxValue, acceptanceCount);
    }

    // 5858A0 sums responses in status70; these are transient sent actions, cleared each period.
    internal int PeriodSentAttempts(int ownerSeat)
    {
        long attemptCount = _recent.Where(
            entry => entry.Key.Initiator == ownerSeat).Sum(
                entry => (long)entry.Value.Total);

        return (int)Math.Min(int.MaxValue, attemptCount);
    }

    internal int PeriodSentRefusals(int ownerSeat)
    {
        long refusalCount = _recent.Where(
            entry => entry.Key.Initiator == ownerSeat).Sum(
                entry => (long)entry.Value.Refusals);

        return (int)Math.Min(int.MaxValue, refusalCount);
    }
}

internal sealed partial class CampusSocialStatus
{
    // 586FF0 inspects saved status190 records: word4 is recommendation kind, low byte8 is active/completed.
    internal bool HasTrainingRecommendation(int assessmentKind)
    {
        return _agreements[1].Any(
            record => record.AssessmentKind == assessmentKind && (record.EarnedFlag & 0xff) == 0);
    }

    internal bool HasAnyRoomReservation
    {
        get
        {
            return _roomRequests[1].Any(
                request => request.FulfillmentState == 0) ||
        _roomRequests[3].Any(
            request => request.FulfillmentState == 0);
        }
    }

    internal bool HasOutgoingRoomReservation(int? room)
    {
        return _roomRequests[1].Any(
            request => request.FulfillmentState == 0 && (!room.HasValue || request.MeetingRoom == room));
    }

    internal IEnumerable<int> OutgoingRoomReservationSeats(int room)
    {
        return _roomRequests[1].Where(
            request => request.FulfillmentState == 0 && request.MeetingRoom == room)
                .Select(
                    request => request.CounterpartSeat)
            .Distinct();
    }

    internal bool HasRoomReservation(int room)
    {
        return _roomRequests[1].Any(
            request => request.FulfillmentState == 0 && request.MeetingRoom == room) ||
            _roomRequests[3].Any(
                request => request.FulfillmentState == 0 && request.MeetingRoom == room);
    }
}
