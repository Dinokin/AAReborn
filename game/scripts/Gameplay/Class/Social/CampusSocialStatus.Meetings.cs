using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialStatus
{
    private readonly List<RoomRequest>[] _roomRequests =
    [
        new(),
        new(),
        new(),
        new()
    ];

    internal bool HasMeetings => _roomRequests[(int)RoomRequestVector.FutureSent].Count != 0 || _roomRequests[(int)RoomRequestVector.FutureReceived].Count != 0;

    internal IEnumerable<int> OtherInvitations(int excludingSeat)
    {
        foreach (RoomRequest request in _roomRequests[(int)RoomRequestVector.ActiveSent].Concat(_roomRequests[(int)RoomRequestVector.ActiveReceived]))
        {
            if (request.FulfillmentState == 0 && request.CounterpartSeat != excludingSeat)
                yield return request.CounterpartSeat;
        }
    }

    internal bool HasNpcRoomReservation(int room)
    {
        return _roomRequests[(int)RoomRequestVector.ActiveSent].Any(request => request.FulfillmentState == 0 && request.MeetingRoom == room);
    }

    internal void RecordMeeting(int seat, int room, bool sent, int actionGroupIndex = 0, int savedAction = -1, int aboutSeat = -1)
    {
        //51AAC0/51A2A0 update an existing counterpart without reviving its state.
        List<RoomRequest> requests = _roomRequests[sent ? (int)RoomRequestVector.FutureSent : (int)RoomRequestVector.FutureReceived];
        int index = requests.FindIndex(request => request.CounterpartSeat == seat);
        var previous = new RoomRequest(0, seat, -1, -1, -1, -1);

        if (index >= 0)
            previous = requests[index];

        RoomRequest updated = previous with
        {
            MeetingRoom = room
        };

        if (sent)
            updated = updated with
            {
                AboutSeat = aboutSeat,
                ActionGroupIndex = actionGroupIndex,
                SavedAction = savedAction
            };

        if (index < 0)
            requests.Add(updated);
        else
            requests[index] = updated;

        _planningCopy = null;
    }

    internal void PromoteMeetings()
    {
        //519D30 copy-assigns both future vectors, including empty replacements.
        for (var future = 0; future < _roomRequests.Length; future += 2)
        {
            List<RoomRequest> active = _roomRequests[future + 1];
            active.Clear();
            active.AddRange(_roomRequests[future]);
            _roomRequests[future].Clear();
        }

        _planningCopy = null;
    }

    internal CampusDeferredCommand? ActiveMeetingCommand(int seat, bool normalizeRequest)
    {
        int index = FindActiveOutgoingMeeting(seat);

        if (index < 0)
            return null;

        List<RoomRequest> requests = _roomRequests[(int)RoomRequestVector.ActiveSent];
        RoomRequest request = requests[index];

        if (request.SavedAction == (int)CampusAction.None)
        {
            request = request with
            {
                SavedAction = (int)CampusAction.NeverMind,
                AboutSeat = -1
            };

            if (normalizeRequest)
            {
                requests[index] = request;
                _planningCopy = null;
            }
        }

        return new CampusDeferredCommand(request.SavedAction, request.AboutSeat >= 0 ? request.AboutSeat : null, request.ActionGroupIndex);
    }

    private int FindActiveOutgoingMeeting(int seat)
    {
        return _roomRequests[(int)RoomRequestVector.ActiveSent].FindIndex(request => request.FulfillmentState == 0 && request.CounterpartSeat == seat);
    }

    internal bool HasSameOutgoingMeeting(int seat, CampusSocialStatus snapshot) => HasSameOutgoingMeeting(seat, snapshot, snapshot.FindActiveOutgoingMeeting(seat));

    private bool HasSameOutgoingMeeting(int seat, CampusSocialStatus snapshot, int captured)
    {
        int current = FindActiveOutgoingMeeting(seat);

        if (current < 0 || captured < 0)
            return current == captured;

        return ReferenceEquals(_roomRequests[(int)RoomRequestVector.ActiveSent][current], snapshot._roomRequests[(int)RoomRequestVector.ActiveSent][captured]);
    }

    internal bool FulfillActiveMeeting(int seat, int room, bool sent)
    {
        var vector = (int)RoomRequestVector.ActiveReceived;

        if (sent)
            vector = (int)RoomRequestVector.ActiveSent;

        List<RoomRequest> requests = _roomRequests[vector];
        //51AC10 first finds the pending counterpart, then checks that record's room.
        int index = requests.FindIndex(request => request.CounterpartSeat == seat && request.FulfillmentState == 0);

        if (index < 0 || requests[index].MeetingRoom != room)
            return false;

        requests[index] = requests[index] with
        {
            FulfillmentState = 1
        };

        _planningCopy = null;

        return true;
    }

    internal int? CompletedIncomingMeetingRoom(int seat)
    {
        List<RoomRequest> requests = _roomRequests[(int)RoomRequestVector.ActiveReceived];
        int index = requests.FindIndex(request => request.CounterpartSeat == seat && request.FulfillmentState != 0);

        return index < 0 ? null : requests[index].MeetingRoom;
    }

    internal void ConsumeReceivedMeetings(int seat)
    {
        int removed = _roomRequests[(int)RoomRequestVector.FutureReceived].RemoveAll(request => request.CounterpartSeat == seat);
        removed += _roomRequests[(int)RoomRequestVector.ActiveReceived].RemoveAll(request => request.CounterpartSeat == seat);

        if (removed != 0)
            _planningCopy = null;
    }

    private enum RoomRequestVector
    {
        FutureSent = 0,
        ActiveSent = 1,
        FutureReceived = 2,
        ActiveReceived = 3
    }

    private sealed record RoomRequest(byte FulfillmentState, int CounterpartSeat, int AboutSeat, int ActionGroupIndex, int MeetingRoom, int SavedAction);
}