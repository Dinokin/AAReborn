internal readonly record struct CampusPendingMeeting(int Requester, int Room);

internal sealed class CampusSocialRelation
{
    private const int Threshold = 30;
    private const int RelationshipAxisCount = 4;
    private const int StrongTokenMinimum = 21;
    private const int ModerateTokenMinimum = 11;
    private readonly List<int> _tokens = new();
    private readonly int[] _pending = new int[RelationshipAxisCount];
    private int[] _tiedAxes = [];
    private int _maxCount;

    internal CampusSocialRelation(byte[]? saved)
    {
        if (saved is null)
        {
            return;
        }

        var stream = new MemoryStream(saved, writable: false);
        using var reader = new BinaryReader(stream);
        reader.ReadInt32(); // Target seat is the dictionary key.
        for (int axis = 0; axis < RelationshipAxisCount; axis++)
        {
            _pending[axis] = reader.ReadInt32();
        }

        global::System.Collections.Generic.List<int> receiverTokens = _tokens;
        global::System.Collections.Generic.IEnumerable<int> computedCollection = CampusSocialEvent.ReadIntVector(reader);
        receiverTokens.AddRange(computedCollection);
        for (int axis = 0; axis < RelationshipAxisCount; axis++)
        {
            Counts[axis] = reader.ReadInt32();
        }

        for (int axis = 0; axis < RelationshipAxisCount; axis++)
        {
            Levels[axis] = reader.ReadInt32();
        }

        _tiedAxes = CampusSocialEvent.ReadIntVector(reader);
        _maxCount = reader.ReadInt32();
    }

    internal int[] Counts
    {
        get;
    } = new int[RelationshipAxisCount];
    internal int[] Levels
    {
        get;
    } = [2, 2, 2, 2];
    internal int TokenCount
    {
        get
        {
            return _tokens.Count;
        }
    }

    internal bool Changed
    {
        get; private set;
    }

    internal bool Dominates(int axis)
    {
        return _tiedAxes.Contains(axis);
    }

    internal int? LeadingAxis
    {
        get
        {
            return _tiedAxes.Length == 0 ? null : _tiedAxes[0];
        }
    }

    internal void Apply(ReadOnlySpan<int> points, Func<int> draw, Action? loveToken = null)
    {
        if (points[0] == 0 && points[1] == 0 && points[2] == 0 && points[3] == 0)
        {
            return;
        }

        Changed = true;
        var batch = new List<int>();
        for (int axis = 0; axis < RelationshipAxisCount; axis++)
        {
            int total = _pending[axis] + points[axis];
            if (total >= Threshold)
            {
                global::System.Collections.Generic.List<int> receiverBatch = batch;
                int computedElement = axis;
                int computedCount6 = total / Threshold;
                global::System.Collections.Generic.IEnumerable<int> computedCollection2 = Enumerable.Repeat(computedElement, computedCount6);
                receiverBatch.AddRange(computedCollection2);
                total %= Threshold;
            }
            _pending[axis] = total;
        }
        if (batch.Count == 0)
        {
            return;
        }

        CampusSocialState.Shuffle(
            batch,
            draw);
        _tokens.AddRange(batch);
        foreach (int axis in batch)
        {
            if (axis == 0)
            {
                loveToken?.Invoke();
            }
        }

        if (_tokens.Count > Threshold)
        {
            global::System.Collections.Generic.List<int> receiverTokens2 = _tokens;
            int computedCount = _tokens.Count - Threshold;
            receiverTokens2.RemoveRange(0, computedCount);
        }

        Array.Clear(Counts);
        foreach (int token in _tokens)
        {
            if ((uint)token < RelationshipAxisCount)
            {
                Counts[token]++;
            }
        }

        for (int axis = 0; axis < RelationshipAxisCount; axis++)
        {
            Levels[axis] = Counts[axis] switch
            {
                >= StrongTokenMinimum => 0,
                >= ModerateTokenMinimum => 1,
                _ => 2
            };
        }

        _maxCount = Counts.Max();
        _tiedAxes = Enumerable.Range(0, RelationshipAxisCount)
            .Where(
                axis => Counts[axis] == _maxCount)
            .ToArray();
    }

    internal void Write(BinaryWriter writer, int target)
    {
        writer.Write(target);
        foreach (int points in _pending)
        {
            writer.Write(points);
        }

        CampusSocialEvent.WriteIntVector(writer, _tokens);
        foreach (int count in Counts)
        {
            writer.Write(count);
        }

        foreach (int level in Levels)
        {
            writer.Write(level);
        }

        CampusSocialEvent.WriteIntVector(writer, _tiedAxes);
        writer.Write(_maxCount);
    }
}

internal sealed class CampusSocialMood
{
    private const int MoodAxisCount = 9;
    private const int BaselineTokenCount = 3;
    private const int RemovedTokenThreshold = 100;
    private const int DefaultMoodAxis = 8;
    private static readonly (int Trait, int Axis)[] BaselineTraits =
        [(9, 0), (10, 1), (11, 2), (12, 4), (13, 6), (14, 7), (15, 8), (17, 5), (18, 3)];
    private readonly List<int> _current = [0, 1, 2, 3, 4, 5, 6, 7, 8];
    private readonly List<int> _baseline = new();
    private readonly List<int> _removed = new();

