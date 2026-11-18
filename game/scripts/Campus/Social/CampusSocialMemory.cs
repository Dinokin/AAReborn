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

        global::System.Collections.Generic.List<int> loadedTokens = _tokens;
        global::System.Collections.Generic.IEnumerable<int> savedTokens = CampusSocialEvent.ReadIntVector(reader);
        loadedTokens.AddRange(savedTokens);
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
                global::System.Collections.Generic.List<int> tokenBatch = batch;
                int tokenAxis = axis;
                int earnedTokenCount = total / Threshold;
                global::System.Collections.Generic.IEnumerable<int> earnedTokens = Enumerable.Repeat(tokenAxis, earnedTokenCount);
                tokenBatch.AddRange(earnedTokens);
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
            global::System.Collections.Generic.List<int> retainedTokens = _tokens;
            int excessTokenCount = _tokens.Count - Threshold;
            retainedTokens.RemoveRange(0, excessTokenCount);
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

    internal void Write(BinaryWriter writer, int targetSeat)
    {
        writer.Write(targetSeat);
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
    private readonly List<int> _currentTokens = [0, 1, 2, 3, 4, 5, 6, 7, 8];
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
                global::System.Collections.Generic.List<int> baselineTokens = _baseline;
                int excessBaselineTokenCount = _baseline.Count - BaselineTokenCount;
                baselineTokens.RemoveRange(BaselineTokenCount, excessBaselineTokenCount);
            }
        }
        else
        {
            var stream = new MemoryStream(saved, writable: false);
            using var reader = new BinaryReader(stream);
            var currentValues = CampusSocialEvent.ReadIntVector(reader);
            _currentTokens = new(currentValues);
            var baselineValues = CampusSocialEvent.ReadIntVector(reader);
            _baseline = new(baselineValues);
        }
        var currentTokens = _currentTokens;
        var baseline = _baseline;
        var moods = currentTokens.Concat(baseline);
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
        return _currentTokens.Count(
            token => token == axis);
    }

    internal float CurrentAverage(IReadOnlyList<int> weights)
    {
        return _currentTokens.Count == 0 ? 0 :
        (float)_currentTokens.Sum(
            axis => (uint)axis < weights.Count ? weights[axis] : 0) / _currentTokens.Count;
    }

    internal void Apply(ReadOnlySpan<int> points, Func<int> draw)
    {
        var generated = new List<int>();
        for (int axis = 0; axis < MoodAxisCount; axis++)
        {
            if (points[axis] > 0)
            {
                global::System.Collections.Generic.List<int> generatedTokens = generated;
                global::System.Collections.Generic.IEnumerable<int> positivePointTokens = Enumerable.Repeat(axis, points[axis]);
                generatedTokens.AddRange(positivePointTokens);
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
        int addedTokenCount = Math.Min(MoodAxisCount, generated.Count);
        if (generated.Count > MoodAxisCount)
        {
            CampusSocialState.Shuffle(
                generated,
                draw);
            global::System.Collections.Generic.List<int> overflowHistory = _removed;
            global::System.Collections.Generic.IEnumerable<int> overflowTokens = generated.Skip(addedTokenCount);
            overflowHistory.AddRange(overflowTokens);
        }
        int replaced = Math.Min(_currentTokens.Count, addedTokenCount);
        global::System.Collections.Generic.List<int> replacementHistory = _removed;
        global::System.Collections.Generic.IEnumerable<int> replacedTokens = _currentTokens.Take(replaced);
        replacementHistory.AddRange(replacedTokens);
        _currentTokens.RemoveRange(0, replaced);
        global::System.Collections.Generic.List<int> updatedTokens = _currentTokens;
        global::System.Collections.Generic.IEnumerable<int> addedTokens = generated.Take(addedTokenCount);
        updatedTokens.AddRange(addedTokens);
        if (_removed.Count >= RemovedTokenThreshold)
        {
            if (_baseline.Count >= BaselineTokenCount)
            {
                _baseline.RemoveAt(0);
            }

            global::System.Collections.Generic.List<int> baselineTokens = _baseline;
            int replacementBaselineAxis = SelectMode(
                _removed,
                draw);
            baselineTokens.Add(replacementBaselineAxis);
            _removed.Clear();
        }
        var currentTokens = _currentTokens;
        var baseline = _baseline;
        var moods = currentTokens.Concat(baseline);
        Mode = SelectMode(
            moods,
            draw);
    }

    internal void Write(BinaryWriter writer)
    {
        CampusSocialEvent.WriteIntVector(writer, _currentTokens);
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
    int Payload,
    sbyte Class,
    byte[] Seats,
    byte HistoryType,
    int RuntimeValue = 0)
{
    internal bool Matches(int firstSeat, int secondSeat = -1, int thirdSeat = -1)
    {
        return MatchesSeat(0, firstSeat) && MatchesSeat(1, secondSeat) && MatchesSeat(2, thirdSeat);
    }

    private bool MatchesSeat(int seatIndex, int seat)
    {
        return seat < 0 || seatIndex < Seats.Length && Seats[seatIndex] == seat;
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
        foreach (int vectorElement in values)
        {
            writer.Write(vectorElement);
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
        None = 0,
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
    private const int ClubAssessmentKind = 2;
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
        HistoryPolicy.UnionSeats,
    ];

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
        global::System.Collections.Generic.List<int> outgoingDatePartners = _outgoingDates;
        global::System.Collections.Generic.IEnumerable<int> savedOutgoingDatePartners = CampusSocialEvent.ReadIntVector(reader);
        outgoingDatePartners.AddRange(savedOutgoingDatePartners);
        global::System.Collections.Generic.List<int> incomingDatePartners = _incomingDates;
        global::System.Collections.Generic.IEnumerable<int> savedIncomingDatePartners = CampusSocialEvent.ReadIntVector(reader);
        incomingDatePartners.AddRange(savedIncomingDatePartners);
        foreach (var directionActions in _actions)
        {
            int targets = reader.ReadInt32();
            for (int targetIndex = 0; targetIndex < targets; targetIndex++)
            {
                int counterpartSeat = reader.ReadInt32();
                int actionCount = reader.ReadInt32();
                var actions = new List<StoredAction>(actionCount);
                var seatActions = new SeatActions(counterpartSeat, actions);
                directionActions.Add(seatActions);
                for (int actionIndex = 0; actionIndex < actionCount; actionIndex++)
                {
                    int actionId = reader.ReadInt32();
                    global::System.Collections.Generic.List<global::CampusSocialStatus.StoredAction> loadedActions = seatActions.Actions;
                    int storedActionId = actionId;
                    uint totalCount = reader.ReadUInt32();
                    uint acceptanceCount = reader.ReadUInt32();
                    uint refusalCount = reader.ReadUInt32();
                    uint ignoredCount = reader.ReadUInt32();
                    global::CampusActionRecord actionRecord = new(
                        totalCount,
                        acceptanceCount,
                        refusalCount,
                        ignoredCount);
                    global::CampusSocialStatus.StoredAction storedAction = new(storedActionId, actionRecord);
                    loadedActions.Add(storedAction);
                }
            }
        }

        for (int vector = 0; vector < 2; vector++)
        {
            int agreementCount = reader.ReadInt32();
            for (int agreementIndex = 0; agreementIndex < agreementCount; agreementIndex++)
            {
                global::System.Collections.Generic.List<global::CampusSocialStatus.Agreement> agreements = _agreements[vector];
                int agreementSeat = reader.ReadInt32();
                int assessmentKind = reader.ReadInt32();
                int earnedFlag = reader.ReadInt32();
                global::CampusSocialStatus.Agreement agreement = new(agreementSeat, assessmentKind, earnedFlag);
                agreements.Add(agreement);
            }
        }
        _roomRequestsOffset = (int)reader.BaseStream.Position - layout.ActionsEnd;
        for (int vector = 0; vector < _roomRequests.Length; vector++)
        {
            int requestCount = reader.ReadInt32();
            for (int requestIndex = 0; requestIndex < requestCount; requestIndex++)
            {
                byte fulfillmentState = reader.ReadByte();
                int counterpartSeat = reader.ReadInt32();
                int aboutSeat = reader.ReadInt32();
                int actionGroupIndex = reader.ReadInt32();
                int meetingRoom = reader.ReadInt32();
                int savedAction = reader.ReadInt32();
                var request = new RoomRequest(
                    fulfillmentState,
                    counterpartSeat,
                    aboutSeat,
                    actionGroupIndex,
                    meetingRoom,
                    savedAction);
                _roomRequests[vector].Add(request);
                if ((vector & 1) != 0 && request.FulfillmentState == 0)
                {
                    _outstandingInvitations.Add(request.CounterpartSeat);
                }
            }
        }

        reader.BaseStream.Position = layout.FixedStart;
        for (int counterIndex = 0; counterIndex < _fixedCounters.Length; counterIndex++)
        {
            _fixedCounters[counterIndex] = reader.ReadInt32();
        }

        int activityOffset = ActivityFlagsOffset(layout);
        saved.Status.AsSpan(activityOffset, _activityFlags.Length).CopyTo(_activityFlags);
        reader.BaseStream.Position = layout.HistoryStart;
        for (int eventType = 0; eventType < layout.HistoryTypeCount; eventType++)
        {
            int eventCount = reader.ReadInt32();
            if (eventCount == 0)
            {
                continue;
            }

            var events = new List<CampusSocialEvent>(eventCount);
            for (int eventIndex = 0; eventIndex < eventCount; eventIndex++)
            {
                byte eventKind = reader.ReadByte();
                int eventValue = reader.ReadInt32();
                sbyte classification = reader.ReadSByte();
                global::System.Collections.Generic.List<global::CampusSocialEvent> loadedEvents = events;
                int storedValue = eventValue;
                sbyte storedClass = classification;
                global::System.IO.BinaryReader seatReader = reader;
                int seatCount = reader.ReadUInt16();
                byte[] seats = seatReader.ReadBytes(seatCount);
                global::CampusSocialEvent socialEvent = new(
                    storedValue,
                    storedClass,
                    seats,
                    eventKind);
                loadedEvents.Add(socialEvent);
            }
            _events.Add(eventType, events);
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
            record => record.CounterpartSeat == asker && record.AssessmentKind == ClubAssessmentKind);
    }

    internal byte? EncounterAgreement(int vector, int seat)
    {
        return _agreements[vector]
            .Where(
                record => record.CounterpartSeat == seat)
            .Select(
                record => (byte?)unchecked((byte)record.EarnedFlag))
            .FirstOrDefault();
    }

    internal bool HasUnprocessedOutgoingEncounterAgreement(int seat)
    {
        const int outgoingVector = 1;
        var outgoingAgreements = _agreements[outgoingVector];
        bool exists = outgoingAgreements.Any(
            entry => entry.CounterpartSeat == seat);
        bool earned = outgoingAgreements.Any(
            entry => entry.CounterpartSeat == seat && unchecked((byte)entry.EarnedFlag) != 0);

        return exists && !earned;
    }

    internal void ConsumeEncounterAgreements(int seat)
    {
        foreach (var entries in _agreements)
        {
            int index = entries.FindIndex(
                record => record.CounterpartSeat == seat);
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

    private int PairWord(int rowOffset, int seat)
    {
        if ((uint)seat >= ClassSaves.SeatCount)

            return 0;

        int fieldOffset = rowOffset + seat * sizeof(int);

        return EncounterWord(fieldOffset);
    }

    internal int FixedCounter(int index)
    {
        return _fixedCounters[index];
    }

    internal int RomanceCounter(int index)
    {
        int fixedCounterIndex = index + MemoryRomanceCounterOffset;

        return FixedCounter(fixedCounterIndex);
    }

    internal void AddDate(int partnerSeat, bool outgoing)
    {
        var dates = outgoing ? _outgoingDates : _incomingDates;
        if (dates.Contains(partnerSeat))
        {
            return;
        }

        dates.Add(partnerSeat);
        Changed = true;
    }

    internal void RemoveDate(int partnerSeat)
    {
        int removed = _outgoingDates.RemoveAll(
            seat => seat == partnerSeat) + _incomingDates.RemoveAll(
                seat => seat == partnerSeat);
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
        int fixedCounterIndex = index + MemoryRomanceCounterOffset;
        IncrementFixedCounter(fixedCounterIndex);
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

    internal IEnumerable<CampusSocialEvent> Events(int eventType)
    {
        return _events.TryGetValue(eventType, out var entries) ? entries : [];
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
            request => request.FulfillmentState == 0 && request.MeetingRoom == room);
    }

    internal IEnumerable<CampusPendingMeeting> IncomingMeetings
    {
        get
        {
            return _roomRequests[(int)RoomRequestVector.FutureReceived].Where(
                request => request.FulfillmentState == 0 && request.MeetingRoom >= 0)
            .Select(
                request => new CampusPendingMeeting(request.CounterpartSeat, request.MeetingRoom));
        }
    }

    internal CampusActionRecord ActionHistory(int targetSeat, int actionId, bool sent)
    {
        return _actions[sent ? 1 : 0].FirstOrDefault(
            entry => entry.CounterpartSeat == targetSeat)?.Actions
            .FirstOrDefault(
                item => item.ActionId == actionId).Counts ?? default;
    }

    internal void RecordMeeting(
        int seat,
        int room,
        bool sent,
        int actionGroupIndex = 0,
        int savedAction = -1,
        int aboutSeat = -1)
    {
        //51AAC0/51A2A0 update an existing counterpart without reviving its state.
        var requests = _roomRequests[sent ? (int)RoomRequestVector.FutureSent : (int)RoomRequestVector.FutureReceived];
        int index = requests.FindIndex(
            request => request.CounterpartSeat == seat);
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
            MeetingRoom = room
        };
        if (sent)
        {
            updated = updated with
            {
                AboutSeat = aboutSeat,
                ActionGroupIndex = actionGroupIndex,
                SavedAction = savedAction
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
            request => request.CounterpartSeat == seat && request.FulfillmentState == 0);
        if (index < 0 || requests[index].MeetingRoom != room)
        {
            return false;
        }
        requests[index] = requests[index] with
        {
            FulfillmentState = 1
        };
        Changed = true;
        _meetingsChanged = true;

        return true;
    }

    internal int? CompletedIncomingMeetingRoom(int seat)
    {
        var requests = _roomRequests[(int)RoomRequestVector.ActiveReceived];
        int index = requests.FindIndex(
            request => request.CounterpartSeat == seat && request.FulfillmentState != 0);

        return index < 0 ? null : requests[index].MeetingRoom;
    }

    internal void ConsumeReceivedMeetings(int seat)
    {
        int removed = _roomRequests[(int)RoomRequestVector.FutureReceived].RemoveAll(
            request => request.CounterpartSeat == seat);
        removed += _roomRequests[(int)RoomRequestVector.ActiveReceived].RemoveAll(
            request => request.CounterpartSeat == seat);
        if (removed != 0)
        {
            Changed = _meetingsChanged = true;
        }
    }

    internal void ClearMeetings(int? seat = null)
    {
        int removed = _roomRequests[(int)RoomRequestVector.FutureSent].RemoveAll(
            request => seat is null || request.CounterpartSeat == seat);
        removed += _roomRequests[(int)RoomRequestVector.FutureReceived].RemoveAll(
            request => seat is null || request.CounterpartSeat == seat);
        if (removed > 0)
        {
            Changed = _meetingsChanged = true;
        }
    }

    internal void ClearContact(int seat)
    {
        RemoveDate(seat);
        _outstandingInvitations.RemoveAll(
            invitedSeat => invitedSeat == seat);
        foreach (var entries in _actions)
        {
            entries.RemoveAll(
                entry => entry.CounterpartSeat == seat);
        }
        foreach (var entries in _agreements)
        {
            if (entries.RemoveAll(
                entry => entry.CounterpartSeat == seat) != 0)
            {
                _agreementsChanged = true;
            }
        }
        foreach (var requests in _roomRequests)
        {
            if (requests.RemoveAll(
                entry => entry.CounterpartSeat == seat || entry.AboutSeat == seat) != 0)
            {
                _meetingsChanged = true;
            }
        }
        for (int row = 0; row < RemovalSeatRowCount; row++)
        {
            int seatWordOffset = RemovalFirstSeatRow + (row * ClassSaves.SeatCount + seat) * sizeof(int);
            SetEncounterWord(seatWordOffset, 0);
        }
        foreach (var entries in _events.Values)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                var entry = entries[index];
                byte[] remaining = entry.Seats.Where(
                    participantSeat => participantSeat != seat).ToArray();
                var policy = HistoryPolicies[entry.HistoryType];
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
        int targetSeat,
        int actionId,
        int response,
        bool sent)
    {
        var directionActions = _actions[sent ? 1 : 0];
        var seatActions = directionActions.FirstOrDefault(
            entry => entry.CounterpartSeat == targetSeat);
        if (seatActions is null)
        {
            var actions = new List<StoredAction>();
            seatActions = new(targetSeat, actions);
            directionActions.Add(seatActions);
        }
        int index = seatActions.Actions.FindIndex(
            item => item.ActionId == actionId);
        if (index < 0)
        {
            global::System.Collections.Generic.List<global::CampusSocialStatus.StoredAction> recordedActions = seatActions.Actions;
            int storedActionId = actionId;
            global::CampusActionRecord initialCounts = default(CampusActionRecord).Add(response);
            global::CampusSocialStatus.StoredAction storedAction = new(storedActionId, initialCounts);
            recordedActions.Add(storedAction);
        }
        else
        {
            var updated = seatActions.Actions[index].Counts.Add(response);
            seatActions.Actions[index] = new(actionId, updated);
        }

        Changed = true;
    }

    internal void RecordEvent(int eventType, int eventPayload, params int[] seats)
    {
        RecordRuntimeEvent(
            eventType,
            eventPayload,
            0,
            seats);
    }

    // Native history dword8 is copied/accumulated separately from dword4.
    // 51C230 initializes it to 0 on load; 51BDF0 omits it from the save format.
    internal void RecordRuntimeEvent(
        int eventType,
        int eventPayload,
        int runtimeValue,
        params int[] seats)
    {
        if ((uint)eventType >= HistoryPolicies.Length)
        {
            return;
        }

        if (!_events.TryGetValue(eventType, out var events))
        {
            global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.List<global::CampusSocialEvent>> eventHistory = _events;
            int eventTypeKey = eventType;
            global::System.Collections.Generic.List<global::CampusSocialEvent> newEvents = events = new();
            eventHistory.Add(eventTypeKey, newEvents);
        }

        HistoryPolicy historyPolicy = HistoryPolicies[eventType];
        byte[] tuple = seats.Select(
            seat => unchecked((byte)seat)).ToArray();
        if ((historyPolicy & HistoryPolicy.Clear) != HistoryPolicy.None)
        {
            events.Clear();
        }

        int historyLimit = (historyPolicy & HistoryPolicy.LimitRoster) != HistoryPolicy.None ? MemoryRosterHistoryLimit : (historyPolicy & HistoryPolicy.LimitTwo) != HistoryPolicy.None ? 2 : int.MaxValue;
        if (events.Count > historyLimit)
        {
            global::System.Collections.Generic.List<global::CampusSocialEvent> trimmedEvents = events;
            int excessEventCount = events.Count - historyLimit;
            trimmedEvents.RemoveRange(0, excessEventCount);
        }

        if ((historyPolicy & HistoryPolicy.UnionSeats) != HistoryPolicy.None && events.Count != 0)
        {
            for (int index = 0; index < events.Count; index++)
            {
                events[index] = events[index] with
                {
                    Seats = events[index].Seats.Union(tuple).ToArray()
                };
            }
        }
        else
        {
            int match = events.FindIndex(
                entry =>
                {
                    var storedSeats = entry.Seats.AsSpan();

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
                {
                    events.RemoveAt(match);
                }

                int firstAgedEventIndex = events.FindIndex(
                    entry => entry.Class > 0);
                global::System.Collections.Generic.List<global::CampusSocialEvent> insertionEvents = events;
                int insertionIndex = firstAgedEventIndex < 0 ? events.Count : firstAgedEventIndex;
                int storedValue = eventPayload;
                byte[] storedSeats = tuple;
                byte eventKind = (byte)eventType;
                global::CampusSocialEvent socialEvent = new(
                    storedValue,
                    0,
                    storedSeats,
                    eventKind,
                    runtimeValue);
                insertionEvents.Insert(insertionIndex, socialEvent);
            }
        }
        Changed = true;
    }

    internal void ConsumeMissedDateGreeting(CampusSocialEvent entry)
    {
        const int missedDateHistory = 22;
        const int consumedRuntimeValue = 1;
        var missedDateEvents = _events[missedDateHistory];
        int index = missedDateEvents.FindIndex(
            candidate => ReferenceEquals(candidate, entry));
        missedDateEvents[index] = entry with
        {
            RuntimeValue = consumedRuntimeValue
        };
    }

    internal void ResolveApology(int initiator, int recipient)
    {
        if (!_events.TryGetValue(22, out var missedDateEvents))
        {
            return;
        }

        int index = missedDateEvents.FindLastIndex(
            entry => entry.Matches(initiator, recipient));
        if (index < 0)
        {
            return;
        }

        missedDateEvents[index] = missedDateEvents[index] with
        {
            Payload = 1
        };
        Changed = true;
    }

    internal void Age(sbyte age)
    {
        foreach (var (eventType, entries) in _events)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                if (eventType >= MaxClass.Length || age != MemoryRolloverAge && entries[index].Class >= age)
                {
                    continue;
                }

                if (age > MaxClass[eventType])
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
            int counterOffset = seat * sizeof(int);
            int flagOffset = ClassSaves.SeatCount * sizeof(int) + counterOffset;
            int previousCount = ReadFlag(counterOffset);
            int activityFlag = ReadFlag(flagOffset);
            if (previousCount == 0 && activityFlag == 0)
            {
                continue;
            }

            var previousField = _activityFlags.AsSpan(counterOffset);
            int agedValue = activityFlag == 0 ? 0 : previousCount + 1;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(previousField, agedValue);
            var flagField = _activityFlags.AsSpan(flagOffset);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(flagField, 0);
            Changed = _flagsChanged = true;
        }
    }

    internal void Write(BinaryWriter writer, NativeMemberState? original, int version)
    {
        var layout = original?.StatusLayout ?? NativeStatusLayout.Initial(version);
        byte[] baseStatusBytes = original?.Status ?? ClassSaveFile.InitialStatus(version);
        var statusBytes = WithEncounterStatus(baseStatusBytes, layout);
        CampusSocialEvent.WriteIntVector(writer, _outgoingDates);
        CampusSocialEvent.WriteIntVector(writer, _incomingDates);
        foreach (var directionActions in _actions)
        {
            writer.Write(directionActions.Count);
            foreach (var seatActions in directionActions)
            {
                writer.Write(seatActions.CounterpartSeat);
                writer.Write(seatActions.Actions.Count);
                foreach (var storedAction in seatActions.Actions)
                {
                    writer.Write(storedAction.ActionId);
                    writer.Write(storedAction.Counts.Total);
                    writer.Write(storedAction.Counts.Acceptances);
                    writer.Write(storedAction.Counts.Refusals);
                    writer.Write(storedAction.Counts.Ignored);
                }
            }
        }
        int fixedStart = layout.ActionsEnd;
        if (_agreementsChanged)
        {
            foreach (var agreements in _agreements)
            {
                writer.Write(agreements.Count);
                foreach (var record in agreements)
                {
                    writer.Write(record.CounterpartSeat);
                    writer.Write(record.AssessmentKind);
                    writer.Write(record.EarnedFlag);
                }
            }
            fixedStart += _roomRequestsOffset;
        }
        if (_meetingsChanged)
        {
            int requestsStart = layout.ActionsEnd + _roomRequestsOffset;
            var unchangedRequestsPrefix = statusBytes.AsSpan(fixedStart, requestsStart - fixedStart);
            writer.Write(unchangedRequestsPrefix);
            foreach (var requests in _roomRequests)
            {
                writer.Write(requests.Count);
                foreach (var request in requests)
                {
                    // 0x51FDC0 writes 21 packed bytes from the runtime 24-byte record.
                    writer.Write(request.FulfillmentState);
                    writer.Write(request.CounterpartSeat);
                    writer.Write(request.AboutSeat);
                    writer.Write(request.ActionGroupIndex);
                    writer.Write(request.MeetingRoom);
                    writer.Write(request.SavedAction);
                }
            }
            fixedStart = layout.FixedStart;
        }
        if (_fixedCountersChanged)
        {
            var unchangedCountersPrefix = statusBytes.AsSpan(fixedStart, layout.FixedStart - fixedStart);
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
            var unchangedFlagsPrefix = statusBytes.AsSpan(fixedStart, flagsStart - fixedStart);
            writer.Write(unchangedFlagsPrefix);
            writer.Write(_activityFlags);
            var unchangedFlagsSuffix = statusBytes.AsSpan(flagsStart + _activityFlags.Length, layout.HistoryStart - flagsStart - _activityFlags.Length);
            writer.Write(unchangedFlagsSuffix);
        }
        else
        {
            var unchangedHistoryPrefix = statusBytes.AsSpan(fixedStart, layout.HistoryStart - fixedStart);
            writer.Write(unchangedHistoryPrefix);
        }

        for (int eventType = 0; eventType < layout.HistoryTypeCount; eventType++)
        {
            if (!_events.TryGetValue(eventType, out var entries))
            {
                writer.Write(0);
                continue;
            }
            writer.Write(entries.Count);
            foreach (var entry in entries)
            {
                writer.Write(entry.HistoryType);
                writer.Write(entry.Payload);
                writer.Write(entry.Class);
                global::System.IO.BinaryWriter seatCountWriter = writer;
                ushort seatCount = (ushort)entry.Seats.Length;
                seatCountWriter.Write(seatCount);
                writer.Write(entry.Seats);
            }
        }
    }

    private int ReadFlag(int offset)
    {
        var flagBytes = _activityFlags.AsSpan(offset);

        return System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(flagBytes);
    }

    private static int ActivityFlagsOffset(NativeStatusLayout layout)
    {
        return layout.FixedStart + MemoryFixedWordsBeforeFlags * sizeof(int) + MemoryFixedBlocksBeforeFlags * MemoryFixedBlockSize;
    }

    private sealed record SeatActions(int CounterpartSeat, List<StoredAction> Actions);
    private readonly record struct StoredAction(int ActionId, CampusActionRecord Counts);
    private readonly record struct Agreement(int CounterpartSeat, int AssessmentKind, int EarnedFlag);
    private readonly record struct RoomRequest(
        byte FulfillmentState,
        int CounterpartSeat,
        int AboutSeat,
        int ActionGroupIndex,
        int MeetingRoom,
        int SavedAction);
}
