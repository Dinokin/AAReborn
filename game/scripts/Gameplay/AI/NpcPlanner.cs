using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Gameplay.AI;

internal readonly record struct NpcCandidate(int Seat, int Room)
{
    internal bool RequiresContactPursuit { get; init; }
}

internal readonly record struct NpcPlan(int Action, int? TargetSeat, int Room, int? AboutSeat = null)
{
    internal int? OrdinaryGroup { get; init; }

    internal int? OrderRoom { get; init; }

    internal CampusDeferredCommand? DisplacedCommand { get; init; }
}

internal readonly record struct CampusDeferredCommand(int Action, int? AboutSeat, int Group);

internal sealed partial class NpcPlanner
{
    private const int AttemptsPerUpdate = 256;
    private const int PlannerPublicRoomCount = 40;
    private const int PlannerMaximumSociability = 4;
    private const int PlannerArousedMoodAxis = 6;
    private const int PlannerMaximumMoodAxis = 8;
    private const int PlannerPassiveBranch = 0;
    private const int PlannerTargetedBranch = 1;
    private const int PlannerRetryFactorLimit = 3;
    private const int PlannerSentAttemptThreshold = 3;
    private const int PlannerActivityInvitationCount = 3;
    private const int PlannerPredicateAbilityCount = 3;
    private const int PlannerPredicateAdviceCount = 5;
    private const int PlannerPredicateUniformExceptionDay = 42;
    private readonly float[][] _actionFactors;

    private readonly float[][] _branch;
    private readonly Dictionary<int, OriginalActionColumns> _columns;
    private readonly float[][] _contactChecks;
    private readonly float[][] _deferralWeights;
    private readonly int _groupEncounterTargetColumn;
    private readonly float[][] _groupFactors;
    private readonly int[][] _groups;
    private readonly float[][] _meetingRoomWeights;
    private readonly float[][] _passive;
    private readonly Dictionary<int, byte> _pendingRetries = [];
    private readonly PlanningPreferences? _preferences;
    private readonly Dictionary<int, OriginalActionColumns> _restorationColumns;
    private readonly float[][] _rooms;
    private readonly float[][] _targetFactors;
    private readonly Func<bool>? canPromptPublicSlap;
    private readonly Func<int> draw;
    private readonly CampusSchoolDay? schoolDay;
    private Eligibility? _eligibility;

    internal NpcPlanner(Func<int> draw, OriginalPlannerTables tables, CampusSchoolDay? schoolDay = null, Func<bool>? canPromptPublicSlap = null)
    {
        this.draw = draw;
        this.schoolDay = schoolDay;
        this.canPromptPublicSlap = canPromptPublicSlap;
        _branch = tables.Read("03_00");
        _passive = tables.Read("04_00");
        _rooms = tables.Read("04_01");
        _groupFactors = tables.Read("05_00");
        _groups = Array.ConvertAll(tables.Read("05_01"), ReadGroup);
        _actionFactors = tables.Read("05_02");
        _targetFactors = tables.Read("05_03");
        float[][] actionMappings = tables.Read("05_08");
        _columns = OriginalPlannerTables.ReadActionColumns(actionMappings, IsOrdinary);
        _groupEncounterTargetColumn = actionMappings.Where(mappingRow => mappingRow.Length >= GroupTargetMinimumColumns && mappingRow[0] == (int)CampusAction.GroupEncounter && mappingRow[1] == 0 && mappingRow[2] >= 0 && mappingRow[2] < GroupTargetColumnCount).Select(mappingRow => (int)mappingRow[2]).DefaultIfEmpty(-1).First();
        _contactChecks = tables.Read("05_05");
        _deferralWeights = tables.Read("05_06");
        _meetingRoomWeights = tables.Read("05_07");
        _restorationColumns = OriginalPlannerTables.ReadActionColumns(actionMappings, action => action != (int)CampusAction.ResumeMeeting, true);

        static int[] ReadGroup(float[] row)
        {
            return row.Where(IsGroupAction).Select(number => (int)number).Distinct().ToArray();
        }

        static bool IsGroupAction(float number) => number == (int)number && IsOrdinary((int)number);
    }

