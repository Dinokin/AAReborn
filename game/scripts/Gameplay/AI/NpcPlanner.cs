using System.Numerics;
using AAReborn.Characters;
using AAReborn.Content.Original;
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
    private const int PlannerPrepareForPeriodAction = 105;
    private const int PlannerStalkAction = 106;
    private const int PlannerStalkFromAfarAction = 107;
    private const int PlannerSoloIntelligenceTrainingAction = 108;
    private const int PlannerSoloStrengthTrainingAction = 109;
    private const int PlannerSoloClubTrainingAction = 110;
    private const int PlannerGroupBefriendAction = (int)CampusAction.GroupBefriend;
    private const int PlannerGoodMorningKissAction = (int)CampusAction.GoodMorningKiss;
    private const int PlannerGoodbyeKissAction = (int)CampusAction.GoodbyeKiss;
    private const int PlannerUnpromptedKissAction = (int)CampusAction.UnpromptedKiss;
    private const int PlannerStopFollowingAction = (int)CampusAction.StopFollowing;
    private const int PlannerTogetherForeverAction = 81;
    private const int PlannerMurderAction = 82;
    private const int PlannerFirstGroupAction = (int)CampusAction.GroupStudyTogether;
    private const int PlannerRecommendationCount = 3;
    private const int PlannerActivityInvitationCount = 3;
    private const int PlannerPhysicalClubCategoryCount = 5;
    private const int PlannerLastPhysicalClubCategory = 4;
    private const int PlannerLastClubCategory = 7;
    private const float PlannerAcceptanceScale = 100;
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
        _groupEncounterTargetColumn = actionMappings.Where(mappingRow => mappingRow.Length >= GroupTargetMinimumColumns && mappingRow[0] == PlannerGroupEncounterAction && mappingRow[1] == 0 && mappingRow[2] >= 0 && mappingRow[2] < GroupTargetColumnCount).Select(mappingRow => (int)mappingRow[2]).DefaultIfEmpty(-1).First();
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
                        selected = RestoreMeetingCommand(meeting, attempt);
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

        yield break;

        NpcPlan? RestoreMeetingCommand(NpcPlan meeting, TargetedAttempt attempt)
        {
            IReadOnlyList<NpcCandidate> subjects = attempt.Subjects;
            int recipient = meeting.TargetSeat!.Value;

            if (social.ActiveMeetingCommand(actorSeat, recipient) is not { } saved)
                return null;

            // 57AAA0 rejects individual active factors, without another draw.
            bool canResume = CanResume();

            return meeting with
            {
                Action = canResume ? saved.Action : (int)CampusAction.NeverMind,
                AboutSeat = canResume ? saved.AboutSeat : null,
                OrdinaryGroup = saved.Group
            };

            bool CanResume()
            {
                if (!_restorationColumns.TryGetValue(saved.Action, out OriginalActionColumns columns))
                    return false;

                CoefficientRows coefficientRows = ActionCoefficientRows(saved.Action, attempt, inputs, social.OrdinaryHasEligibleTriad(actorSeat, details.CycleDay));

                if (!Allows(_actionFactors, columns.ActionFactorColumn, coefficientRows) || !AllowsTarget(new NpcCandidate(recipient, meeting.Room), columns.Recipient, null))
                    return false;

                if (saved.AboutSeat is not { } about)
                    return true;

                if (columns.About is not { } aboutColumn)
                    return false;

                if (about == actorSeat)
                    return AllowsTarget(new NpcCandidate(actorSeat, actorRoom), aboutColumn, recipient);

                return subjects.Any(candidate => candidate.Seat == about && AllowsTarget(candidate, aboutColumn, recipient));
            }

            bool AllowsTarget(NpcCandidate candidate, int column, int? conversationRecipient)
            {
                if (!MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details))
                    return false;

                var coefficientRows = new CoefficientRows();
                EmitRecipientFlags(coefficientRows, new RecipientEvaluation(saved.Action, candidate, conversationRecipient, column), inputs, moodAxis);
                const int aloneWithLovedTargetRow = 230;
                const int sameRoomLoveThreshold = 29;
                bool aloneWithTarget = actorRoom == candidate.Room && attempt.RoomPeers == 1;
                AddCoefficientRowIf(coefficientRows, aloneWithLovedTargetRow, aloneWithTarget && social.RelationshipCount(actorSeat, candidate.Seat, 0) > sameRoomLoveThreshold);

                return Allows(_targetFactors, column, coefficientRows);
            }
        }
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

        if (details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass && Enumerable.Range(0, GameSession.SeatCount).Any(datePartnerSeat => social.HasDatePromise(actorSeat, datePartnerSeat)))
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

        return [new ChoiceWeight(PlannerPassiveBranch, passive), new ChoiceWeight(PlannerTargetedBranch, targeted)];

        void MultiplyFactor(int row, bool enabled)
        {
            if (!enabled)
                return;

            passive *= Factor(_branch, row, PlannerPassiveBranch);
            targeted *= Factor(_branch, row, PlannerTargetedBranch);
        }
    }

    private IEnumerable<Action> TryTargeted(TargetedAttempt attempt, int sociability, PlanningWork work)
    {
        work.Result = null;
        PlanningInputs inputs = work.Inputs;
        (NpcCandidate[] targets, IReadOnlyList<NpcCandidate> subjects, int moodAxis) = attempt;
        (NpcCandidate actor, _, ClassData details, CampusSocialState social) = inputs;
        int actorSeat = actor.Seat;
        int actorRoom = actor.Room;
        // 579A30 draws a group, an action, and a recipient. Action and recipient have separate acceptance rolls.
        NpcCandidate[] availableTargets = attempt.TargetsWithoutPursuit;
        // 57A090 weighs every group before57A3E0 filters its actions. An empty
        // selected group fails its action draw and participates in the retry loop.
        ChoiceWeight[]? weightedGroups = work.GroupWeights;

        if (weightedGroups is null)
        {
            yield return CalculateGroups;

            work.GroupWeights = weightedGroups;
        }

        int group = Pick(weightedGroups!, true, true, 0);

        if ((uint)group >= _groups.Length)
            yield break;

        if (!work.ActionWeights.TryGetValue(group, out ChoiceWeight[]? actionWeights))
        {
            var count = 0;

            foreach (int action in _groups[group])
            {
                if (IsEnabled(action))
                    count++;
            }

            actionWeights = new ChoiceWeight[count];
            var slot = 0;

            foreach (int action in _groups[group])
            {
                if (IsEnabled(action))
                    actionWeights[slot++] = new ChoiceWeight(action, 0);
            }

            if (count != 0)
                yield return CalculateActions;

            work.ActionWeights.Add(group, actionWeights);

            void CalculateActions()
            {
                for (var index = 0; index < actionWeights.Length; index++)
                    actionWeights[index] = WeighAction(actionWeights[index].Id);
            }
        }

        WeightedSelection actionSelection = PickWeighted(actionWeights, drawWhenEmpty: true);
        int actionId = actionSelection.Id;
        float actionWidth = actionSelection.Width;

        if (actionId < 0 || !Accepted(actionWidth))
            yield break;

        OriginalActionColumns columns = _columns[actionId];
        bool groupAction = CampusGroupRules.Supports(actionId);
        bool stalkAction = actionId is PlannerStalkAction or PlannerStalkFromAfarAction;
        NpcCandidate[] recipientTargets = stalkAction ? attempt.StalkTargets ??= subjects.Where(CanObserveTarget).OrderBy(candidate => candidate.Seat).ToArray() : CampusAutonomy.IsPublicContactPursuitAction(actionId) ? targets : availableTargets;

        if (!work.RecipientWeights.TryGetValue(actionId, out ChoiceWeight[]? recipientWeights))
        {
            NpcCandidate[] eligible = groupAction || stalkAction ? recipientTargets : Array.FindAll(recipientTargets, CanTarget);
            recipientWeights = new ChoiceWeight[eligible.Length];

            if (eligible.Length != 0)
                yield return CalculateRecipients;

            work.RecipientWeights.Add(actionId, recipientWeights);

            void CalculateRecipients()
            {
                for (var index = 0; index < eligible.Length; index++)
                    recipientWeights[index] = WeighRecipient(eligible[index]);
            }
        }

        WeightedSelection recipientSelection = PickWeighted(recipientWeights, drawWhenEmpty: true);
        int recipient = recipientSelection.Id;
        float recipientWidth = recipientSelection.Width;

        if (recipient < 0 || !Accepted(recipientWidth))
            yield break;

        // 517DD0 clears the selected recipient for action 117, which builds a local proposal.
        if (actionId == (int)CampusAction.GroupEncounter)
        {
            work.Result = new NpcPlan(actionId, null, actorRoom);

            yield break;
        }

        if (groupAction && actionId != PlannerGroupBefriendAction)
        {
            int destination = CampusGroupRules.Destination(actionId, actorSeat, details);

            work.Result = destination is >= 0 and < PlannerPublicRoomCount &&
                recipientTargets.Any(groupCandidate =>
                {
                    bool includeManualPlayer = !AutoPlayer;

                    return CampusGroupRules.CanInvite(actionId, actorSeat, actorRoom, groupCandidate, details, includeManualPlayer: includeManualPlayer);
                })
                    ? new NpcPlan(actionId, null, destination)
                    : null;

            yield break;
        }

        int? about = null;

        if (columns.About is not null)
        {
            if (!work.TopicWeights.TryGetValue((actionId, recipient), out ChoiceWeight[]? weightedTopicSubjects))
            {
                NpcCandidate[] topics = attempt.Topics ??= subjects.Where(candidate => candidate.Seat != actorSeat && candidate.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(candidate.Seat)).Append(new NpcCandidate(actorSeat, actorRoom)).OrderBy(candidate => candidate.Seat).ToArray();
                var count = 0;

                foreach (NpcCandidate candidate in topics)
                {
                    if (IncludeTopic(candidate.Seat))
                        count++;
                }

                weightedTopicSubjects = new ChoiceWeight[count];

                if (count != 0)
                    yield return CalculateTopics;

                work.TopicWeights.Add((actionId, recipient), weightedTopicSubjects);

                bool IncludeTopic(int seat) => seat == actorSeat ? columns.AboutSelf is not null : seat != recipient;

                void CalculateTopics()
                {
                    var index = 0;

                    foreach (NpcCandidate candidate in topics)
                    {
                        if (IncludeTopic(candidate.Seat))
                            weightedTopicSubjects[index++] = WeighTopic(candidate);
                    }
                }
            }

            int chosen = Pick(weightedTopicSubjects, true, true);

            if (chosen < 0 || (!groupAction && !CanSelectAbout(chosen)))
                yield break;

            about = chosen;
        }

        // 517F10 writes the second selector output into A.38 for the introduction task.
        if (actionId == PlannerGroupBefriendAction)
        {
            work.Result = new NpcPlan(actionId, null, actorRoom, about);

            yield break;
        }

        int? selectedTargetSeat = recipient;
        int selectedTargetRoom = recipientTargets.First(candidate => candidate.Seat == recipient).Room;

        work.Result = new NpcPlan(actionId, selectedTargetSeat, selectedTargetRoom, about)
        {
            OrdinaryGroup = group
        };

        void CalculateGroups()
        {
            weightedGroups = new ChoiceWeight[_groups.Length];

            if (weightedGroups.Length == 0)
                return;

            CoefficientRows rows = GroupCoefficientRows(inputs, moodAxis, sociability);

            for (var index = 0; index < weightedGroups.Length; index++)
                weightedGroups[index] = new ChoiceWeight(index, CoefficientProduct(_groupFactors, index, rows));
        }

        ChoiceWeight WeighAction(int candidateAction) => new(candidateAction, ActionWeight(candidateAction, attempt, inputs, work.HasEligibleTriad ??= social.OrdinaryHasEligibleTriad(actorSeat, details.CycleDay)));

        ChoiceWeight WeighRecipient(NpcCandidate candidate) => new(candidate.Seat, RecipientWeightInWorld(new RecipientEvaluation(actionId, candidate, null, columns.Recipient), inputs, attempt));

        ChoiceWeight WeighTopic(NpcCandidate candidate)
        {
            int column = candidate.Seat == actorSeat ? columns.AboutSelf!.Value : columns.About!.Value;

            return new ChoiceWeight(candidate.Seat, RecipientWeightInWorld(new RecipientEvaluation(actionId, candidate, recipient, column), inputs, attempt));
        }

        bool CanObserveTarget(NpcCandidate candidate) => candidate.Seat != actorSeat && candidate.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(candidate.Seat) && MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details);

        bool CanSelectAbout(int chosen) => _eligibility?.AllowsTopic(actionId, recipient, chosen) ?? NpcPlanner.CanSelectAbout(actionId, recipient, chosen, inputs);

        bool CanTarget(NpcCandidate candidate) => _eligibility?.AllowsTarget(actionId, candidate.Seat) ?? this.CanTarget(actionId, candidate, inputs);

        bool IsEnabled(int candidateAction) => _eligibility?.Actions.Contains(candidateAction) ?? this.IsEnabled(candidateAction, availableTargets, inputs);
    }

    private NpcPlan? PlanPassive(PlanningInputs inputs, int sociability, int moodAxis, PlanningWork work)
    {
        // 585C00/585D80: prepare, wander, train, or leave. Readiness is reset each period.
        ChoiceWeight[]? operationWeights = work.PassiveWeights;

        if (operationWeights is null)
        {
            uint rows = PassiveOperationRows(inputs, moodAxis);
            operationWeights = [Weight(PassiveOperation.Prepare, schoolDay is not null), Weight(PassiveOperation.Wander, true), Weight(PassiveOperation.Train, !Setting("disable_training_study_and_clubs")), Weight(PassiveOperation.GoHome, schoolDay is not null && !Setting("prevent_npc_going_home"))];
            work.PassiveWeights = operationWeights;

            ChoiceWeight Weight(PassiveOperation operation, bool enabled) => new((int)operation, enabled ? OperationWeight((int)operation, rows) : 0);
        }

        int selectedOperation = Pick(operationWeights);

        if (selectedOperation < 0)
            return null;

        (NpcCandidate actor, _, ClassData details, CampusSocialState social) = inputs;
        RosterMember member = details.Roster[actor.Seat];

        switch ((PassiveOperation)selectedOperation)
        {
            case PassiveOperation.Prepare:
                int preparationRoom = (int)CampusRoom.MaleLockerRoom + member.Gender;

                return new NpcPlan(PlannerPrepareForPeriodAction, null, preparationRoom);
            case PassiveOperation.GoHome:
                int homeRoom = (int)CampusRoom.MaleHome + member.Gender;

                return new NpcPlan((int)CampusAction.None, null, homeRoom);
            case PassiveOperation.Train:
                int trainingClubRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;

                return PlanPassiveTraining(actor.Seat, details, social, trainingClubRoom);
            case PassiveOperation.Wander:
            default:
                return PlanPassiveWander(inputs, sociability, moodAxis);
        }
    }

    private NpcPlan PlanPassiveTraining(int actorSeat, ClassData details, CampusSocialState social, int trainingClubRoom)
    {
        Span<ChoiceWeight> choices = stackalloc ChoiceWeight[PlannerRecommendationCount];
        var count = 0;

        for (var kind = 0; kind < choices.Length; kind++)
        {
            float weight = TrainingWeight(kind, actorSeat, details, social);

            if (weight > 0)
                choices[count++] = new ChoiceWeight(kind, weight);
        }

        int exercise = PickMaterializedWeights(choices[..count]).Id;

        // 585C00 uses the final else for selector result2 and failure-1 alike.
        int trainingActionId = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => PlannerSoloIntelligenceTrainingAction,
            PassiveTrainingDestination.AthleticField => PlannerSoloStrengthTrainingAction,
            PassiveTrainingDestination.ClubRoom => PlannerSoloClubTrainingAction,
            _ => PlannerSoloClubTrainingAction
        };

        int trainingDestinationRoom = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => (int)CampusRoom.Library,
            PassiveTrainingDestination.AthleticField => (int)CampusRoom.AthleticField,
            PassiveTrainingDestination.ClubRoom => trainingClubRoom,
            _ => trainingClubRoom
        };

        return new NpcPlan(trainingActionId, null, trainingDestinationRoom);
    }

    private uint PassiveOperationRows(PlanningInputs inputs, int moodAxis)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        IReadOnlyList<NpcCandidate> population = inputs.Subjects ?? inputs.Candidates;
        RosterMember member = details.Roster[actorSeat];
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        const int completedDateHistoryType = 20;
        const int operationHistoryMaximumClassExclusive = 3;
        bool ready = UniformReady(actorSeat, period, details);
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        bool evening = period == CampusPeriod.Evening;
        uint rows = (1u << (1 + moodAxis)) | (1u << (ready ? 14 : 13));

        IncludeRow(10, social.HasTrait(actorSeat, 14));
        IncludeRow(11, social.HasTrait(actorSeat, 29));
        IncludeRow(12, !evening);
        IncludeRow(16, social.HasAnyRoomReservation(actorSeat));
        IncludeRow(17, HasSundayMorningDatePromise(inputs));

        if (evening)
        {
            var atHomeCount = 0;
            var hasPositiveContact = false;
            var hasStrongContactAway = false;
            var hasModerateContactAway = false;

            foreach (NpcCandidate candidate in population)
            {
                int love = social.RelationshipLevel(actorSeat, candidate.Seat, 0);
                int like = social.RelationshipLevel(actorSeat, candidate.Seat, 1);
                bool strong = love == 0 || like == 0;
                bool moderate = love == 1 || like == 1;
                hasPositiveContact |= strong || moderate;

                if (candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
                {
                    atHomeCount++;
                }
                else
                {
                    hasStrongContactAway |= strong;
                    hasModerateContactAway |= moderate;
                }
            }

            IncludeRow(18, !sunday && atHomeCount >= details.Roster.Count / 2);
            IncludeRow(19, hasPositiveContact && !hasStrongContactAway && !hasModerateContactAway);
            IncludeRow(20, hasStrongContactAway);
            IncludeRow(21, hasModerateContactAway);
        }

        IncludeRow(22, actorRoom == (int)CampusRoom.MaleLockerRoom + member.Gender || actorRoom == (int)CampusRoom.MaleShower + member.Gender);
        bool hasRecentSundayDateOutcome = sunday && evening && social.History(actorSeat, completedDateHistoryType).Any(dateHistoryEntry => dateHistoryEntry.Class < operationHistoryMaximumClassExclusive);
        IncludeRow(23, hasRecentSundayDateOutcome);

        for (var encouragementKind = 0; encouragementKind < PlannerRecommendationCount; encouragementKind++)
        {
            if (social.DailyConversationAcceptances(actorSeat, (int)CampusAction.EncourageStudy + encouragementKind, false) != 0)
                rows |= (1u << 15) | (1u << (24 + encouragementKind));
        }

        IncludeRow(27, actorSeat == GameSession.TeacherSeat);

        if (!sunday)
            foreach (NpcCandidate candidate in population)
            {
                if (candidate.Seat == actorSeat || !social.HasLover(actorSeat, candidate.Seat) || candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
                    continue;

                IncludeRow(28, true);

                break;
            }

        int attempts = social.PeriodSentAttempts(actorSeat);

        if (evening)
        {
            IncludeRow(29, !ready && attempts >= PlannerSentAttemptThreshold);
            IncludeRow(30, ready && HasAcceptedOuting());
        }

        IncludeRow(31, clubCategory <= PlannerLastPhysicalClubCategory && !ready && attempts < PlannerSentAttemptThreshold);

        return rows;

        void IncludeRow(int row, bool enabled)
        {
            if (enabled)
                rows |= 1u << row;
        }

        bool HasAcceptedOuting()
        {
            ReadOnlySpan<CampusAction> outings = [CampusAction.HaveFun, CampusAction.GoEat, CampusAction.GoToKaraoke, CampusAction.GroupHaveFun, CampusAction.GroupGoEat, CampusAction.GroupGoToKaraoke];

            foreach (CampusAction outing in outings)
            {
                if (social.DailyConversationAcceptances(actorSeat, (int)outing, false) != 0 || social.DailyConversationAcceptances(actorSeat, (int)outing, true) != 0)
                    return true;
            }

            return false;
        }
    }

    private float OperationWeight(int operationColumn, uint rows)
    {
        float operationWeight = Factor(_passive, 0, operationColumn);

        while (rows != 0)
        {
            int row = BitOperations.TrailingZeroCount(rows);
            operationWeight *= Factor(_passive, row, operationColumn);
            rows &= rows - 1;
        }

        return CampusAiMath.RoundWeight(operationWeight);
    }

    private float TrainingWeight(int trainingColumn, int actorSeat, ClassData details, CampusSocialState social)
    {
        // 586FF0 reads the first14 rows of the room table for training, too.
        RosterMember member = details.Roster[actorSeat];
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        float trainingWeight = Factor(_rooms, 0, trainingColumn);
        const int daysPerWeek = 7;
        const int trainingWeekStride = 2;
        int elapsedDays = details.CycleDay - 1;
        int week = Math.Max(elapsedDays, 0) / daysPerWeek;

        if (week is 1 or 3 or 5)
        {
            int weekRow = 1 + (week - 1) / trainingWeekStride;
            trainingWeight *= Factor(_rooms, weekRow, trainingColumn);
        }

        int categoryRow = clubCategory switch
        {
            < PlannerPhysicalClubCategoryCount => 4,
            < PlannerLastClubCategory => 5,
            _ => 6
        };

        trainingWeight *= Factor(_rooms, categoryRow, trainingColumn);

        for (var encouragementKind = 0; encouragementKind < PlannerRecommendationCount; encouragementKind++)
        {
            int encouragementActionId = (int)CampusAction.EncourageStudy + encouragementKind;

            if (social.DailyConversationAcceptances(actorSeat, encouragementActionId, false) != 0)
            {
                int encouragementRow = 7 + encouragementKind;
                trainingWeight *= Factor(_rooms, encouragementRow, trainingColumn);
            }
        }

        for (var recommendationKind = 0; recommendationKind < PlannerRecommendationCount; recommendationKind++)
        {
            float weightBeforeRecommendation = trainingWeight;
            int recommendationRow = 10 + recommendationKind;
            bool hasTrainingRecommendation = social.HasTrainingRecommendation(actorSeat, recommendationKind);
            trainingWeight = Apply(weightBeforeRecommendation, _rooms, recommendationRow, trainingColumn, hasTrainingRecommendation);
        }

        float weightBeforeDiligentTrait = trainingWeight;
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        float adjustedTrainingWeight = Apply(weightBeforeDiligentTrait, _rooms, 13, trainingColumn, hasDiligentTrait);

        return CampusAiMath.RoundWeight(adjustedTrainingWeight);
    }

    private NpcPlan PlanPassiveWander(PlanningInputs inputs, int sociability, int moodAxis)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        RosterMember member = details.Roster[actorSeat];
        int gender = member.Gender;
        var weekdayIndex = (int)details.Weekday;
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        int weekdayRow = actorSeat == GameSession.TeacherSeat ? 11 : sunday ? 10 : period == CampusPeriod.BeforeClass ? 1 : 1 + weekdayIndex;
        bool hasDatePromise = HasSundayMorningDatePromise(inputs);
        bool hasAlwaysHungryTrait = social.HasTrait(actorSeat, 23);
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        bool isInOwnLockerRoom = actorRoom == (int)CampusRoom.MaleLockerRoom + gender;
        bool isInOwnShower = actorRoom == (int)CampusRoom.MaleShower + gender;
        bool isInOwnRestroom = actorRoom == (int)CampusRoom.MaleRestroom + gender;
        bool clubPeriod = period is CampusPeriod.BeforeClass or CampusPeriod.Evening;
        int clubRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;
        int clubPeriodRow = period == CampusPeriod.BeforeClass ? 23 : 24;
        bool prefersEmptyRoom = sociability <= 1;
        bool arousedInEvening = social.HasTrait(actorSeat, 31) && moodAxis == PlannerArousedMoodAxis && period == CampusPeriod.Evening;
        int genderRow = 32 + gender;
        int sweatyTraitRow = 34 + gender;
        bool hasSweatyTrait = social.HasTrait(actorSeat, 32);
        int uniformRow = -1;

        if (!sunday && clubPeriod)
        {
            int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
            bool ready = UniformReady(actorSeat, period, details);
            int uniformBaseRow = clubCategory >= PlannerPhysicalClubCategoryCount ? 36 : !ready ? 38 : 40;
            uniformRow = uniformBaseRow + (period == CampusPeriod.Evening ? 1 : 0);
        }

        const int fightOutcomeHistoryType = 30;
        const int fightLossPayload = 1;
        const int roomHistoryMaximumClassExclusive = 2;
        bool hasRecentFightLoss = social.History(actorSeat, fightOutcomeHistoryType).Any(historyEntry => historyEntry.Class < roomHistoryMaximumClassExclusive && historyEntry.Payload == fightLossPayload);

        ulong occupiedRooms = 0;

        if (prefersEmptyRoom || arousedInEvening)
        {
            if ((uint)actorRoom < PlannerPublicRoomCount)
                occupiedRooms = 1UL << actorRoom;

            foreach (NpcCandidate candidate in inputs.Subjects ?? inputs.Candidates)
            {
                if ((uint)candidate.Room < PlannerPublicRoomCount)
                    occupiedRooms |= 1UL << candidate.Room;
            }
        }

        // 586980 weighs all40 public rooms. Gender changes04_01 factors rather
        // than hard-excluding the other changing/bathroom rooms.
        ulong reservedRooms = social.ReservedRooms(actorSeat);
        Span<ChoiceWeight> weightedRooms = stackalloc ChoiceWeight[PlannerPublicRoomCount];

        for (var room = 0; room < weightedRooms.Length; room++)
            weightedRooms[room] = new ChoiceWeight(room, RoomWeight(room));

        int destination = PickMaterializedWeights(weightedRooms).Id;

        return new NpcPlan((int)CampusAction.None, null, destination < 0 ? actorRoom : destination);

        float RoomWeight(int room)
        {
            // 586BD6 calls51A500(room,1), then selects each reserved/unreserved
            // pair by actor gender. Both request vectors1AC and1CC participate.
            int reservationRow = ((reservedRooms & (1UL << room)) != 0 ? 13 : 15) + gender;
            bool empty = (occupiedRooms & (1UL << room)) == 0;
            float weight = Factor(_rooms, 0, room) * Factor(_rooms, weekdayRow, room);
            weight *= Factor(_rooms, reservationRow, room);
            weight = Apply(weight, _rooms, 17, room, hasDatePromise);
            weight = Apply(weight, _rooms, 18, room, hasAlwaysHungryTrait);
            weight = Apply(weight, _rooms, 19, room, hasDiligentTrait);
            weight = Apply(weight, _rooms, 20, room, isInOwnLockerRoom);
            weight = Apply(weight, _rooms, 21, room, isInOwnShower);
            weight = Apply(weight, _rooms, 22, room, isInOwnRestroom);
            weight = Apply(weight, _rooms, clubPeriodRow, room, clubPeriod && room == clubRoom);
            weight = Apply(weight, _rooms, 25 + sociability, room, prefersEmptyRoom && empty);
            weight = Apply(weight, _rooms, empty ? 28 + gender : 27, room, arousedInEvening);
            weight *= Factor(_rooms, genderRow, room);
            weight = Apply(weight, _rooms, sweatyTraitRow, room, hasSweatyTrait);
            weight = Apply(weight, _rooms, uniformRow, room, uniformRow >= 0);
            weight = Apply(weight, _rooms, 42, room, hasRecentFightLoss);

            return CampusAiMath.RoundWeight(weight);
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

    private static int Affinity(int actorSeat, int targetSeat, CampusSocialState social)
    {
        int loveLevel = social.RelationshipLevel(actorSeat, targetSeat, 0);
        int likeLevel = social.RelationshipLevel(actorSeat, targetSeat, 1);

        return Math.Min(loveLevel, likeLevel);
    }

    private static int OrientationPair(int actorSeat, bool sameGender, CampusSocialState social)
    {
        return social.Orientation(actorSeat) switch
        {
            0 => sameGender ? -1 : 1,
            1 => sameGender ? 0 : 1,
            2 => 1,
            3 => sameGender ? 1 : 0,
            4 => sameGender ? 1 : -1,
            _ => 0
        };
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

    private bool Accepted(float selectedIntervalWidth)
    {
        // 57A3E0/579A30 draw before rejecting a selected zero-width interval.
        float roll = CampusRandom.ToUnit(draw()) * PlannerAcceptanceScale;

        // 57A940..57A958 rejects zero, then rejects only width < roll.
        // Its unordered comparison is distinct from a positive-width gate.
        return selectedIntervalWidth != 0 && !(roll > selectedIntervalWidth);
    }

    private int Pick(IEnumerable<ChoiceWeight> candidates, bool lastAtBoundary = false, bool drawWhenEmpty = false, int fallback = -1) => PickWeighted(candidates, lastAtBoundary, drawWhenEmpty, fallback).Id;

    private WeightedSelection PickWeighted(IEnumerable<ChoiceWeight> candidates, bool lastAtBoundary = false, bool drawWhenEmpty = false, int fallback = -1)
    {
        ChoiceWeight[] choices = candidates as ChoiceWeight[] ?? candidates.Where(static candidate => candidate.Weight > 0).ToArray();

        return PickMaterializedWeights(choices, lastAtBoundary, drawWhenEmpty, fallback);
    }

    private WeightedSelection PickMaterializedWeights(ReadOnlySpan<ChoiceWeight> choices, bool lastAtBoundary = false, bool drawWhenEmpty = false, int fallback = -1)
    {
        float total = 0;

        foreach (ChoiceWeight choice in choices)
        {
            if (choice.Weight > 0)
                total += choice.Weight;
        }

        if (total == 0)
        {
            if (drawWhenEmpty)
                _ = draw();

            return new WeightedSelection(fallback, 0);
        }

        float drawThreshold = CampusRandom.ToUnit(draw()) * total;
        float intervalEnd = 0;
        float selectedWidth = 0;
        int selected = fallback;

        foreach (ChoiceWeight choice in choices)
        {
            if (!(choice.Weight > 0))
                continue;

            float intervalStart = intervalEnd;
            intervalEnd += choice.Weight;

            if (!(drawThreshold >= intervalStart && drawThreshold <= intervalEnd))
                continue;

            // 57A3E0/579A30 accept against the stored float interval's width.
            selectedWidth = intervalEnd - intervalStart;

            if (!lastAtBoundary)
                return new WeightedSelection(choice.Id, selectedWidth);

            selected = choice.Id;
        }

        return new WeightedSelection(selected, selectedWidth);
    }

    private static float Apply(float currentWeight, float[][] table, int coefficientRow, int coefficientColumn, bool enabled) => enabled ? currentWeight * Factor(table, coefficientRow, coefficientColumn) : currentWeight;

    private static float Factor(float[][] table, int coefficientRow, int coefficientColumn) => (uint)coefficientRow < table.Length && (uint)coefficientColumn < table[coefficientRow].Length ? table[coefficientRow][coefficientColumn] : 0;

    private static bool IsOrdinary(int actionId) => CampusSocialState.IsEncounterConversation(actionId) ||
        actionId is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHomeWithEncounter
            or (int)CampusAction.Insult
            or (int)CampusAction.Fight
            or (int)CampusAction.AskToIgnore
            or (int)CampusAction.AskToWear
            or >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.Kiss
            or >= PlannerFirstGroupAction and <= PlannerGroupBefriendAction
            or PlannerTogetherForeverAction
            or PlannerMurderAction
            or (int)CampusAction.PublicSlap
            or (int)CampusAction.ResumeMeeting
            or PlannerStalkAction
            or PlannerStalkFromAfarAction
            or (int)CampusAction.SpecialDoorEncounter
            or (int)CampusAction.GroupEncounter ||
        CampusSocialState.IsRequestConversation(actionId) ||
        CampusSocialState.IsForcedConversation(actionId);

    private enum PassiveTrainingDestination
    {
        Library = 0,
        AthleticField = 1,
        ClubRoom = 2
    }

    private enum PassiveOperation
    {
        Prepare = 0,
        Wander = 1,
        Train = 2,
        GoHome = 3
    }

    internal readonly record struct ChoiceWeight(int Id, float Weight);

    private readonly record struct WeightedSelection(int Id, float Width);
}