    internal CampusSocialMood(CampusSocialState.Actor actor, byte[]? saved)
    {
        if (saved is null)
        {
            foreach (var (trait, axis) in BaselineTraits)
            {
                if (actor.HasTrait(trait))
                {
                    int[] initialTokens = [axis, axis];
                    _baseline.AddRange(initialTokens);
                }
            }

            if (_baseline.Count == 0)
            {
                int[] defaultTokens = [DefaultMoodAxis, DefaultMoodAxis, DefaultMoodAxis];
                _baseline.AddRange(defaultTokens);
            }
            else if (_baseline.Count == 2)
            {
                _baseline.Add(_baseline[0]);
            }
            else
            {
                CampusSocialState.Shuffle(
                    _baseline,
                    CampusSocialState.Draw);
                global::System.Collections.Generic.List<int> receiverBaseline = _baseline;
                int computedCount2 = _baseline.Count - BaselineTokenCount;
                receiverBaseline.RemoveRange(BaselineTokenCount, computedCount2);
            }
        }
        else
        {
            var stream = new MemoryStream(saved, writable: false);
            using var reader = new BinaryReader(stream);
            var currentValues = CampusSocialEvent.ReadIntVector(reader);
            _current = new(currentValues);
            var baselineValues = CampusSocialEvent.ReadIntVector(reader);
            _baseline = new(baselineValues);
        }
        var current = _current;
        var baseline = _baseline;
        var moods = current.Concat(baseline);
        Mode = SelectMode(
            moods,
            CampusSocialState.Draw);
    }

    internal int Mode
    {
        get; private set;
    }
    internal bool Changed
    {
        get; private set;
    }

    internal int CurrentCount(int axis)
    {
        return _current.Count(
            token => token == axis);
    }

    internal float CurrentAverage(IReadOnlyList<int> weights)
    {
        return _current.Count == 0 ? 0 :
        (float)_current.Sum(
            axis => (uint)axis < weights.Count ? weights[axis] : 0) / _current.Count;
    }

    internal void Apply(ReadOnlySpan<int> points, Func<int> draw)
    {
        var generated = new List<int>();
        for (int axis = 0; axis < MoodAxisCount; axis++)
        {
            if (points[axis] > 0)
            {
                global::System.Collections.Generic.List<int> receiverGenerated = generated;
                global::System.Collections.Generic.IEnumerable<int> computedCollection3 = Enumerable.Repeat(axis, points[axis]);
                receiverGenerated.AddRange(computedCollection3);
            }
        }

        if (generated.Count == 0)
        {
            return;
        }

        Changed = true;
        CampusSocialState.Shuffle(
            generated,
            draw);
        int count = Math.Min(MoodAxisCount, generated.Count);
        if (generated.Count > MoodAxisCount)
        {
            CampusSocialState.Shuffle(
                generated,
                draw);
            global::System.Collections.Generic.List<int> receiverRemoved = _removed;
            global::System.Collections.Generic.IEnumerable<int> computedCollection4 = generated.Skip(count);
            receiverRemoved.AddRange(computedCollection4);
        }
        int replaced = Math.Min(_current.Count, count);
        global::System.Collections.Generic.List<int> receiverRemoved2 = _removed;
        global::System.Collections.Generic.IEnumerable<int> computedCollection5 = _current.Take(replaced);
        receiverRemoved2.AddRange(computedCollection5);
        _current.RemoveRange(0, replaced);
        global::System.Collections.Generic.List<int> receiverCurrent = _current;
        global::System.Collections.Generic.IEnumerable<int> computedCollection6 = generated.Take(count);
        receiverCurrent.AddRange(computedCollection6);
        if (_removed.Count >= RemovedTokenThreshold)
        {
            if (_baseline.Count >= BaselineTokenCount)
            {
                _baseline.RemoveAt(0);
            }

            global::System.Collections.Generic.List<int> receiverBaseline2 = _baseline;
            int computedItem = SelectMode(
                _removed,
                draw);
            receiverBaseline2.Add(computedItem);
            _removed.Clear();
        }
        var current = _current;
        var baseline = _baseline;
        var moods = current.Concat(baseline);
        Mode = SelectMode(
            moods,
            draw);
    }

    internal void Write(BinaryWriter writer)
    {
        CampusSocialEvent.WriteIntVector(writer, _current);
        CampusSocialEvent.WriteIntVector(writer, _baseline);
    }

    private static int SelectMode(IEnumerable<int> tokens, Func<int> draw)
    {
        var counts = new int[MoodAxisCount];
        foreach (int token in tokens)
        {
            if ((uint)token < MoodAxisCount)
            {
                counts[token]++;
            }
        }

        int maximum = counts.Max();
        if (maximum == 0)
        {
            return DefaultMoodAxis;
        }

        var tied = Enumerable.Range(0, MoodAxisCount)
            .Where(
                axis => counts[axis] == maximum)
            .ToArray();
        CampusSocialState.Shuffle(
            tied,
            draw);

        return tied[0];
    }
}