    private NpcPlanner(NpcPlanner source, CampusSchoolDay? day, PlanningPreferences preferences, Func<int> nextDraw)
    {
        draw = nextDraw;
        schoolDay = day;
        _preferences = preferences;
        _branch = source._branch;
        _passive = source._passive;
        _rooms = source._rooms;
        _groupFactors = source._groupFactors;
        _groups = source._groups;
        _actionFactors = source._actionFactors;
        _targetFactors = source._targetFactors;
        _columns = source._columns;
        _groupEncounterTargetColumn = source._groupEncounterTargetColumn;
        _contactChecks = source._contactChecks;
        _deferralWeights = source._deferralWeights;
        _meetingRoomWeights = source._meetingRoomWeights;
        _restorationColumns = source._restorationColumns;
    }

    internal void ResetRetries()
    {
        _pendingRetries.Clear();
    }

    internal Dictionary<int, byte> CaptureRetries() => new(_pendingRetries);

    internal void RestoreRetries(IReadOnlyDictionary<int, byte> retries)
    {
        _pendingRetries.Clear();

        foreach ((int seat, byte retry) in retries)
            _pendingRetries.Add(seat, retry);
    }

    private IEnumerable<Action> Select(PlanningWork work)
    {
        PlanningInputs inputs = work.Inputs;
        (NpcCandidate actor, _, ClassData details, CampusSocialState social) = inputs;
        int actorSeat = actor.Seat;
        int actorRoom = actor.Room;
        IReadOnlyList<NpcCandidate>? aboutCandidates = inputs.Subjects;

        if (!details.Roster.ContainsKey(actorSeat))
        {
            _pendingRetries.Remove(actorSeat);

            yield break;
        }

        int rawSociability = social.Sociability(actorSeat);
        int sociability = Math.Clamp(rawSociability, 0, PlannerMaximumSociability);
        int moodAxis = EffectiveMoodAxis(actorSeat, social);
        byte retry = _pendingRetries.GetValueOrDefault(actorSeat);
        TargetedAttempt? targetedAttempt = null;

        // 578080 retries both planners until success, incrementing an unsigned byte.
        // A degenerate/modded table can never succeed: yield one complete byte cycle
        // cooperatively, retaining state and probabilities instead of forcing passive.
        for (var attemptIndex = 0; attemptIndex < AttemptsPerUpdate; attemptIndex++, retry = unchecked((byte)(retry + 1)))
        {
            NpcPlan? selected;
            int retryFactor = Math.Min((int)retry, PlannerRetryFactorLimit);

            if (!work.BranchWeights.TryGetValue(retryFactor, out ChoiceWeight[]? branchWeights))
            {
                branchWeights = BranchWeights(inputs, retryFactor);
                work.BranchWeights.Add(retryFactor, branchWeights);
            }

            int branch = Pick(branchWeights, drawWhenEmpty: true, fallback: PlannerPassiveBranch);

            if (branch == PlannerTargetedBranch)
            {
                if (targetedAttempt is null)
                {
                    NpcCandidate[] targets = OrdinaryTargets(inputs);
                    targetedAttempt = new TargetedAttempt(targets, aboutCandidates ?? targets, moodAxis);
                    targetedAttempt.RoomPeers = targetedAttempt.Subjects.Count(other => other.Seat != actorSeat && other.Room == actorRoom);
                }

                TargetedAttempt attempt = targetedAttempt;
                work.PrepareEligibility(attempt.Targets, attempt.TargetsWithoutPursuit);

                foreach (Action calculate in TryTargeted(attempt, sociability, work))
                    yield return calculate;

                selected = work.Result;
                // 579E1D ages selection history before checking whether the targeted attempt succeeded.
                social.AgeSelectionHistory(actorSeat);
                attempt.HistoryRows = null;
                work.AgeActionWeights();

                if (selected is { Action: (int)CampusAction.ResumeMeeting } meeting)
                {
                    work.ReadMeeting(meeting.TargetSeat!.Value);

                    yield return RestoreMeeting;

                    if (selected.HasValue)
                        work.RestoredMeeting = meeting.TargetSeat;

                    void RestoreMeeting()
                    {
                        selected = RestoreMeetingCommand(meeting, attempt, inputs);
                    }
                }
            }
            else
            {
                selected = PlanPassive(inputs, sociability, moodAxis, work);
            }

            if (selected is { } plan)
            {
                _pendingRetries.Remove(actorSeat);

                work.Result = plan;

                yield break;
            }
        }

        _pendingRetries[actorSeat] = retry;

        work.Result = null;
    }

