using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal CampusAutonomy? ActiveAutonomy { get; set; }

    internal Func<int, CampusAiActivity>? AiActivitySource { get; set; }
    internal bool HasNpcRoomReservation(int ownerSeat, int room) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasNpcRoomReservation(room);

    internal CampusAiActivity AiActivity(int actorSeat) => AiActivitySource?.Invoke(actorSeat) ?? CampusAiActivity.Initial;

    // 51A500(room,1) checks the NPC reservation vectors at status1AC and1CC.
    internal bool HasRoomReservation(int ownerSeat, int room) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasRoomReservation(room);

    internal ulong ReservedRooms(int ownerSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) ? actor.Status.ReservedRooms() : 0;

    internal void CollectPendingMeetings(int ownerSeat, Span<uint> seatsByRoom)
    {
        if (_actors.TryGetValue(ownerSeat, out Actor? actor))
            actor.Status.CollectPendingMeetings(seatsByRoom);
    }

    internal bool HasAnyRoomReservation(int ownerSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasAnyRoomReservation;

    internal bool HasOutgoingRoomReservation(int ownerSeat, int? room = null) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasOutgoingRoomReservation(room);

    internal bool HasTrainingRecommendation(int ownerSeat, int assessmentKind) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasTrainingRecommendation(assessmentKind);

    internal IEnumerable<int> OutgoingRoomReservationSeats(int ownerSeat, int room) => _actors.TryGetValue(ownerSeat, out Actor? actor) ? actor.Status.OutgoingRoomReservationSeats(room) : [];

    internal int PeriodConversationAcceptances(int ownerSeat, int action, bool sent) => ConversationAcceptances(_recent, ownerSeat, action, sent);

    // 5852F0/5872A0 inspect status84/94, retained across periods and cleared by 519FD0.
    internal int DailyConversationAcceptances(int ownerSeat, int action, bool sent) => ConversationAcceptances(_daily, ownerSeat, action, sent);

    private static int ConversationAcceptances(Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> history, int ownerSeat, int action, bool sent)
    {
        long acceptanceCount = 0;

        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in history)
        {
            if (entry.Key.Action == action && (sent ? entry.Key.Initiator == ownerSeat : entry.Key.Recipient == ownerSeat))
                acceptanceCount = checked(acceptanceCount + entry.Value.Acceptances);
        }

        return (int)Math.Min(int.MaxValue, acceptanceCount);
    }

    // 5858A0 sums responses in status70; these are transient sent actions, cleared each period.
    internal int PeriodSentAttempts(int ownerSeat)
    {
        long attemptCount = 0;

        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _recent)
        {
            if (entry.Key.Initiator == ownerSeat)
                attemptCount = checked(attemptCount + entry.Value.Total);
        }

        return (int)Math.Min(int.MaxValue, attemptCount);
    }

    internal int PeriodSentRefusals(int ownerSeat)
    {
        long refusalCount = 0;

        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _recent)
        {
            if (entry.Key.Initiator == ownerSeat)
                refusalCount = checked(refusalCount + entry.Value.Refusals);
        }

        return (int)Math.Min(int.MaxValue, refusalCount);
    }
}

internal sealed partial class CampusSocialStatus
{
    internal bool HasAnyRoomReservation
    {
        get { return _roomRequests[1].Any(request => request.FulfillmentState == 0) || _roomRequests[3].Any(request => request.FulfillmentState == 0); }
    }

    // 586FF0 inspects saved status190 records: word4 is recommendation kind, low byte8 is active/completed.
    internal bool HasTrainingRecommendation(int assessmentKind)
    {
        return _agreements[1].Any(record => record.AssessmentKind == assessmentKind && (record.EarnedFlag & 0xff) == 0);
    }

    internal bool HasOutgoingRoomReservation(int? room)
    {
        return _roomRequests[1].Any(request => request.FulfillmentState == 0 && (!room.HasValue || request.MeetingRoom == room));
    }

    internal IEnumerable<int> OutgoingRoomReservationSeats(int room)
    {
        return _roomRequests[1].Where(request => request.FulfillmentState == 0 && request.MeetingRoom == room).Select(request => request.CounterpartSeat).Distinct();
    }

    internal void CollectPendingMeetings(Span<uint> seatsByRoom)
    {
        Collect(RoomRequestVector.ActiveSent, seatsByRoom);
        Collect(RoomRequestVector.ActiveReceived, seatsByRoom);

        void Collect(RoomRequestVector vector, Span<uint> rooms)
        {
            foreach (RoomRequest request in _roomRequests[(int)vector])
            {
                if (request.FulfillmentState == 0 && (uint)request.MeetingRoom < rooms.Length && (uint)request.CounterpartSeat < ClassData.SeatCount)
                    rooms[request.MeetingRoom] |= 1u << request.CounterpartSeat;
            }
        }
    }

    internal ulong ReservedRooms()
    {
        return Mask(RoomRequestVector.ActiveSent) | Mask(RoomRequestVector.ActiveReceived);

        ulong Mask(RoomRequestVector vector)
        {
            ulong rooms = 0;

            foreach (RoomRequest request in _roomRequests[(int)vector])
            {
                if (request.FulfillmentState == 0 && (uint)request.MeetingRoom < sizeof(ulong) * 8)
                    rooms |= 1UL << request.MeetingRoom;
            }

            return rooms;
        }
    }

    internal bool HasRoomReservation(int room)
    {
        return _roomRequests[1].Any(request => request.FulfillmentState == 0 && request.MeetingRoom == room) || _roomRequests[3].Any(request => request.FulfillmentState == 0 && request.MeetingRoom == room);
    }
}