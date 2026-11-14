internal sealed class CampusSocialRelation
{
    private const int Threshold = 30;
    private readonly List<int> _tokens = new();
    private readonly int[] _pending = new int[4];
    private int[] _tiedAxes = [];
    private int _maxCount;

    internal CampusSocialRelation(byte[]? saved)
    {
        if (saved is null)
        {
            return;
        }

        using var reader = new BinaryReader(new MemoryStream(saved, writable: false));
        reader.ReadInt32(); // Target seat is the dictionary key.
        for (int axis = 0; axis < 4; axis++)
        {
            _pending[axis] = reader.ReadInt32();
        }

        _tokens.AddRange(CampusSocialEvent.ReadIntVector(reader));
        for (int axis = 0; axis < 4; axis++)
        {
            Counts[axis] = reader.ReadInt32();
        }

        for (int axis = 0; axis < 4; axis++)
        {
            Levels[axis] = reader.ReadInt32();
        }

        _tiedAxes = CampusSocialEvent.ReadIntVector(reader);
        _maxCount = reader.ReadInt32();
    }

    internal int[] Counts
    {
        get;
    } = new int[4];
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
        for (int axis = 0; axis < 4; axis++)
        {
            int total = _pending[axis] + points[axis];
            if (total >= Threshold)
            {
                batch.AddRange(Enumerable.Repeat(axis, total / Threshold));
                total %= Threshold;
            }
            _pending[axis] = total;
        }
        if (batch.Count == 0)
        {
            return;
        }

        CampusSocialState.Shuffle(batch, draw);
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
            _tokens.RemoveRange(0, _tokens.Count - Threshold);
        }

        Array.Clear(Counts);
        foreach (int token in _tokens)
        {
            if ((uint)token < 4)
            {
                Counts[token]++;
            }
        }

        for (int axis = 0; axis < 4; axis++)
        {
            Levels[axis] = Counts[axis] switch
            {
                >= 21 => 0,
                >= 11 => 1,
                _ => 2
            };
        }

        _maxCount = Counts.Max();
        _tiedAxes = Enumerable.Range(0, 4)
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
    private static readonly (int Trait, int Axis)[] BaselineTraits =
        [(9, 0), (10, 1), (11, 2), (12, 4), (13, 6), (14, 7), (15, 8), (17, 5), (18, 3)];
    private readonly List<int> _current = new(Enumerable.Range(0, 9));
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
                    _baseline.AddRange([axis, axis]);
                }
            }

            if (_baseline.Count == 0)
            {
                _baseline.AddRange([8, 8, 8]);
            }
            else if (_baseline.Count == 2)
            {
                _baseline.Add(_baseline[0]);
            }
            else
            {
                CampusSocialState.Shuffle(_baseline, CampusSocialState.Draw);
                _baseline.RemoveRange(3, _baseline.Count - 3);
            }
        }
        else
        {
            using var reader = new BinaryReader(new MemoryStream(saved, writable: false));
            _current = new(CampusSocialEvent.ReadIntVector(reader));
            _baseline = new(CampusSocialEvent.ReadIntVector(reader));
        }
        Mode = SelectMode(_current.Concat(_baseline), CampusSocialState.Draw);
    }

    internal int Mode
    {
        get; private set;
    }
    internal bool Changed
    {
        get; private set;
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
        for (int axis = 0; axis < 9; axis++)
        {
            if (points[axis] > 0)
            {
                generated.AddRange(Enumerable.Repeat(axis, points[axis]));
            }
        }

        if (generated.Count == 0)
        {
            return;
        }

        Changed = true;
        CampusSocialState.Shuffle(generated, draw);
        int count = Math.Min(9, generated.Count);
        if (generated.Count > 9)
        {
            CampusSocialState.Shuffle(generated, draw);
            _removed.AddRange(generated.Skip(count));
        }
        int replaced = Math.Min(_current.Count, count);
        _removed.AddRange(_current.Take(replaced));
        _current.RemoveRange(0, replaced);
        _current.AddRange(generated.Take(count));
        if (_removed.Count >= 100)
        {
            if (_baseline.Count >= 3)
            {
                _baseline.RemoveAt(0);
            }

            _baseline.Add(SelectMode(_removed, draw));
            _removed.Clear();
        }
        Mode = SelectMode(_current.Concat(_baseline), draw);
    }

    internal void Write(BinaryWriter writer)
    {
        CampusSocialEvent.WriteIntVector(writer, _current);
        CampusSocialEvent.WriteIntVector(writer, _baseline);
    }

    private static int SelectMode(IEnumerable<int> tokens, Func<int> draw)
    {
        var counts = new int[9];
        foreach (int token in tokens)
        {
            if ((uint)token < 9)
            {
                counts[token]++;
            }
        }

        int maximum = counts.Max();
        if (maximum == 0)
        {
            return 8;
        }

        var tied = Enumerable.Range(0, 9)
            .Where(
                axis => counts[axis] == maximum)
            .ToArray();
        CampusSocialState.Shuffle(tied, draw);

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
        return response switch
        {
            0 => this with
            {
                Total = Total + 1,
                Refusals = Refusals + 1
            },
            1 => this with
            {
                Total = Total + 1,
                Acceptances = Acceptances + 1
            },
            _ => this with
            {
                Total = Total + 1,
                Ignored = Ignored + 1
            },
        };
    }
}

