internal sealed partial class CampusSocialState
{
    // 51A500(room,1) checks the NPC reservation vectors at status1AC and1CC.
    internal bool HasRoomReservation(int owner, int room) =>
        _actors.TryGetValue(owner, out var actor) && actor.Status.HasRoomReservation(room);
    internal bool HasAnyRoomReservation(int owner) =>
        _actors.TryGetValue(owner, out var actor) && actor.Status.HasAnyRoomReservation;
    internal bool HasOutgoingRoomReservation(int owner, int? room = null) =>
        _actors.TryGetValue(owner, out var actor) && actor.Status.HasOutgoingRoomReservation(room);
    internal bool HasTrainingRecommendation(int owner, int kind) =>
        _actors.TryGetValue(owner, out var actor) && actor.Status.HasTrainingRecommendation(kind);
    internal IEnumerable<int> OutgoingRoomReservationSeats(int owner, int room) =>
        _actors.TryGetValue(owner, out var actor) ? actor.Status.OutgoingRoomReservationSeats(room) : [];

    internal int PeriodConversationAcceptances(int owner, int action, bool sent) =>
        (int)Math.Min(int.MaxValue, _recent.Where(entry => entry.Key.Action == action &&
                (sent ? entry.Key.Initiator == owner : entry.Key.Recipient == owner))
            .Sum(entry => (long)entry.Value.Acceptances));

    // 5852F0/5872A0 inspect status84/94, retained across periods and cleared by 519FD0.
    internal int DailyConversationAcceptances(int owner, int action, bool sent) =>
        (int)Math.Min(int.MaxValue, _daily.Where(entry => entry.Key.Action == action &&
                (sent ? entry.Key.Initiator == owner : entry.Key.Recipient == owner))
            .Sum(entry => (long)entry.Value.Acceptances));

    // 5858A0 sums responses in status70; these are transient sent actions, cleared each period.
    internal int PeriodSentAttempts(int owner) => (int)Math.Min(int.MaxValue,
        _recent.Where(entry => entry.Key.Initiator == owner).Sum(entry => (long)entry.Value.Total));
    internal int PeriodSentRefusals(int owner) => (int)Math.Min(int.MaxValue,
        _recent.Where(entry => entry.Key.Initiator == owner).Sum(entry => (long)entry.Value.Refusals));
}

internal sealed partial class CampusSocialStatus
{
    // 586FF0 inspects saved status190 records: word4 is recommendation kind, low byte8 is active/completed.
    internal bool HasTrainingRecommendation(int kind) =>
        _agreements[1].Any(record => record.State == kind && (record.Flag & 0xff) == 0);
    internal bool HasAnyRoomReservation => _roomRequests[1].Any(request => request.State == 0) ||
        _roomRequests[3].Any(request => request.State == 0);
    internal bool HasOutgoingRoomReservation(int? room) =>
        _roomRequests[1].Any(request => request.State == 0 && (!room.HasValue || request.Room == room));
    internal IEnumerable<int> OutgoingRoomReservationSeats(int room) =>
        _roomRequests[1].Where(request => request.State == 0 && request.Room == room)
            .Select(request => request.Seat).Distinct();
    internal bool HasRoomReservation(int room) =>
        _roomRequests[1].Any(request => request.State == 0 && request.Room == room) ||
        _roomRequests[3].Any(request => request.State == 0 && request.Room == room);
}