    private ChoiceWeight[] BranchWeights(PlanningInputs inputs, int retry)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        IReadOnlyList<NpcCandidate> population = inputs.Subjects ?? inputs.Candidates;
        int rawSociability = social.Sociability(actorSeat);
        int sociability = Math.Clamp(rawSociability, 0, PlannerMaximumSociability);
        int moodAxis = EffectiveMoodAxis(actorSeat, social);
        bool ready = UniformReady(actorSeat, period, details);
        uint roomSeats = 0;
        var nearbyCount = 0;
        var nearbyNonLover = false;
        var strongAffinity = false;
        var positiveAffinity = false;

        foreach (NpcCandidate candidate in population)
        {
            if (candidate.Room != actorRoom)
                continue;

            roomSeats |= 1u << candidate.Seat;

            if (candidate.Seat == actorSeat)
                continue;

            nearbyCount++;
            nearbyNonLover |= !social.HasLover(actorSeat, candidate.Seat);

            if (!strongAffinity)
            {
                int affinity = Affinity(actorSeat, candidate.Seat, social);
                strongAffinity = affinity == 0;
                positiveAffinity |= affinity < 2;
            }
        }

        bool waiting = social.HasOutgoingRoomReservation(actorSeat, actorRoom);
        var reservedPersonPresent = false;

        if (waiting)
            foreach (int seat in social.OutgoingRoomReservationSeats(actorSeat, actorRoom))
            {
                if ((uint)seat >= GameSession.SeatCount || (roomSeats & (1u << seat)) == 0)
                    continue;

                reservedPersonPresent = true;

                break;
            }

        float passive = Factor(_branch, 0, PlannerPassiveBranch);
        float targeted = Factor(_branch, 0, PlannerTargetedBranch);
        MultiplyFactor(1 + sociability, true);
        MultiplyFactor(6 + moodAxis, true);
        bool hasReservationElsewhere = social.HasAnyRoomReservation(actorSeat) && !social.HasRoomReservation(actorSeat, actorRoom);
        MultiplyFactor(15, hasReservationElsewhere);

        if (waiting)
        {
            bool reservedPersonAbsent = !reservedPersonPresent;
            MultiplyFactor(16, reservedPersonAbsent);
        }

        if (HasSundayMorningDatePromise(inputs))
        {
            int dateLocationRow = actorRoom == (int)CampusRoom.Station ? 18 : 17;
            MultiplyFactor(dateLocationRow, true);
        }

        var hasLoverAndNearbyNonLover = false;

        if (nearbyNonLover)
            for (var seat = 0; seat < GameSession.SeatCount; seat++)
            {
                if (!social.HasLover(actorSeat, seat))
                    continue;

                hasLoverAndNearbyNonLover = true;

                break;
            }

        MultiplyFactor(19, hasLoverAndNearbyNonLover);
        MultiplyFactor(20, strongAffinity);
        MultiplyFactor(21, positiveAffinity);
        bool hasSingleNearbyCandidate = nearbyCount == 1;
        MultiplyFactor(22, hasSingleNearbyCandidate);
        bool hasNoPositiveRelationshipCounts = Enumerable.Range(0, GameSession.SeatCount).All(otherSeat => social.RelationshipCount(actorSeat, otherSeat, 0) == 0 && social.RelationshipCount(actorSeat, otherSeat, 1) == 0);
        MultiplyFactor(23, hasNoPositiveRelationshipCounts);

        if (retry > 0)
        {
            int retryCoefficientRow = 23 + Math.Min(retry, PlannerRetryFactorLimit);
            MultiplyFactor(retryCoefficientRow, true);
        }

        const int completedDateHistoryType = 20;
        const int branchHistoryMaximumClassExclusive = 3;
        const int branchHistoryValueBoundary = 3;