internal sealed partial class CampusSocialStatus
{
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
    private readonly byte[] _activityFlags = new byte[ClassSaves.SeatCount * 8];
    private readonly List<Agreement>[] _agreements = [new(), new()];
    private readonly NativeMemberState? _original;
    private bool _agreementsChanged;
    private readonly int[] _fixedCounters = new int[5];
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
        using var reader = new BinaryReader(new MemoryStream(saved.Status, writable: false));
        _outgoingDates.AddRange(CampusSocialEvent.ReadIntVector(reader));
        _incomingDates.AddRange(CampusSocialEvent.ReadIntVector(reader));
        foreach (var entries in _actions)
        {
            int targets = reader.ReadInt32();
            for (int target = 0; target < targets; target++)
            {
                int seat = reader.ReadInt32(), count = reader.ReadInt32();
                var entry = new SeatActions(seat, new(count));
                entries.Add(entry);
                for (int action = 0; action < count; action++)
                {
                    int id = reader.ReadInt32();
                    entry.Actions.Add(new(id, new(
                        reader.ReadUInt32(),
                        reader.ReadUInt32(),
                        reader.ReadUInt32(),
                        reader.ReadUInt32())));
                }
            }
        }

        for (int vector = 0; vector < 2; vector++)
        {
            int count = reader.ReadInt32();
            for (int index = 0; index < count; index++)
            {
                _agreements[vector].Add(new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
            }
        }
        _roomRequestsOffset = (int)reader.BaseStream.Position - layout.ActionsEnd;
        for (int vector = 0; vector < _roomRequests.Length; vector++)
        {
            int count = reader.ReadInt32();
            for (int index = 0; index < count; index++)
            {
                var request = new RoomRequest(
                    reader.ReadByte(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32());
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

        saved.Status.AsSpan(ActivityFlagsOffset(layout), _activityFlags.Length).CopyTo(_activityFlags);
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
                entries.Add(new(
                    value,
                    classification,
                    reader.ReadBytes(reader.ReadUInt16()),
                    kind));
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
            record => record.Seat == asker && record.State == 2);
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
        return PairWord(0x334, seat);
    }

    internal int PairContactCount(int seat)
    {
        return PairWord(0x2d0, seat);
    }

    internal bool PairEncounterFlag(int seat)
    {
        return PairWord(0x71c, seat) != 0;
    }

    private int PairWord(int offset, int seat)
    {
        return (uint)seat < ClassSaves.SeatCount ? EncounterWord(offset + seat * sizeof(int)) : 0;
    }

    internal int FixedCounter(int index)
    {
        return _fixedCounters[index];
    }

    internal int RomanceCounter(int index)
    {
        return FixedCounter(index + 3);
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
        IncrementFixedCounter(index + 3);
    }

    internal void IncrementFixedCounter(int index)
    {
        // Native victory, skipping and romance writers cap their respective counters at 9999.
        _fixedCounters[index] = (int)Math.Min(unchecked((uint)(_fixedCounters[index] + 1)), 9999u);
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
        return (uint)seat < ClassSaves.SeatCount &&
            ReadFlag(ClassSaves.SeatCount * 4 + seat * 4) != 0;
    }

    internal bool HasMeetings
    {
        get
        {
            return _roomRequests[0].Count != 0 || _roomRequests[2].Count != 0;
        }
    }

    internal bool HasNpcRoomReservation(int room)
    {
        return _roomRequests[1].Any(
            request => request.State == 0 && request.Room == room);
    }

    internal IEnumerable<(int Requester, int Room)> IncomingMeetings
    {
        get
        {
            return _roomRequests[2].Where(
                request => request.State == 0 && request.Room >= 0)
            .Select(
                request => (request.Seat, request.Room));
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
        var requests = _roomRequests[sent ? 0 : 2];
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
        int vector = 3;
        if (sent)
        {
            vector = 1;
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

    internal void ClearMeetings(int? seat = null)
    {
        int removed = _roomRequests[0].RemoveAll(
            request => seat is null || request.Seat == seat);
        removed += _roomRequests[2].RemoveAll(
            request => seat is null || request.Seat == seat);
        if (removed > 0)
        {
            Changed = _meetingsChanged = true;
        }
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
            entry = new(target, new());
            entries.Add(entry);
        }
        int index = entry.Actions.FindIndex(
            item => item.Id == action);
        if (index < 0)
        {
            entry.Actions.Add(new(action, default(CampusActionRecord).Add(response)));
        }
        else
        {
            entry.Actions[index] = new(action, entry.Actions[index].Record.Add(response));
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
            _events.Add(type, entries = new());
        }

        int flags = Flags[type];
        byte[] tuple = seats.Select(
            seat => unchecked((byte)seat)).ToArray();
        if ((flags & 1) != 0)
        {
            entries.Clear();
        }

        int limit = (flags & 4) != 0 ? 24 : (flags & 2) != 0 ? 2 : int.MaxValue;
        if (entries.Count > limit)
        {
            entries.RemoveRange(0, entries.Count - limit);
        }

        if ((flags & 8) != 0 && entries.Count != 0)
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
                entry => entry.Seats.AsSpan().SequenceEqual(tuple));
            if (match >= 0 && (flags & 16) != 0)
            {
                entries[match] = entries[match] with
                {
                    Value = entries[match].Value + value,
                    RuntimeValue = entries[match].RuntimeValue + runtimeValue
                };
            }
            else
            {
                if (match >= 0 && (flags & 32) != 0)
                {
                    entries.RemoveAt(match);
                }

                int index = entries.FindIndex(
                    entry => entry.Class > 0);
                entries.Insert(index < 0 ? entries.Count : index, new(
                    value,
                    0,
                    tuple,
                    (byte)type,
                    runtimeValue));
            }
        }
        Changed = true;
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
                if (type >= MaxClass.Length || age != 3 && entries[index].Class >= age)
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
        if (age != 3)
        {
            return;
        }

        for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
        {
            int offset = seat * 4;
            int flagOffset = ClassSaves.SeatCount * 4 + offset;
            int previous = ReadFlag(offset), flag = ReadFlag(flagOffset);
            if (previous == 0 && flag == 0)
            {
                continue;
            }

            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(_activityFlags.AsSpan(offset), flag == 0 ? 0 : previous + 1);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(_activityFlags.AsSpan(flagOffset), 0);
            Changed = _flagsChanged = true;
        }
    }

    internal void Write(BinaryWriter writer, NativeMemberState? original, int version)
    {
        var layout = original?.StatusLayout ?? NativeStatusLayout.Initial(version);
        var bytes = WithEncounterStatus(original?.Status ?? ClassSaveFile.InitialStatus(version), layout);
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
            writer.Write(bytes.AsSpan(fixedStart, requestsStart - fixedStart));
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
            writer.Write(bytes.AsSpan(fixedStart, layout.FixedStart - fixedStart));
            foreach (int counter in _fixedCounters)
            {
                writer.Write(counter);
            }

            fixedStart = layout.FixedStart + sizeof(int) * _fixedCounters.Length;
        }
        if (_flagsChanged)
        {
            int flagsStart = ActivityFlagsOffset(layout);
            writer.Write(bytes.AsSpan(fixedStart, flagsStart - fixedStart));
            writer.Write(_activityFlags);
            writer.Write(bytes.AsSpan(flagsStart + _activityFlags.Length, layout.HistoryStart - flagsStart - _activityFlags.Length));
        }
        else
        {
            writer.Write(bytes.AsSpan(fixedStart, layout.HistoryStart - fixedStart));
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
                writer.Write((ushort)entry.Seats.Length);
                writer.Write(entry.Seats);
            }
        }
    }

    private int ReadFlag(int offset)
    {
        return System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(_activityFlags.AsSpan(offset));
    }

    private static int ActivityFlagsOffset(NativeStatusLayout layout)
    {
        return layout.FixedStart + 12 * 4 + 3 * 32;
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
