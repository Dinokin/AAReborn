namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusSocialEvent(int Payload, sbyte Class, byte[] Seats, byte HistoryType, int RuntimeValue = 0)
{
    internal bool Matches(int firstSeat, int secondSeat = -1, int thirdSeat = -1) => MatchesSeat(0, firstSeat) && MatchesSeat(1, secondSeat) && MatchesSeat(2, thirdSeat);

    internal bool MatchesSeat(int seatIndex, int seat) => seat < 0 || (seatIndex < Seats.Length && Seats[seatIndex] == seat);
}

internal readonly record struct CampusActionRecord(uint Total, uint Acceptances, uint Refusals, uint Ignored)
{
    internal CampusActionRecord Add(int response)
    {
        switch ((CampusResponse)response)
        {
            case CampusResponse.Refused:
                return this with
                {
                    Total = Total + 1,
                    Refusals = Refusals + 1
                };
            case CampusResponse.Accepted:
                return this with
                {
                    Total = Total + 1,
                    Acceptances = Acceptances + 1
                };
            case CampusResponse.Pardon:
            default:
                return this with
                {
                    Total = Total + 1,
                    Ignored = Ignored + 1
                };
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private const int ClubAssessmentKind = 2;
    private const int MemoryRosterHistoryLimit = 24;

    private const int MemoryRolloverAge = 3;

    // AA2Play history policy records at 0x720DE0, ordered by event type.
    private static readonly int[] MaxClass =
    [
        5,
        2,
        2,
        2,
        5,
        5,
        5,
        4,
        2,
        2,
        2,
        2,
        2,
        2,
        2,
        2,
        2,
        5,
        2,
        5,
        4,
        5,
        3,
        5,
        5,
        5,
        5,
        2,
        2,
        0,
        5,
        1,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        3,
        5,
        5,
        2,
        2,
        2,
        1,
        1,
        2,
        2,
        1,
        0,
        1,
        3,
        1,
        4,
        4,
        4,
        4,
        4,
        4,
        2,
        5,
        1,
        1,
        1,
        2,
        1,
        1,
        2,
        1,
        1,
        1,
        1,
        1,
        1,
        1
    ];

    private static readonly HistoryPolicy[] HistoryPolicies =
    [
        HistoryPolicy.Accumulate,
        HistoryPolicy.Accumulate,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.Replace,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.None,
        HistoryPolicy.LimitTwo,
        HistoryPolicy.None,
        HistoryPolicy.Clear,
        HistoryPolicy.None,
        HistoryPolicy.LimitTwo | HistoryPolicy.Replace,
        HistoryPolicy.LimitTwo | HistoryPolicy.Replace,
        HistoryPolicy.LimitTwo | HistoryPolicy.Replace,
        HistoryPolicy.LimitTwo | HistoryPolicy.Replace,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.LimitTwo | HistoryPolicy.Replace,
        HistoryPolicy.None,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.UnionSeats | HistoryPolicy.RetainSeatsOnRemoval,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.LimitRoster | HistoryPolicy.Replace,
        HistoryPolicy.Accumulate,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.None,
        HistoryPolicy.Accumulate,
        HistoryPolicy.None,
        HistoryPolicy.None,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.UnionSeats,
        HistoryPolicy.UnionSeats
    ];

    private readonly List<SeatActions>[] _actions =
    [
        new(),
        new()
    ];

    private readonly List<Agreement>[] _agreements =
    [
        new(),
        new()
    ];

    private readonly List<int> _incomingDates = new();
    private readonly List<int> _outgoingDates = new();

    private Dictionary<int, List<CampusSocialEvent>> _events = new();

    internal IReadOnlyList<int> OutgoingDates => _outgoingDates;

    internal IReadOnlyList<int> IncomingDates => _incomingDates;

    internal IEnumerable<int> DatePartners => _outgoingDates.Concat(_incomingDates);

    internal bool HasRecruitmentRecord(int asker)
    {
        return _agreements[0].Any(record => record.CounterpartSeat == asker && record.AssessmentKind == ClubAssessmentKind);
    }

    internal byte? EncounterAgreement(int vector, int seat)
    {
        foreach (Agreement entry in _agreements[vector])
        {
            if (entry.CounterpartSeat == seat)
                return unchecked((byte)entry.EarnedFlag);
        }

        return null;
    }

    internal bool HasIncomingEncounterAgreement(int seat)
    {
        return _agreements[0].Any(entry => entry.CounterpartSeat == seat);
    }

    internal bool HasUnprocessedOutgoingEncounterAgreement(int seat)
    {
        const int outgoingVector = 1;
        var exists = false;

        foreach (Agreement entry in _agreements[outgoingVector])
        {
            if (entry.CounterpartSeat != seat)
                continue;

            if (unchecked((byte)entry.EarnedFlag) != 0)
                return false;

            exists = true;
        }

        return exists;
    }

    internal void ConsumeEncounterAgreements(int seat)
    {
        foreach (List<Agreement> entries in _agreements)
        {
            int index = entries.FindIndex(record => record.CounterpartSeat == seat);

            if (index < 0)
                continue;

            entries.RemoveAt(index);
            _planningCopy = null;
        }
    }

    internal void AddDate(int partnerSeat, bool outgoing)
    {
        List<int> dates = outgoing ? _outgoingDates : _incomingDates;

        if (dates.Contains(partnerSeat))
            return;

        dates.Add(partnerSeat);
        _planningCopy = null;
    }

    internal void RemoveDate(int partnerSeat)
    {
        int removed = _outgoingDates.RemoveAll(seat => seat == partnerSeat) + _incomingDates.RemoveAll(seat => seat == partnerSeat);

        if (removed != 0)
            _planningCopy = null;
    }

    internal void ClearDates()
    {
        if (_outgoingDates.Count + _incomingDates.Count == 0)
            return;

        _outgoingDates.Clear();
        _incomingDates.Clear();
        _planningCopy = null;
    }

    internal IEnumerable<CampusSocialEvent> Events(int eventType) => _events.TryGetValue(eventType, out List<CampusSocialEvent>? entries) ? entries : [];

    internal CampusActionRecord ActionHistory(int targetSeat, int actionId, bool sent)
    {
        return _actions[sent ? 1 : 0].FirstOrDefault(entry => entry.CounterpartSeat == targetSeat)?.Actions.FirstOrDefault(item => item.ActionId == actionId).Counts ?? default;
    }

    internal void ClearContact(int seat)
    {
        RemoveDate(seat);

        foreach (List<SeatActions> entries in _actions)
            entries.RemoveAll(entry => entry.CounterpartSeat == seat);

        foreach (List<Agreement> entries in _agreements)
            entries.RemoveAll(entry => entry.CounterpartSeat == seat);

        foreach (List<RoomRequest> requests in _roomRequests)
            requests.RemoveAll(entry => entry.CounterpartSeat == seat || entry.AboutSeat == seat);

        SetActivityWord(CampusActivityWord.ActivePeriods, seat, 0);
        SetActivityWord(CampusActivityWord.Contacts, seat, 0);

        for (var row = (int)EncounterCounterKind.PairEncounters; row <= (int)EncounterCounterKind.AnalRefusals; row++)
            SetEncounterCounter((EncounterCounterKind)row, 0, seat);

        foreach (List<CampusSocialEvent> entries in _events.Values)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                CampusSocialEvent entry = entries[index];

                if (entry.HistoryType >= HistoryPolicies.Length)
                    continue;

                if ((HistoryPolicies[entry.HistoryType] & HistoryPolicy.RetainSeatsOnRemoval) == HistoryPolicy.None || entry.Seats.Length == 0)
                {
                    entries.RemoveAt(index);

                    continue;
                }

                var remainingCount = 0;

                foreach (byte participantSeat in entry.Seats)
                {
                    if (participantSeat != seat)
                        remainingCount++;
                }

                if (remainingCount == 0)
                {
                    entries.RemoveAt(index);
                }
                else if (remainingCount != entry.Seats.Length)
                {
                    var remaining = new byte[remainingCount];
                    var destination = 0;

                    foreach (byte participantSeat in entry.Seats)
                    {
                        if (participantSeat != seat)
                            remaining[destination++] = participantSeat;
                    }

                    entries[index] = entry with
                    {
                        Seats = remaining
                    };
                }
            }
        }

        InvalidateChangedIntrusionOpinions();
        _planningCopy = null;
    }

    internal void RecordAction(int targetSeat, int actionId, int response, bool sent)
    {
        List<SeatActions> directionActions = _actions[sent ? 1 : 0];
        SeatActions? seatActions = directionActions.FirstOrDefault(entry => entry.CounterpartSeat == targetSeat);

        if (seatActions is null)
        {
            var actions = new List<StoredAction>();
            seatActions = new SeatActions(targetSeat, actions);
            directionActions.Add(seatActions);
        }

        int index = seatActions.Actions.FindIndex(item => item.ActionId == actionId);

        if (index < 0)
        {
            List<StoredAction> recordedActions = seatActions.Actions;
            CampusActionRecord initialCounts = default(CampusActionRecord).Add(response);
            StoredAction storedAction = new(actionId, initialCounts);
            recordedActions.Add(storedAction);
        }
        else
        {
            CampusActionRecord updated = seatActions.Actions[index].Counts.Add(response);
            seatActions.Actions[index] = new StoredAction(actionId, updated);
        }

        _planningCopy = null;
    }

    internal void RecordEvent(int eventType, int eventPayload, params ReadOnlySpan<int> seats)
    {
        RecordRuntimeEvent(eventType, eventPayload, 0, seats);
    }

    // Native history dword8 is copied/accumulated separately from dword4.
    // 51C230 initializes it to 0 on load; 51BDF0 omits it from the save format.
    internal void RecordRuntimeEvent(int eventType, int eventPayload, int runtimeValue, params ReadOnlySpan<int> seats)
    {
        if ((uint)eventType >= HistoryPolicies.Length)
            return;

        if (!_events.TryGetValue(eventType, out List<CampusSocialEvent>? events))
        {
            List<CampusSocialEvent> newEvents = events = new List<CampusSocialEvent>();
            _events.Add(eventType, newEvents);
        }

        HistoryPolicy historyPolicy = HistoryPolicies[eventType];
        byte[] tuple = seats.IsEmpty ? [] : new byte[seats.Length];

        for (var index = 0; index < seats.Length; index++)
            tuple[index] = unchecked((byte)seats[index]);

        if ((historyPolicy & HistoryPolicy.Clear) != HistoryPolicy.None)
            events.Clear();

        int historyLimit = (historyPolicy & HistoryPolicy.LimitRoster) != HistoryPolicy.None ? MemoryRosterHistoryLimit : (historyPolicy & HistoryPolicy.LimitTwo) != HistoryPolicy.None ? 2 : int.MaxValue;

        if (events.Count > historyLimit)
        {
            int excessEventCount = events.Count - historyLimit;
            events.RemoveRange(0, excessEventCount);
        }

        if ((historyPolicy & HistoryPolicy.UnionSeats) != HistoryPolicy.None && events.Count != 0)
        {
            for (var index = 0; index < events.Count; index++)
            {
                events[index] = events[index] with
                {
                    Seats = events[index].Seats.Union(tuple).ToArray()
                };
            }
        }
        else
        {
            int match = events.FindIndex(entry =>
            {
                Span<byte> storedSeats = entry.Seats.AsSpan();

                return storedSeats.SequenceEqual(tuple);
            });

            if (match >= 0 && (historyPolicy & HistoryPolicy.Accumulate) != HistoryPolicy.None)
            {
                events[match] = events[match] with
                {
                    Payload = events[match].Payload + eventPayload,
                    RuntimeValue = events[match].RuntimeValue + runtimeValue
                };
            }
            else
            {
                if (match >= 0 && (historyPolicy & HistoryPolicy.Replace) != HistoryPolicy.None)
                    events.RemoveAt(match);

                int firstAgedEventIndex = events.FindIndex(entry => entry.Class > 0);
                int insertionIndex = firstAgedEventIndex < 0 ? events.Count : firstAgedEventIndex;
                var eventKind = (byte)eventType;
                CampusSocialEvent socialEvent = new(eventPayload, 0, tuple, eventKind, runtimeValue);
                events.Insert(insertionIndex, socialEvent);
            }
        }

        if (eventType == CampusSocialState.IntrusionHistoryType)
            InvalidateChangedIntrusionOpinions();

        _planningCopy = null;
    }

    internal void ConsumeMissedDateGreeting(CampusSocialEvent entry)
    {
        const int missedDateHistory = 22;
        const int consumedRuntimeValue = 1;
        List<CampusSocialEvent> missedDateEvents = _events[missedDateHistory];
        int index = missedDateEvents.FindIndex(candidate => ReferenceEquals(candidate, entry));

        missedDateEvents[index] = entry with
        {
            RuntimeValue = consumedRuntimeValue
        };

        _planningCopy = null;
    }

    internal void ResolveApology(int initiator, int recipient)
    {
        if (!_events.TryGetValue(22, out List<CampusSocialEvent>? missedDateEvents))
            return;

        int index = missedDateEvents.FindLastIndex(entry => entry.Matches(initiator, recipient));

        if (index < 0)
            return;

        missedDateEvents[index] = missedDateEvents[index] with
        {
            Payload = 1
        };

        _planningCopy = null;
    }

    internal void Age(sbyte age, HashSet<CampusSocialEvent>? eligible = null, HashSet<CampusSocialEvent>? aged = null)
    {
        foreach ((int eventType, List<CampusSocialEvent> entries) in _events)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                if (eventType >= MaxClass.Length || (age != MemoryRolloverAge && entries[index].Class >= age))
                    continue;

                if (eligible is not null && !eligible.Contains(entries[index]))
                    continue;

                aged?.Add(entries[index]);

                if (age > MaxClass[eventType])
                    entries.RemoveAt(index);
                else
                    entries[index] = entries[index] with
                    {
                        Class = age
                    };

                _planningCopy = null;
            }
        }

        InvalidateChangedIntrusionOpinions();

        if (age != MemoryRolloverAge)
            return;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            int previousCount = ActivityWord(CampusActivityWord.ActivePeriods, seat);
            int activityFlag = ActivityWord(CampusActivityWord.Contacts, seat);

            if (previousCount == 0 && activityFlag == 0)
                continue;

            int agedValue = activityFlag == 0 ? 0 : previousCount + 1;
            SetActivityWord(CampusActivityWord.ActivePeriods, seat, agedValue);
            SetActivityWord(CampusActivityWord.Contacts, seat, 0);
        }
    }

    private enum HistoryPolicy
    {
        Clear = 1,
        LimitTwo = 2,
        LimitRoster = 4,
        UnionSeats = 8,
        Accumulate = 16,
        Replace = 32,
        RetainSeatsOnRemoval = 64,
        None = 0
    }

    private sealed record SeatActions(int CounterpartSeat, List<StoredAction> Actions);
    private readonly record struct StoredAction(int ActionId, CampusActionRecord Counts);
    private readonly record struct Agreement(int CounterpartSeat, int AssessmentKind, int EarnedFlag);
}