internal sealed record CampusSocialEvent(
    int Value,
    sbyte Class,
    byte[] Seats,
    byte Kind,
    int RuntimeValue = 0)
{
    internal bool Matches(int first, int second = -1, int third = -1)
    {
        return MatchesSeat(0, first) && MatchesSeat(1, second) && MatchesSeat(2, third);
    }

    private bool MatchesSeat(int index, int seat)
    {
        return seat < 0 || index < Seats.Length && Seats[index] == seat;
    }

    internal static int[] ReadIntVector(BinaryReader reader)
    {
        var values = new int[reader.ReadInt32()];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = reader.ReadInt32();
        }

        return values;
    }

    internal static void WriteIntVector(BinaryWriter writer, IReadOnlyList<int> values)
    {
        writer.Write(values.Count);
        foreach (int value in values)
        {
            writer.Write(value);
        }
    }

}

internal readonly record struct CampusActionRecord(
    uint Total,
    uint Acceptances,
    uint Refusals,
    uint Ignored)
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
    private enum HistoryPolicy
    {
        Clear = 1,
        LimitTwo = 2,
        LimitRoster = 4,
        UnionSeats = 8,
        Accumulate = 16,
        Replace = 32,
        RetainSeatsOnRemoval = 64,
    }

    private enum RoomRequestVector
    {
        FutureSent = 0,
        ActiveSent = 1,
        FutureReceived = 2,
        ActiveReceived = 3,
    }

    private const int MemoryActivityFlagStride = sizeof(int) * 2;
    private const int MemoryFixedCounterCount = 5;
    private const int MemoryRomanceCounterOffset = 3;
    private const uint MemoryCounterMaximum = 9999u;
    private const int MemoryPairEncounterOffset = 0x334;
    private const int MemoryPairContactOffset = 0x2d0;
    private const int MemoryPairFlagOffset = 0x71c;
    private const int MemoryRecruitmentState = 2;
    private const int MemoryRosterHistoryLimit = 24;
    private const int MemoryRolloverAge = 3;
    private const int MemoryFixedWordsBeforeFlags = 12;
    private const int MemoryFixedBlocksBeforeFlags = 3;
    private const int MemoryFixedBlockSize = 32;
    private const int RemovalFirstSeatRow = 0x26c;
    private const int RemovalSeatRowCount = 17;
    // AA2Play history policy records at 0x720DE0, ordered by event type.
    private static readonly int[] MaxClass =
    [5, 2, 2, 2, 5, 5, 5, 4, 2, 2, 2, 2, 2, 2, 2, 2, 2, 5, 2, 5, 4, 5, 3, 5, 5, 5, 5, 2, 2, 0, 5, 1, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 5, 5, 2, 2, 2, 1, 1, 2, 2, 1, 0, 1, 3, 1, 4, 4, 4, 4, 4, 4, 2, 5, 1, 1, 1, 2, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1];
    private static readonly int[] Flags =
    [16, 16, 72, 72, 72, 72, 72, 32, 32, 32, 32, 32, 32, 32, 32, 32, 32, 72, 0, 2, 0, 1, 0, 34, 34, 34, 34, 0, 0, 0, 34, 0, 64, 64, 64, 64, 64, 64, 64, 64, 64, 64, 0, 0, 0, 72, 72, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 36, 36, 36, 36, 36, 36, 36, 16, 0, 0, 8, 0, 16, 0, 0, 8, 8, 8, 8, 8, 8, 8];

    private readonly Dictionary<int, List<CampusSocialEvent>> _events = new();
    private readonly List<SeatActions>[] _actions = [new(), new()];
    private readonly List<int> _outstandingInvitations = new();
    private readonly List<int> _outgoingDates = new();
    private readonly List<int> _incomingDates = new();
    private readonly List<RoomRequest>[] _roomRequests = [new(), new(), new(), new()];
    private bool _meetingsChanged;
    private readonly int _roomRequestsOffset = 8; // Two empty 12-byte record vectors.
    private readonly byte[] _activityFlags = new byte[ClassSaves.SeatCount * MemoryActivityFlagStride];
    private readonly List<Agreement>[] _agreements = [new(), new()];
    private readonly NativeMemberState? _original;
    private bool _agreementsChanged;
    private readonly int[] _fixedCounters = new int[MemoryFixedCounterCount];
    private bool _fixedCountersChanged;
    private bool _flagsChanged;

    internal CampusSocialStatus(NativeMemberState? saved)
    {
        _original = saved;
        if (saved is null)
        {
            return;
        }

        var layout = saved.StatusLayout;
        var stream = new MemoryStream(saved.Status, writable: false);
        using var reader = new BinaryReader(stream);
        global::System.Collections.Generic.List<int> receiverOutgoingDates = _outgoingDates;
        global::System.Collections.Generic.IEnumerable<int> computedCollection7 = CampusSocialEvent.ReadIntVector(reader);
        receiverOutgoingDates.AddRange(computedCollection7);
        global::System.Collections.Generic.List<int> receiverIncomingDates = _incomingDates;
        global::System.Collections.Generic.IEnumerable<int> computedCollection8 = CampusSocialEvent.ReadIntVector(reader);
        receiverIncomingDates.AddRange(computedCollection8);
        foreach (var entries in _actions)
        {
            int targets = reader.ReadInt32();
            for (int target = 0; target < targets; target++)
            {
                int seat = reader.ReadInt32();
                int count = reader.ReadInt32();
                var actions = new List<StoredAction>(count);
                var entry = new SeatActions(seat, actions);
                entries.Add(entry);
                for (int action = 0; action < count; action++)
                {
                    int id = reader.ReadInt32();
                    global::System.Collections.Generic.List<global::CampusSocialStatus.StoredAction> receiverActions = entry.Actions;
                    int computedId3 = id;
                    uint computedTotal = reader.ReadUInt32();
                    uint computedAcceptances = reader.ReadUInt32();
                    uint computedRefusals = reader.ReadUInt32();
                    uint computedIgnored = reader.ReadUInt32();
                    global::CampusActionRecord computedRecord = new(
                        computedTotal,
                        computedAcceptances,
                        computedRefusals,
                        computedIgnored);
                    global::CampusSocialStatus.StoredAction computedItem2 = new(computedId3, computedRecord);
                    receiverActions.Add(computedItem2);
                }
            }
        }

        for (int vector = 0; vector < 2; vector++)
        {
            int count = reader.ReadInt32();
            for (int index = 0; index < count; index++)
            {
                global::System.Collections.Generic.List<global::CampusSocialStatus.Agreement> receiverList = _agreements[vector];
                int computedSeat12 = reader.ReadInt32();
                int computedState4 = reader.ReadInt32();
                int computedFlag = reader.ReadInt32();
                global::CampusSocialStatus.Agreement computedItem3 = new(computedSeat12, computedState4, computedFlag);
                receiverList.Add(computedItem3);
            }
        }
        _roomRequestsOffset = (int)reader.BaseStream.Position - layout.ActionsEnd;
        for (int vector = 0; vector < _roomRequests.Length; vector++)
        {
            int count = reader.ReadInt32();
            for (int index = 0; index < count; index++)
            {
                byte computedState = reader.ReadByte();
                int computedSeat = reader.ReadInt32();
                int computedField08 = reader.ReadInt32();
                int computedField14 = reader.ReadInt32();
                int computedRoom = reader.ReadInt32();
                int computedField10 = reader.ReadInt32();
                var request = new RoomRequest(
                    computedState,
                    computedSeat,
                    computedField08,
                    computedField14,
                    computedRoom,
                    computedField10);
                _roomRequests[vector].Add(request);
                if ((vector & 1) != 0 && request.State == 0)
                {
                    _outstandingInvitations.Add(request.Seat);
                }
            }
        }

        reader.BaseStream.Position = layout.FixedStart;
        for (int index = 0; index < _fixedCounters.Length; index++)
        {
            _fixedCounters[index] = reader.ReadInt32();
        }

        int activityOffset = ActivityFlagsOffset(layout);
        saved.Status.AsSpan(activityOffset, _activityFlags.Length).CopyTo(_activityFlags);
        reader.BaseStream.Position = layout.HistoryStart;
        for (int type = 0; type < layout.HistoryTypes; type++)
        {
            int count = reader.ReadInt32();
            if (count == 0)
            {
                continue;
            }

            var entries = new List<CampusSocialEvent>(count);
            for (int row = 0; row < count; row++)
            {
                byte kind = reader.ReadByte();
                int value = reader.ReadInt32();
                sbyte classification = reader.ReadSByte();
                global::System.Collections.Generic.List<global::CampusSocialEvent> receiverEntries = entries;
                int computedValue10 = value;
                sbyte computedClass = classification;
                global::System.IO.BinaryReader receiverReader = reader;
                int computedCount7 = reader.ReadUInt16();
                byte[] computedSeats = receiverReader.ReadBytes(computedCount7);
                global::CampusSocialEvent computedItem4 = new(
                    computedValue10,
                    computedClass,
                    computedSeats,
                    kind);
                receiverEntries.Add(computedItem4);
            }
            _events.Add(type, entries);
        }
    }

    internal bool Changed
    {
        get; private set;
    }
    internal IReadOnlyList<int> OutgoingDates
    {
        get
        {
            return _outgoingDates;
        }
    }

    internal IReadOnlyList<int> IncomingDates
    {
        get
        {
            return _incomingDates;
        }
    }

    internal IEnumerable<int> DatePartners
    {
        get
        {
            return _outgoingDates.Concat(_incomingDates);
        }
    }

    internal bool HasRecruitmentRecord(int asker)
    {
        return _agreements[0].Any(
            record => record.Seat == asker && record.State == MemoryRecruitmentState);
    }

    internal byte? EncounterAgreement(int vector, int seat)
    {
        return _agreements[vector]
            .Where(
                record => record.Seat == seat)
            .Select(
                record => (byte?)unchecked((byte)record.Flag))
            .FirstOrDefault();
    }

    internal bool HasUnprocessedOutgoingEncounterAgreement(int seat)
    {
        const int outgoingVector = 1;
        var entries = _agreements[outgoingVector];
        bool exists = entries.Any(
            entry => entry.Seat == seat);
        bool processed = entries.Any(
            entry => entry.Seat == seat && unchecked((byte)entry.Flag) != 0);

        return exists && !processed;
    }

    internal void ConsumeEncounterAgreements(int seat)
    {
        foreach (var entries in _agreements)
        {
            int index = entries.FindIndex(
                record => record.Seat == seat);
            if (index < 0)
            {
                continue;
            }

            entries.RemoveAt(index);
            Changed = _agreementsChanged = true;
        }
    }

    internal int PairEncounterCount(int seat)
    {
        return PairWord(MemoryPairEncounterOffset, seat);
    }

    internal int PairContactCount(int seat)
    {
        return PairWord(MemoryPairContactOffset, seat);
    }

    internal bool PairEncounterFlag(int seat)
    {
        return PairWord(MemoryPairFlagOffset, seat) != 0;
    }

    private int PairWord(int offset, int seat)
    {
        if ((uint)seat >= ClassSaves.SeatCount)

            return 0;

        int fieldOffset = offset + seat * sizeof(int);

        return EncounterWord(fieldOffset);
    }

    internal int FixedCounter(int index)
    {
        return _fixedCounters[index];
    }

    internal int RomanceCounter(int index)
    {
        int computedIndex = index + MemoryRomanceCounterOffset;

        return FixedCounter(computedIndex);
    }

    internal void AddDate(int other, bool outgoing)
    {
        var dates = outgoing ? _outgoingDates : _incomingDates;
        if (dates.Contains(other))
        {
            return;
        }

        dates.Add(other);
        Changed = true;
    }

    internal void RemoveDate(int other)
    {
        int removed = _outgoingDates.RemoveAll(
            seat => seat == other) + _incomingDates.RemoveAll(
                seat => seat == other);
        if (removed != 0)
        {
            Changed = true;
        }
    }

    internal void ClearDates()
    {
        if (_outgoingDates.Count + _incomingDates.Count == 0)
        {
            return;
        }

        _outgoingDates.Clear();
        _incomingDates.Clear();
        Changed = true;
    }

    internal void IncrementRomanceCounter(int index)
    {
        int computedIndex2 = index + MemoryRomanceCounterOffset;
        IncrementFixedCounter(computedIndex2);
    }

    internal void IncrementFixedCounter(int index)
    {
        // Native victory, skipping and romance writers cap their respective counters at 9999.
        uint incremented = unchecked((uint)(_fixedCounters[index] + 1));
        _fixedCounters[index] = (int)Math.Min(incremented, MemoryCounterMaximum);
        Changed = _fixedCountersChanged = true;
    }

    internal IEnumerable<int> OtherInvitations(int excludingSeat)
    {
        return _outstandingInvitations.Where(
            seat => seat != excludingSeat);
    }

    internal IEnumerable<CampusSocialEvent> Events(int type)
    {
        return _events.TryGetValue(type, out var entries) ? entries : [];
    }

    internal bool HasSeatFlag(int seat)
    {
        if ((uint)seat >= ClassSaves.SeatCount)

            return false;

        int flagOffset = ClassSaves.SeatCount * sizeof(int) + seat * sizeof(int);

        return ReadFlag(flagOffset) != 0;
    }

    internal bool HasMeetings
    {
        get
        {
            return _roomRequests[(int)RoomRequestVector.FutureSent].Count != 0 || _roomRequests[(int)RoomRequestVector.FutureReceived].Count != 0;
        }
    }

    internal bool HasNpcRoomReservation(int room)
    {
        return _roomRequests[(int)RoomRequestVector.ActiveSent].Any(
            request => request.State == 0 && request.Room == room);
    }

    internal IEnumerable<CampusPendingMeeting> IncomingMeetings
    {
        get
        {
            return _roomRequests[(int)RoomRequestVector.FutureReceived].Where(
                request => request.State == 0 && request.Room >= 0)
            .Select(
                request => new CampusPendingMeeting(request.Seat, request.Room));
        }
    }

    internal CampusActionRecord Action(int target, int action, bool sent)
    {
        return _actions[sent ? 1 : 0].FirstOrDefault(
            entry => entry.Seat == target)?.Actions
            .FirstOrDefault(
                item => item.Id == action).Record ?? default;
    }

    internal void RecordMeeting(
        int seat,
        int room,
        bool sent,
        int routeContext = 0,
        int savedAction = -1,
        int aboutSeat = -1)
    {
        //51AAC0/51A2A0 update an existing counterpart without reviving its state.
        var requests = _roomRequests[sent ? (int)RoomRequestVector.FutureSent : (int)RoomRequestVector.FutureReceived];
        int index = requests.FindIndex(
            request => request.Seat == seat);
        var previous = new RoomRequest(
            0,
            seat,
            -1,
            -1,
            -1,
            -1);
        if (index >= 0)
        {
            previous = requests[index];
        }
        var updated = previous with
        {
            Room = room
        };
        if (sent)
        {
            updated = updated with
            {
                Field08 = aboutSeat,
                Field14 = routeContext,
                Field10 = savedAction
            };
        }
        if (index < 0)
        {
            requests.Add(updated);
        }
        else
        {
            requests[index] = updated;
        }
        Changed = true;
        _meetingsChanged = true;
    }

    internal void PromoteMeetings()
    {
        //519D30 copy-assigns both future vectors, including empty replacements.
        for (int future = 0; future < _roomRequests.Length; future += 2)
        {
            var active = _roomRequests[future + 1];
            active.Clear();
            active.AddRange(_roomRequests[future]);
            _roomRequests[future].Clear();
        }
        Changed = true;
        _meetingsChanged = true;
    }

    internal bool FulfillActiveMeeting(int seat, int room, bool sent)
    {
        int vector = (int)RoomRequestVector.ActiveReceived;
        if (sent)
        {
            vector = (int)RoomRequestVector.ActiveSent;
        }
        var requests = _roomRequests[vector];
        //51AC10 first finds the pending counterpart, then checks that record's room.
        int index = requests.FindIndex(
            request => request.Seat == seat && request.State == 0);
        if (index < 0 || requests[index].Room != room)
        {
            return false;
        }
        requests[index] = requests[index] with
        {
            State = 1
        };
        Changed = true;
        _meetingsChanged = true;

        return true;
    }

    internal int? CompletedIncomingMeetingRoom(int seat)
    {
        var requests = _roomRequests[(int)RoomRequestVector.ActiveReceived];
        int index = requests.FindIndex(
            request => request.Seat == seat && request.State != 0);

        return index < 0 ? null : requests[index].Room;
    }

    internal void ConsumeReceivedMeetings(int seat)
    {
        int removed = _roomRequests[(int)RoomRequestVector.FutureReceived].RemoveAll(
            request => request.Seat == seat);
        removed += _roomRequests[(int)RoomRequestVector.ActiveReceived].RemoveAll(
            request => request.Seat == seat);
        if (removed != 0)
        {
            Changed = _meetingsChanged = true;
        }
    }

    internal void ClearMeetings(int? seat = null)
    {
        int removed = _roomRequests[(int)RoomRequestVector.FutureSent].RemoveAll(
            request => seat is null || request.Seat == seat);
        removed += _roomRequests[(int)RoomRequestVector.FutureReceived].RemoveAll(
            request => seat is null || request.Seat == seat);
        if (removed > 0)
        {
            Changed = _meetingsChanged = true;
        }
    }

    internal void ClearContact(int seat)
    {
        RemoveDate(seat);
        _outstandingInvitations.RemoveAll(
            entry => entry == seat);
        foreach (var entries in _actions)
        {
            entries.RemoveAll(
                entry => entry.Seat == seat);
        }
        foreach (var entries in _agreements)
        {
            if (entries.RemoveAll(
                entry => entry.Seat == seat) != 0)
            {
                _agreementsChanged = true;
            }
        }
        foreach (var requests in _roomRequests)
        {
            if (requests.RemoveAll(
                entry => entry.Seat == seat || entry.Field08 == seat) != 0)
            {
                _meetingsChanged = true;
            }
        }
        for (int row = 0; row < RemovalSeatRowCount; row++)
        {
            int offset = RemovalFirstSeatRow + (row * ClassSaves.SeatCount + seat) * sizeof(int);
            SetEncounterWord(offset, 0);
        }
        foreach (var entries in _events.Values)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                var entry = entries[index];
                byte[] remaining = entry.Seats.Where(
                    target => target != seat).ToArray();
                var policy = (HistoryPolicy)Flags[entry.Kind];
                if (!policy.HasFlag(HistoryPolicy.RetainSeatsOnRemoval) || remaining.Length == 0)
                {
                    entries.RemoveAt(index);
                }
                else if (remaining.Length != entry.Seats.Length)
                {
                    entries[index] = entry with
                    {
                        Seats = remaining
                    };
                }
            }
        }
        Changed = true;
    }

    internal void RecordAction(
        int target,
        int action,
        int response,
        bool sent)
    {
        var entries = _actions[sent ? 1 : 0];
        var entry = entries.FirstOrDefault(
            entry => entry.Seat == target);
        if (entry is null)
        {
            var actions = new List<StoredAction>();
            entry = new(target, actions);
            entries.Add(entry);
        }
        int index = entry.Actions.FindIndex(
            item => item.Id == action);
        if (index < 0)
        {
            global::System.Collections.Generic.List<global::CampusSocialStatus.StoredAction> receiverActions2 = entry.Actions;
            int computedId4 = action;
            global::CampusActionRecord computedRecord2 = default(CampusActionRecord).Add(response);
            global::CampusSocialStatus.StoredAction computedItem5 = new(computedId4, computedRecord2);
            receiverActions2.Add(computedItem5);
        }
        else
        {
            var updated = entry.Actions[index].Record.Add(response);
            entry.Actions[index] = new(action, updated);
        }

        Changed = true;
    }

    internal void RecordEvent(int type, int value, params int[] seats)
    {
        RecordRuntimeEvent(
            type,
            value,
            0,
            seats);
    }

    // Native history dword8 is copied/accumulated separately from dword4.
    // 51C230 initializes it to 0 on load; 51BDF0 omits it from the save format.
    internal void RecordRuntimeEvent(
        int type,
        int value,
        int runtimeValue,
        params int[] seats)
    {
        if ((uint)type >= Flags.Length)
        {
            return;
        }

        if (!_events.TryGetValue(type, out var entries))
        {
            global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.List<global::CampusSocialEvent>> receiverEvents = _events;
            int computedKey = type;
            global::System.Collections.Generic.List<global::CampusSocialEvent> computedValue = entries = new();
            receiverEvents.Add(computedKey, computedValue);
        }

        int flags = Flags[type];
        byte[] tuple = seats.Select(
            seat => unchecked((byte)seat)).ToArray();
        if ((flags & (int)HistoryPolicy.Clear) != 0)
        {
            entries.Clear();
        }

        int limit = (flags & (int)HistoryPolicy.LimitRoster) != 0 ? MemoryRosterHistoryLimit : (flags & (int)HistoryPolicy.LimitTwo) != 0 ? 2 : int.MaxValue;
        if (entries.Count > limit)
        {
            global::System.Collections.Generic.List<global::CampusSocialEvent> receiverEntries2 = entries;
            int computedCount3 = entries.Count - limit;
            receiverEntries2.RemoveRange(0, computedCount3);
        }

        if ((flags & (int)HistoryPolicy.UnionSeats) != 0 && entries.Count != 0)
        {
            for (int index = 0; index < entries.Count; index++)
            {
                entries[index] = entries[index] with
                {
                    Seats = entries[index].Seats.Union(tuple).ToArray()
                };
            }
        }
        else
        {
            int match = entries.FindIndex(
                entry =>
                {
                    var storedSeats = entry.Seats.AsSpan();

                    return storedSeats.SequenceEqual(tuple);
                });
            if (match >= 0 && (flags & (int)HistoryPolicy.Accumulate) != 0)
            {
                entries[match] = entries[match] with
                {
                    Value = entries[match].Value + value,
                    RuntimeValue = entries[match].RuntimeValue + runtimeValue
                };
            }
            else
            {
                if (match >= 0 && (flags & (int)HistoryPolicy.Replace) != 0)
                {
                    entries.RemoveAt(match);
                }

                int index = entries.FindIndex(
                    entry => entry.Class > 0);
                global::System.Collections.Generic.List<global::CampusSocialEvent> receiverEntries3 = entries;
                int computedIndex3 = index < 0 ? entries.Count : index;
                int computedValue11 = value;
                byte[] computedSeats2 = tuple;
                byte computedKind2 = (byte)type;
                global::CampusSocialEvent computedItem6 = new(
                    computedValue11,
                    0,
                    computedSeats2,
                    computedKind2,
                    runtimeValue);
                receiverEntries3.Insert(computedIndex3, computedItem6);
            }
        }
        Changed = true;
    }

    internal void ConsumeMissedDateGreeting(CampusSocialEvent entry)
    {
        const int missedDateHistory = 22;
        const int consumedRuntimeValue = 1;
        var entries = _events[missedDateHistory];
        int index = entries.FindIndex(
            candidate => ReferenceEquals(candidate, entry));
        entries[index] = entry with
        {
            RuntimeValue = consumedRuntimeValue
        };
    }

    internal void ResolveApology(int initiator, int recipient)
    {
        if (!_events.TryGetValue(22, out var entries))
        {
            return;
        }

        int index = entries.FindLastIndex(
            entry => entry.Matches(initiator, recipient));
        if (index < 0)
        {
            return;
        }

        entries[index] = entries[index] with
        {
            Value = 1
        };
        Changed = true;
    }

    internal void Age(sbyte age)
    {
        foreach (var (type, entries) in _events)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                if (type >= MaxClass.Length || age != MemoryRolloverAge && entries[index].Class >= age)
                {
                    continue;
                }

                if (age > MaxClass[type])
                {
                    entries.RemoveAt(index);
                }
                else
                {
                    entries[index] = entries[index] with
                    {
                        Class = age
                    };
                }

                Changed = true;
            }
        }
        if (age != MemoryRolloverAge)
        {
            return;
        }

        for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
        {
            int offset = seat * sizeof(int);
            int flagOffset = ClassSaves.SeatCount * sizeof(int) + offset;
            int previous = ReadFlag(offset);
            int flag = ReadFlag(flagOffset);
            if (previous == 0 && flag == 0)
            {
                continue;
            }

            var previousField = _activityFlags.AsSpan(offset);
            int agedValue = flag == 0 ? 0 : previous + 1;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(previousField, agedValue);
            var flagField = _activityFlags.AsSpan(flagOffset);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(flagField, 0);
            Changed = _flagsChanged = true;
        }
    }

    internal void Write(BinaryWriter writer, NativeMemberState? original, int version)
    {
        var layout = original?.StatusLayout ?? NativeStatusLayout.Initial(version);
        byte[] computedBytes = original?.Status ?? ClassSaveFile.InitialStatus(version);
        var bytes = WithEncounterStatus(computedBytes, layout);
        CampusSocialEvent.WriteIntVector(writer, _outgoingDates);
        CampusSocialEvent.WriteIntVector(writer, _incomingDates);
        foreach (var entries in _actions)
        {
            writer.Write(entries.Count);
            foreach (var entry in entries)
            {
                writer.Write(entry.Seat);
                writer.Write(entry.Actions.Count);
                foreach (var item in entry.Actions)
                {
                    writer.Write(item.Id);
                    writer.Write(item.Record.Total);
                    writer.Write(item.Record.Acceptances);
                    writer.Write(item.Record.Refusals);
                    writer.Write(item.Record.Ignored);
                }
            }
        }
        int fixedStart = layout.ActionsEnd;
        if (_agreementsChanged)
        {
            foreach (var records in _agreements)
            {
                writer.Write(records.Count);
                foreach (var record in records)
                {
                    writer.Write(record.Seat);
                    writer.Write(record.State);
                    writer.Write(record.Flag);
                }
            }
            fixedStart += _roomRequestsOffset;
        }
        if (_meetingsChanged)
        {
            int requestsStart = layout.ActionsEnd + _roomRequestsOffset;
            var unchangedRequestsPrefix = bytes.AsSpan(fixedStart, requestsStart - fixedStart);
            writer.Write(unchangedRequestsPrefix);
            foreach (var requests in _roomRequests)
            {
                writer.Write(requests.Count);
                foreach (var request in requests)
                {
                    // 0x51FDC0 writes 21 packed bytes from the runtime 24-byte record.
                    writer.Write(request.State);
                    writer.Write(request.Seat);
                    writer.Write(request.Field08);
                    writer.Write(request.Field14);
                    writer.Write(request.Room);
                    writer.Write(request.Field10);
                }
            }
            fixedStart = layout.FixedStart;
        }
        if (_fixedCountersChanged)
        {
            var unchangedCountersPrefix = bytes.AsSpan(fixedStart, layout.FixedStart - fixedStart);
            writer.Write(unchangedCountersPrefix);
            foreach (int counter in _fixedCounters)
            {
                writer.Write(counter);
            }

            fixedStart = layout.FixedStart + sizeof(int) * _fixedCounters.Length;
        }
        if (_flagsChanged)
        {
            int flagsStart = ActivityFlagsOffset(layout);
            var unchangedFlagsPrefix = bytes.AsSpan(fixedStart, flagsStart - fixedStart);
            writer.Write(unchangedFlagsPrefix);
            writer.Write(_activityFlags);
            var unchangedFlagsSuffix = bytes.AsSpan(flagsStart + _activityFlags.Length, layout.HistoryStart - flagsStart - _activityFlags.Length);
            writer.Write(unchangedFlagsSuffix);
        }
        else
        {
            var unchangedHistoryPrefix = bytes.AsSpan(fixedStart, layout.HistoryStart - fixedStart);
            writer.Write(unchangedHistoryPrefix);
        }

        for (int type = 0; type < layout.HistoryTypes; type++)
        {
            if (!_events.TryGetValue(type, out var entries))
            {
                writer.Write(0);
                continue;
            }
            writer.Write(entries.Count);
            foreach (var entry in entries)
            {
                writer.Write(entry.Kind);
                writer.Write(entry.Value);
                writer.Write(entry.Class);
                global::System.IO.BinaryWriter receiverWriter = writer;
                ushort computedValue2 = (ushort)entry.Seats.Length;
                receiverWriter.Write(computedValue2);
                writer.Write(entry.Seats);
            }
        }
    }

    private int ReadFlag(int offset)
    {
        var field = _activityFlags.AsSpan(offset);

        return System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(field);
    }

    private static int ActivityFlagsOffset(NativeStatusLayout layout)
    {
        return layout.FixedStart + MemoryFixedWordsBeforeFlags * sizeof(int) + MemoryFixedBlocksBeforeFlags * MemoryFixedBlockSize;
    }

    private sealed record SeatActions(int Seat, List<StoredAction> Actions);
    private readonly record struct StoredAction(int Id, CampusActionRecord Record);
    private readonly record struct Agreement(int Seat, int State, int Flag);
    private readonly record struct RoomRequest(
        byte State,
        int Seat,
        int Field08,
        int Field14,
        int Room,
        int Field10);
}
