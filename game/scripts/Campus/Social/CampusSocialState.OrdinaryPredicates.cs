internal readonly record struct CampusApologyPredicates(bool Row12, bool Row360);

internal readonly record struct CampusSavedLoveRelationship(int Seat, int Level, int Count);

internal sealed partial class CampusSocialState
{
    private const int OrdinaryAbilityCount = 3;
    private const int OrdinaryRelationshipAxisCount = 4;
    private const int OrdinaryNeutralLevel = 2;
    private const int OrdinaryLoverThreshold = 2;
    private const int OrdinaryLoverRecordBytes = 5;

    internal int OrdinaryAbilityValue(int seat, int kind)
    {
        return _actors.TryGetValue(seat, out var actor) && (uint)kind < OrdinaryAbilityCount
        ? actor.Values[kind] : 0;
    }

    internal bool HasOrdinaryReservationTo(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) &&
        actor.Status.HasOrdinaryReservationTo(other);
    }

    internal IEnumerable<int> OrdinaryReservedSeats(int owner)
    {
        return _actors.TryGetValue(owner, out var actor)
            ? actor.Status.OrdinaryReservedSeats : [];
    }

    internal bool HasOrdinaryDailyAction(
        int owner,
        int other,
        int action,
        bool sent)
    {
        global::System.Collections.Generic.Dictionary<(int Initiator, int Recipient, int Action), global::CampusActionRecord> receiverDaily = _daily;
        (int, int, int action) computedKey = sent ? (owner, other, action) : (other, owner, action);

        return receiverDaily.ContainsKey(computedKey);
    }

    internal bool HasOrdinaryStoredAction(
        int owner,
        int other,
        int action,
        bool sent)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.Status.HasOrdinaryStoredAction(other, action, sent);
    }

    // 57A2E0 builds all 25x25 slots, including self and absent recipients.
    // It copies existing relation levels and writes 2 only when that entry is absent.
    internal int OrdinaryMatrixLevel(int owner, int other, int axis)
    {
        var key = (owner, other);

        return (uint)other < ClassSaves.SeatCount && (uint)axis < OrdinaryRelationshipAxisCount && _actors.TryGetValue(owner, out var actor)
            ? _relationships.TryGetValue(key, out var relation)
                ? relation.Levels[axis] : actor.OrdinarySavedRelationshipLevel(other, axis)
            : OrdinaryNeutralLevel;
    }

    internal bool OrdinaryRecipient63(int owner, int recipient)
    {
        if (!_actors.TryGetValue(recipient, out var actor) || actor.Gender != 0 || !HasTrait(owner, 6))
        {
            return false;
        }

        var lovers = Enumerable.Range(0, ClassSaves.SeatCount)
            .Where(
                seat => actor.OrdinaryLoverFlag(seat) != 0)
            .ToArray();
        if (Enumerable.Range(0, ClassSaves.SeatCount).Count(
            seat => actor.OrdinaryLoverFlag(seat) == 1) <= OrdinaryLoverThreshold)
        {
            return false;
        }

        // 57E960 advances the matrix by vector ordinal, not the stored lover seat.
        return lovers.Where(
            (lover, ordinal) => lover != owner &&
            (OrdinaryMatrixLevel(owner, ordinal, 0) < 2 || OrdinaryMatrixLevel(owner, ordinal, 1) < 2)).Any();
    }

    internal bool OrdinaryRecipient355(int owner, int recipient)
    {
        return owner != recipient &&
        (OrdinaryMatrixLevel(owner, owner, 0) == 0 || OrdinaryMatrixLevel(owner, owner, 1) == 0) &&
        OrdinaryMatrixLevel(recipient, owner, 3) < 2;
    }

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, (int[] Levels, int[] Counts)> _ordinarySavedRelationshipSlots = new();

        private void InitializeOrdinaryRelationshipSlots(NativeMemberState? saved)
        {
            if (saved is null)
            {
                return;
            }

            foreach (var (target, bytes) in saved.Relationships)
            {
                if ((uint)target < ClassSaves.SeatCount)
                {
                    var relation = new CampusSocialRelation(bytes);
                    _ordinarySavedRelationshipSlots[target] = (relation.Levels, relation.Counts);
                }
            }
        }

        internal int OrdinarySavedRelationshipLevel(int other, int axis)
        {
            return !_clearedContacts.Contains(other) &&
            _ordinarySavedRelationshipSlots.TryGetValue(other, out var relation) ? relation.Levels[axis] : 2;
        }

        internal IEnumerable<CampusSavedLoveRelationship> SavedLoveRelationships
        {
            get
            {
                return _ordinarySavedRelationshipSlots.Where(
                    entry => !_clearedContacts.Contains(entry.Key))
                .Select(
                    entry => new CampusSavedLoveRelationship(entry.Key, entry.Value.Levels[0], entry.Value.Counts[0]));
            }
        }

        internal byte OrdinaryLoverFlag(int other)
        {
            return _romanceLovers.TryGetValue(other, out var entry)
            ? (byte)(entry.Lover ? 1 : 0) : _lovers is not null && !_clearedContacts.Contains(other) ? _lovers[other * OrdinaryLoverRecordBytes] : (byte)0;
        }
    }

    // 57B1E0/57E960 read these fixed status words, not card ability grades.
    internal int OrdinaryAssessmentGrade(int seat, int week)
    {
        return _actors.TryGetValue(seat, out var actor)
        ? week switch
        {
            0 => actor.Status.EncounterWord(0x1f8),
            2 => actor.Status.EncounterWord(0x1f0),
            4 => actor.Status.EncounterWord(0x1f4),
            _ => -1
        } : -1;
    }

    // Distinct negative predicates 12 and 360 in 57E960. Native PPX decides
    // which action columns exclude either condition; neither is an executor gate.
    internal CampusApologyPredicates OrdinaryApologyPredicates(int owner, int recipient)
    {
        bool shared = HasOpinionFlag(recipient, owner, 6) ||
            HasHistoryEvent(
                owner,
                22,
                0,
                null,
                owner,
                recipient) ||
            HasHistoryEvent(
                owner,
                29,
                null,
                2,
                owner,
                recipient) ||
            HasLover(owner, recipient) && HasHistorySeat(
                recipient,
                7,
                2,
                owner);
        var firstDisagreements = History(owner, 24);
        var secondDisagreements = History(owner, 26);
        var disagreements = firstDisagreements.Concat(secondDisagreements).ToArray();
        bool early = disagreements.Any(
            entry => entry.Class < 2 &&
            (entry.Value == 0 && entry.Matches(-1, recipient) || entry.Value == 1 && entry.Matches(recipient)));
        bool late = disagreements.Any(
            entry => entry.Class < 3 && entry.Value != recipient && entry.Value != -1 &&
            (entry.Matches(recipient) || entry.Matches(-1, recipient)));

        bool row12 = !(shared || early);
        bool row360 = !(shared || late);

        return new(row12, row360);
    }
}

internal sealed partial class CampusSocialStatus
{
    // 51A480 uses only the outgoing NPC request vector1AC, independently of room.
    internal bool HasOrdinaryReservationTo(int other)
    {
        return _roomRequests[1].Any(
            request => request.State == 0 && request.Seat == other);
    }

    internal IEnumerable<int> OrdinaryReservedSeats
    {
        get
        {
            return _roomRequests[1].Concat(_roomRequests[3])
        .Where(
            request => request.State == 0)
                .Select(
                    request => request.Seat)
                .Distinct();
        }
    }

    internal bool HasOrdinaryStoredAction(int other, int action, bool sent)
    {
        return _actions[sent ? 1 : 0]
        .Any(
            entry => entry.Seat == other && entry.Actions.Any(
                record => record.Id == action));
    }
}