        if (social.History(actorSeat, completedDateHistoryType).LastOrDefault(dateHistoryEntry => dateHistoryEntry.Class < branchHistoryMaximumClassExclusive) is { } latest)
        {
            int dateOutcomeRow = latest.Payload < branchHistoryValueBoundary ? 27 : 28;
            MultiplyFactor(dateOutcomeRow, true);
        }

        bool needsPreparation = !ready;
        MultiplyFactor(29, needsPreparation);
        bool waitingWithReservedPerson = waiting && reservedPersonPresent;
        MultiplyFactor(30, waitingWithReservedPerson);
        bool hasRepeatedUnreadyEveningAttempts = period == CampusPeriod.Evening && !ready && social.PeriodSentAttempts(actorSeat) >= PlannerSentAttemptThreshold;
        MultiplyFactor(31, hasRepeatedUnreadyEveningAttempts);
        bool hasIncomingGoHomeRefusal = Enumerable.Range(0, GameSession.SeatCount).Any(otherSeat => social.RecentRefusals(otherSeat, actorSeat, (int)CampusAction.GoHome) != 0);
        MultiplyFactor(32, hasIncomingGoHomeRefusal);
        bool hasAcceptedEveningOuting = details.Weekday != DayOfWeek.Sunday && period == CampusPeriod.Evening && ready && Enumerable.Range((int)CampusAction.HaveFun, PlannerActivityInvitationCount).Any(outingActionId => social.PeriodConversationAcceptances(actorSeat, outingActionId, false) != 0 || social.PeriodConversationAcceptances(actorSeat, outingActionId, true) != 0);
        MultiplyFactor(33, hasAcceptedEveningOuting);
        int refusals = social.PeriodSentRefusals(actorSeat);
        const int firstRefusalThreshold = 6;
        const int finalRefusalThreshold = 31;
        const int refusalBucketSize = 5;
        const int firstRefusalRow = 34;
        const int finalRefusalRow = 39;

        if (refusals >= firstRefusalThreshold)
        {
            int refusalRow = refusals >= finalRefusalThreshold ? finalRefusalRow : firstRefusalRow + (refusals - firstRefusalThreshold) / refusalBucketSize;
            MultiplyFactor(refusalRow, true);
        }

        return
        [
            new ChoiceWeight(PlannerPassiveBranch, passive),
            new ChoiceWeight(PlannerTargetedBranch, targeted)
        ];

        void MultiplyFactor(int row, bool enabled)
        {
            if (!enabled)
                return;

            passive *= Factor(_branch, row, PlannerPassiveBranch);
            targeted *= Factor(_branch, row, PlannerTargetedBranch);
        }
    }

    private static bool HasSundayMorningDatePromise(PlanningInputs inputs)
    {
        if (inputs.Details.Weekday != DayOfWeek.Sunday || inputs.Period != CampusPeriod.BeforeClass)
            return false;

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (inputs.Social.HasDatePromise(inputs.Actor.Seat, seat))
                return true;
        }

        return false;
    }

    private int EffectiveMoodAxis(int actorSeat, CampusSocialState social)
    {
        if (Setting("everyone_in_mood"))
            return PlannerArousedMoodAxis;

        int moodAxis = social.MoodAxis(actorSeat);

        return Math.Clamp(moodAxis, 0, PlannerMaximumMoodAxis);
    }

    private bool HasVisitedClassroom(int actorSeat, int actorRoom) => actorRoom == (int)CampusRoom.Classroom || schoolDay?.HasVisitedClassroom(actorSeat) == true;

    private bool Setting(string settingKey) => _preferences?.Enabled.Contains(settingKey) ?? GameSettings.Instance?.GetValue("additional", settingKey).AsBool() == true;

    private static bool IsOwnChangingRoom(int room, int gender) => room == (int)CampusRoom.MaleLockerRoom + gender || room == (int)CampusRoom.MaleShower + gender;

    private bool UniformReady(int actorSeat, CampusPeriod period, ClassData details) => schoolDay?.Ready(actorSeat) ?? (actorSeat == GameSession.TeacherSeat || details.Weekday == DayOfWeek.Sunday || period == CampusPeriod.Evening || (period == CampusPeriod.BeforeClass && (details.Weekday != DayOfWeek.Saturday || details.CycleDay != PlannerPredicateUniformExceptionDay)));
}