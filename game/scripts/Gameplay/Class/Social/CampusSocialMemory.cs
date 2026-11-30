using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusPendingMeeting(int Requester, int Room);
internal readonly record struct CampusDirectedPair(int Owner, int Target);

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
    private CampusSocialRelation? _planningCopy;

    internal CampusSocialRelation(RelationProgress? saved)
    {
        if (saved is null)
            return;

        saved.PendingPoints.CopyTo(_pending, 0);
        _tokens.AddRange(saved.Tokens);
        saved.Counts.CopyTo(Counts, 0);
        saved.Levels.CopyTo(Levels, 0);
        _tiedAxes = (int[])saved.TiedAxes.Clone();
        _maxCount = saved.MaxCount;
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

    internal int Points(int axis)
    {
        return _pending[axis] + Counts[axis] * Threshold;
    }

    internal void ResetPoints()
    {
        _planningCopy = null;
        _tokens.Clear();
        _tiedAxes = [];
        _maxCount = 0;
        Array.Clear(_pending);
        Array.Clear(Counts);
        Array.Fill(Levels, 2);
        Changed = true;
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

        _planningCopy = null;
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

        CampusRandom.Shuffle(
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

    internal CampusSocialRelation CaptureForPlanning()
    {
        return _planningCopy ??= new CampusSocialRelation(this);
    }

    private CampusSocialRelation(CampusSocialRelation source)
    {
        source._pending.CopyTo(_pending, 0);
        _tokens.AddRange(source._tokens);
        source.Counts.CopyTo(Counts, 0);
        source.Levels.CopyTo(Levels, 0);
        _tiedAxes = source._tiedAxes;
        _maxCount = source._maxCount;
        Changed = source.Changed;
    }

    internal RelationProgress Snapshot()
    {
        return new((int[])_pending.Clone(), _tokens.ToArray(), (int[])Counts.Clone(), (int[])Levels.Clone())
        {
            TiedAxes = (int[])_tiedAxes.Clone(),
            MaxCount = _maxCount
        };
    }

    internal void RestoreChanged(bool changed)
    {
        Changed = changed;
        _planningCopy = null;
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

    internal CampusSocialMood(CampusSocialState.Actor actor, MoodProgress? saved)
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
                CampusRandom.Shuffle(
                    _baseline,
                    CampusSocialState.Draw);
                global::System.Collections.Generic.List<int> baselineTokens = _baseline;
                int excessBaselineTokenCount = _baseline.Count - BaselineTokenCount;
                baselineTokens.RemoveRange(BaselineTokenCount, excessBaselineTokenCount);
            }
        }
        else
        {
            _currentTokens = new(saved.Current);
            _baseline = new(saved.Baseline);
        }
        var currentTokens = _currentTokens;
        var baseline = _baseline;
        var moods = currentTokens.Concat(baseline);
        Mode = SelectMode(
            moods,
            CampusSocialState.Draw);
    }

    internal CampusSocialMood(CampusSocialMood source)
    {
        Mode = source.Mode;
        _currentTokens = [.. source._currentTokens];
        _baseline = [.. source._baseline];
        _removed = [.. source._removed];
    }

    internal int Mode
    {
        get; private set;
    }
    internal bool Changed
    {
        get; private set;
    }

    internal void AppendCurrentMood(int axis, int strength)
    {
        if ((uint)axis >= MoodAxisCount)
            return;

        int replaced = Math.Clamp(strength, 0, Math.Min(MoodAxisCount, _currentTokens.Count));
        if (replaced == 0)
            return;

        _currentTokens.RemoveRange(0, replaced);
        for (int index = 0; index < replaced; index++)
            _currentTokens.Add(axis);

        Changed = true;
    }

    internal void ReplaceCurrentMood(int source, int replacement, int count)
    {
        if ((uint)source >= MoodAxisCount || (uint)replacement >= MoodAxisCount)
            return;

        for (int index = _currentTokens.Count - 1; index >= 0 && count > 0; index--)
        {
            if (_currentTokens[index] != source)
                continue;

            _currentTokens[index] = replacement;
            count--;
            Changed = true;
        }
    }

    internal int ModuleStrength(int axis)
    {
        // AAU builds twelve tokens but indexes the first nine modulo nine, counting the first three twice.
        int current = CurrentCount(axis);
        for (int index = 0; index < Math.Min(BaselineTokenCount, _currentTokens.Count); index++)
            if (_currentTokens[index] == axis)
                current++;

        return current;
    }

    internal int StrongestModuleMood()
    {
        int strongest = 0;
        int maximum = ModuleStrength(strongest);
        for (int axis = 1; axis < MoodAxisCount; axis++)
        {
            int strength = ModuleStrength(axis);
            if (strength <= maximum)
                continue;

            strongest = axis;
            maximum = strength;
        }

        return strongest;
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
        CampusRandom.Shuffle(
            generated,
            draw);
        int addedTokenCount = Math.Min(MoodAxisCount, generated.Count);
        if (generated.Count > MoodAxisCount)
        {
            CampusRandom.Shuffle(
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

    internal MoodProgress Snapshot()
    {
        return new(_currentTokens.ToArray(), _baseline.ToArray());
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
        CampusRandom.Shuffle(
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

    private const int ActivityWordRows = 2;
    private const int MemoryFixedCounterCount = 5;
    private const int MemoryRomanceCounterOffset = 3;
    private const uint MemoryCounterMaximum = 9999u;
    private const int ClubAssessmentKind = 2;
    private const int MemoryRosterHistoryLimit = 24;
    private const int MemoryRolloverAge = 3;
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
    private readonly List<int> _outgoingDates = new();
    private readonly List<int> _incomingDates = new();
    private readonly List<RoomRequest>[] _roomRequests = [new(), new(), new(), new()];
    private readonly int[] _activityWords = new int[GameSession.SeatCount * ActivityWordRows];
    private readonly List<Agreement>[] _agreements = [new(), new()];
    private readonly int[] _fixedCounters = new int[MemoryFixedCounterCount];

    internal bool Changed
    {
        get;
        private set
        {
            field = value;
            _planningCopy = null;
        }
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
            Changed = true;
        }
    }

    internal int PairEncounterCount(int seat)
    {
        return (uint)seat < GameSession.SeatCount ? EncounterCounter(EncounterCounterKind.PairEncounters, seat) : 0;
    }

    internal int PairContactCount(int seat)
    {
        return (uint)seat < GameSession.SeatCount ? ActivityWord(CampusActivityWord.Contacts, seat) : 0;
    }

    internal bool PairEncounterFlag(int seat)
    {
        return (uint)seat < GameSession.SeatCount && EncounterCounter(EncounterCounterKind.OwnerRouteFlags, seat) != 0;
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
        Changed = true;
    }

    internal IEnumerable<int> OtherInvitations(int excludingSeat)
    {
        foreach (var request in _roomRequests[(int)RoomRequestVector.ActiveSent].Concat(_roomRequests[(int)RoomRequestVector.ActiveReceived]))
        {
            if (request.FulfillmentState == 0 && request.CounterpartSeat != excludingSeat)
                yield return request.CounterpartSeat;
        }
    }

    internal IEnumerable<CampusSocialEvent> Events(int eventType)
    {
        return _events.TryGetValue(eventType, out var entries) ? entries : [];
    }

    internal bool HasSeatFlag(int seat)
    {
        return (uint)seat < GameSession.SeatCount && ActivityWord(CampusActivityWord.Contacts, seat) != 0;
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

    }

    internal CampusDeferredCommand? ActiveMeetingCommand(int seat, bool normalizeRequest = true)
    {
        int index = FindActiveOutgoingMeeting(seat);
        if (index < 0)
            return null;

        var requests = _roomRequests[(int)RoomRequestVector.ActiveSent];
        var request = requests[index];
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
                Changed = true;
            }
        }

        return new(request.SavedAction, request.AboutSeat >= 0 ? request.AboutSeat : null, request.ActionGroupIndex);
    }

    private int FindActiveOutgoingMeeting(int seat)
    {
        return _roomRequests[(int)RoomRequestVector.ActiveSent].FindIndex(
            request => request.FulfillmentState == 0 && request.CounterpartSeat == seat);
    }

    internal bool HasSameOutgoingMeeting(int seat, CampusSocialStatus snapshot)
    {
        int current = FindActiveOutgoingMeeting(seat);
        int captured = snapshot.FindActiveOutgoingMeeting(seat);
        if (current < 0 || captured < 0)
            return current == captured;

        return ReferenceEquals(_roomRequests[(int)RoomRequestVector.ActiveSent][current], snapshot._roomRequests[(int)RoomRequestVector.ActiveSent][captured]);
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
            Changed = true;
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
            Changed = true;
        }
    }

    internal void ClearContact(int seat)
    {
        RemoveDate(seat);
        foreach (var entries in _actions)
        {
            entries.RemoveAll(
                entry => entry.CounterpartSeat == seat);
        }
        foreach (var entries in _agreements)
        {
            entries.RemoveAll(entry => entry.CounterpartSeat == seat);
        }
        foreach (var requests in _roomRequests)
        {
            requests.RemoveAll(entry => entry.CounterpartSeat == seat || entry.AboutSeat == seat);
        }
        SetActivityWord(CampusActivityWord.ActivePeriods, seat, 0);
        SetActivityWord(CampusActivityWord.Contacts, seat, 0);
        for (int row = (int)EncounterCounterKind.PairEncounters; row <= (int)EncounterCounterKind.AnalRefusals; row++)
            SetEncounterCounter((EncounterCounterKind)row, 0, seat);
        foreach (var entries in _events.Values)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                var entry = entries[index];
                if (entry.HistoryType >= HistoryPolicies.Length)
                    continue;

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
            global::System.Collections.Generic.List<global::AAReborn.Gameplay.Class.Social.CampusSocialStatus.StoredAction> recordedActions = seatActions.Actions;
            int storedActionId = actionId;
            global::AAReborn.Gameplay.Class.Social.CampusActionRecord initialCounts = default(CampusActionRecord).Add(response);
            global::AAReborn.Gameplay.Class.Social.CampusSocialStatus.StoredAction storedAction = new(storedActionId, initialCounts);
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
            global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.List<global::AAReborn.Gameplay.Class.Social.CampusSocialEvent>> eventHistory = _events;
            int eventTypeKey = eventType;
            global::System.Collections.Generic.List<global::AAReborn.Gameplay.Class.Social.CampusSocialEvent> newEvents = events = new();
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
            global::System.Collections.Generic.List<global::AAReborn.Gameplay.Class.Social.CampusSocialEvent> trimmedEvents = events;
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
                global::System.Collections.Generic.List<global::AAReborn.Gameplay.Class.Social.CampusSocialEvent> insertionEvents = events;
                int insertionIndex = firstAgedEventIndex < 0 ? events.Count : firstAgedEventIndex;
                int storedValue = eventPayload;
                byte[] storedSeats = tuple;
                byte eventKind = (byte)eventType;
                global::AAReborn.Gameplay.Class.Social.CampusSocialEvent socialEvent = new(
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
        _planningCopy = null;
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

    internal void Age(sbyte age, HashSet<CampusSocialEvent>? eligible = null, HashSet<CampusSocialEvent>? aged = null)
    {
        foreach (var (eventType, entries) in _events)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                if (eventType >= MaxClass.Length || age != MemoryRolloverAge && entries[index].Class >= age)
                {
                    continue;
                }

                if (eligible is not null && !eligible.Contains(entries[index]))
                    continue;

                aged?.Add(entries[index]);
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

        for (int seat = 0; seat < GameSession.SeatCount; seat++)
        {
            int previousCount = ActivityWord(CampusActivityWord.ActivePeriods, seat);
            int activityFlag = ActivityWord(CampusActivityWord.Contacts, seat);
            if (previousCount == 0 && activityFlag == 0)
            {
                continue;
            }

            int agedValue = activityFlag == 0 ? 0 : previousCount + 1;
            SetActivityWord(CampusActivityWord.ActivePeriods, seat, agedValue);
            SetActivityWord(CampusActivityWord.Contacts, seat, 0);
        }
    }

    private sealed record SeatActions(int CounterpartSeat, List<StoredAction> Actions);
    private readonly record struct StoredAction(int ActionId, CampusActionRecord Counts);
    private readonly record struct Agreement(int CounterpartSeat, int AssessmentKind, int EarnedFlag);
    private sealed record RoomRequest(
        byte FulfillmentState,
        int CounterpartSeat,
        int AboutSeat,
        int ActionGroupIndex,
        int MeetingRoom,
        int SavedAction);
}
