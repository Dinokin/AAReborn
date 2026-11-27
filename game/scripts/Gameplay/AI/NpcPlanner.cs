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
    internal bool RequiresContactPursuit
    {
        get; init;
    }
}
internal readonly record struct NpcPlan(
    int Action,
    int? TargetSeat,
    int Room,
    int? AboutSeat = null)
{
    internal int? OrdinaryGroup
    {
        get; init;
    }
    internal int? OrderRoom
    {
        get; init;
    }
    internal CampusDeferredCommand? DisplacedCommand
    {
        get; init;
    }
}

internal readonly record struct CampusDeferredCommand(int Action, int? AboutSeat, int Group);

internal sealed partial class NpcPlanner(
    Func<int> draw,
    Func<string, string, byte[]?> readMember,
    CampusSchoolDay? schoolDay = null,
    Func<bool>? canPromptPublicSlap = null)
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

    private enum PassiveTrainingDestination
    {
        Library = 0,
        AthleticField = 1,
        ClubRoom = 2,
    }

    private enum PassiveOperation
    {
        Prepare = 0,
        Wander = 1,
        Train = 2,
        GoHome = 3,
    }

    private readonly float[][] _branch = OriginalPlannerTables.Read("03_00", readMember);
    private readonly float[][] _passive = OriginalPlannerTables.Read("04_00", readMember);
    private readonly float[][] _rooms = OriginalPlannerTables.Read("04_01", readMember);
    private readonly float[][] _groupFactors = OriginalPlannerTables.Read("05_00", readMember);
    private readonly int[][] _groups = OriginalPlannerTables.Read("05_01", readMember).Select(
        groupRow => groupRow
        .Where(
            tableValue =>
            {
                if (tableValue != (int)tableValue)
                {
                    return false;
                }

                int actionId = (int)tableValue;

                return IsOrdinary(actionId);
            })
        .Select(
            tableValue => (int)tableValue)
            .Distinct()
            .ToArray()).ToArray();
    private readonly float[][] _actionFactors = OriginalPlannerTables.Read("05_02", readMember);
    private readonly float[][] _targetFactors = OriginalPlannerTables.Read("05_03", readMember);
    private readonly Dictionary<int, OriginalActionColumns> _columns = OriginalPlannerTables.ReadActionColumns(IsOrdinary, readMember);
    private readonly Dictionary<int, byte> _pendingRetries = [];

    internal void ResetRetries()
    {
        _pendingRetries.Clear();
    }

    internal NpcPlan? Plan(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        CampusSocialState social,
        IReadOnlyList<NpcCandidate>? aboutCandidates = null)
    {
        if (!details.Roster.TryGetValue(actorSeat, out var member))
        {
            _pendingRetries.Remove(actorSeat);

            return null;
        }

        var targets = candidates.Where(
            candidate => candidate.Seat != actorSeat &&
            candidate.Room is >= 0 and < PlannerPublicRoomCount &&
            MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details) &&
            details.Roster.ContainsKey(candidate.Seat))
            .OrderBy(
                candidate => candidate.Seat)
            .ToArray();
        int rawSociability = social.Sociability(actorSeat);
        int sociability = Math.Clamp(rawSociability, 0, PlannerMaximumSociability);
        int moodAxis = EffectiveMoodAxis(actorSeat, social);
        byte retry = _pendingRetries.GetValueOrDefault(actorSeat);
        // 578080 retries both planners until success, incrementing an unsigned byte.
        // A degenerate/modded table can never succeed: yield one complete byte cycle
        // cooperatively, retaining state and probabilities instead of forcing passive.
        for (int attemptIndex = 0; attemptIndex < AttemptsPerUpdate; attemptIndex++, retry = unchecked((byte)(retry + 1)))
        {
            NpcPlan? selected;
            const int branchCount = 2;
            var branchWeights = new (int, float)[branchCount];
            var passiveCandidates = aboutCandidates ?? candidates;
            float passiveWeight = BranchWeight(
                PlannerPassiveBranch,
                retry,
                actorSeat,
                actorRoom,
                period,
                details,
                passiveCandidates,
                social);
            branchWeights[PlannerPassiveBranch] = (PlannerPassiveBranch, passiveWeight);
            var targetedCandidates = aboutCandidates ?? candidates;
            float targetedWeight = BranchWeight(
                PlannerTargetedBranch,
                retry,
                actorSeat,
                actorRoom,
                period,
                details,
                targetedCandidates,
                social);
            branchWeights[PlannerTargetedBranch] = (PlannerTargetedBranch, targetedWeight);
            int branch = Pick(branchWeights, drawWhenEmpty: true, fallback: PlannerPassiveBranch);
            if (branch == PlannerTargetedBranch)
            {
                var selectedTargets = aboutCandidates ?? targets;
                selected = TryTargeted(
                    actorSeat,
                    actorRoom,
                    period,
                    moodAxis,
                    sociability,
                    details,
                    targets,
                    selectedTargets,
                    social);
                // 579E1D ages selection history before checking whether the targeted attempt succeeded.
                social.AgeSelectionHistory(actorSeat);
                if (selected is { Action: (int)CampusAction.ResumeMeeting } meeting)
                    selected = RestoreMeetingCommand(meeting, targets, selectedTargets);
            }
            else
            {
                var selectedCandidates = aboutCandidates ?? candidates;
                selected = PlanPassive(
                    actorSeat,
                    actorRoom,
                    period,
                    details,
                    member,
                    selectedCandidates,
                    sociability,
                    moodAxis,
                    social);
            }

            if (selected is { } plan)
            {
                _pendingRetries.Remove(actorSeat);

                return plan;
            }
        }
        _pendingRetries[actorSeat] = retry;

        return null;

        NpcPlan? RestoreMeetingCommand(NpcPlan meeting, NpcCandidate[] recipients, IReadOnlyList<NpcCandidate> subjects)
        {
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
                if (!_restorationColumns.TryGetValue(saved.Action, out var columns))
                    return false;

                var coefficientRows = new SortedSet<int>();
                EmitActionFlags(coefficientRows, saved.Action, actorSeat, actorRoom, period, moodAxis, details, recipients, subjects, social);
                if (!Allows(_actionFactors, columns.ActionFactorColumn, coefficientRows) ||
                    !AllowsTarget(new NpcCandidate(recipient, meeting.Room), columns.Recipient, null))
                    return false;

                if (saved.AboutSeat is not { } about)
                    return true;
                if (columns.About is not { } aboutColumn)
                    return false;
                if (about == actorSeat)
                    return AllowsTarget(new(actorSeat, actorRoom), aboutColumn, recipient);

                return subjects.Any(candidate => candidate.Seat == about && AllowsTarget(candidate, aboutColumn, recipient));
            }

            bool AllowsTarget(NpcCandidate candidate, int column, int? conversationRecipient)
            {
                if (!MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details))
                    return false;

                var coefficientRows = new SortedSet<int>();
                EmitRecipientFlags(coefficientRows, saved.Action, column, actorSeat, candidate, conversationRecipient, period, moodAxis, details, social);
                const int aloneWithLovedTargetRow = 230;
                const int sameRoomLoveThreshold = 29;
                bool aloneWithTarget = actorRoom == candidate.Room && subjects.Count(other => other.Seat != actorSeat && other.Room == actorRoom) == 1;
                AddCoefficientRowIf(coefficientRows, aloneWithLovedTargetRow, aloneWithTarget && social.RelationshipCount(actorSeat, candidate.Seat, 0) > sameRoomLoveThreshold);

                return Allows(_targetFactors, column, coefficientRows);
            }
        }

    }

    private float BranchWeight(
        int branchColumn,
        int retry,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        CampusSocialState social)
    {
        int rawSociability = social.Sociability(actorSeat);
        int sociability = Math.Clamp(rawSociability, 0, PlannerMaximumSociability);
        int moodAxis = EffectiveMoodAxis(actorSeat, social);
        bool ready = UniformReady(actorSeat, period, details);
        var nearby = population.Where(
            candidate => candidate.Seat != actorSeat && candidate.Room == actorRoom).ToArray();
        bool waiting = social.HasOutgoingRoomReservation(actorSeat, actorRoom);
        bool reservedPersonPresent = social.OutgoingRoomReservationSeats(actorSeat, actorRoom)
            .Any(
                reservedSeat => population.Any(
                    candidate => candidate.Seat == reservedSeat && candidate.Room == actorRoom));
        float baseWeight = Factor(_branch, 0, branchColumn);
        var sociabilityFactors = _branch;
        int sociabilityRow = 1 + sociability;
        float sociabilityFactor = Factor(sociabilityFactors, sociabilityRow, branchColumn);
        float sociabilityWeight = baseWeight * sociabilityFactor;
        var moodFactors = _branch;
        int moodRow = 6 + moodAxis;
        float moodFactor = Factor(moodFactors, moodRow, branchColumn);
        float branchWeight = sociabilityWeight * moodFactor;

        void MultiplyFactor(int coefficientRow, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            branchWeight *= Factor(_branch, coefficientRow, branchColumn);
        }
        bool hasReservationElsewhere = social.HasAnyRoomReservation(actorSeat) && !social.HasRoomReservation(actorSeat, actorRoom);
        MultiplyFactor(15, hasReservationElsewhere);
        if (waiting)
        {
            bool reservedPersonAbsent = !reservedPersonPresent;
            MultiplyFactor(16, reservedPersonAbsent);
        }

        if (details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, GameSession.SeatCount).Any(
                datePartnerSeat => social.HasDatePromise(actorSeat, datePartnerSeat)))
        {
            int dateLocationRow = actorRoom == (int)CampusRoom.Station ? 18 : 17;
            MultiplyFactor(dateLocationRow, true);
        }

        bool hasLoverAndNearbyNonLover = Enumerable.Range(0, GameSession.SeatCount).Any(
            loverSeat => social.HasLover(actorSeat, loverSeat)) &&
            nearby.Any(
                nearbyCandidate => !social.HasLover(actorSeat, nearbyCandidate.Seat));
        MultiplyFactor(
            19,
            hasLoverAndNearbyNonLover);
        bool hasStrongNearbyAffinity = nearby.Any(
            nearbyCandidate => Affinity(actorSeat, nearbyCandidate.Seat, social) == 0);
        MultiplyFactor(
            20,
            hasStrongNearbyAffinity);
        bool hasPositiveNearbyAffinity = nearby.Any(
            nearbyCandidate => Affinity(actorSeat, nearbyCandidate.Seat, social) < 2);
        MultiplyFactor(
            21,
            hasPositiveNearbyAffinity);
        bool hasSingleNearbyCandidate = nearby.Length == 1;
        MultiplyFactor(22, hasSingleNearbyCandidate);
        bool hasNoPositiveRelationshipCounts = Enumerable.Range(0, GameSession.SeatCount).All(
            otherSeat =>
            social.RelationshipCount(actorSeat, otherSeat, 0) == 0 && social.RelationshipCount(actorSeat, otherSeat, 1) == 0);
        MultiplyFactor(
            23,
            hasNoPositiveRelationshipCounts);
        if (retry > 0)
        {
            int retryCoefficientRow = 23 + Math.Min(retry, PlannerRetryFactorLimit);
            MultiplyFactor(retryCoefficientRow, true);
        }

        const int completedDateHistoryType = 20;
        const int branchHistoryMaximumClassExclusive = 3;
        const int branchHistoryValueBoundary = 3;
        if (social.History(actorSeat, completedDateHistoryType).LastOrDefault(
            dateHistoryEntry => dateHistoryEntry.Class < branchHistoryMaximumClassExclusive) is { } latest)
        {
            int dateOutcomeRow = latest.Payload < branchHistoryValueBoundary ? 27 : 28;
            MultiplyFactor(dateOutcomeRow, true);
        }

        bool needsPreparation = !ready;
        MultiplyFactor(29, needsPreparation);
        float weightBeforeReservationPresence = branchWeight;
        var reservationPresenceFactors = _branch;
        int reservationPresenceColumn = branchColumn;
        bool waitingWithReservedPerson = waiting && reservedPersonPresent;
        branchWeight = Apply(
            weightBeforeReservationPresence,
            reservationPresenceFactors,
            30,
            reservationPresenceColumn,
            waitingWithReservedPerson);
        float weightBeforeEveningReadiness = branchWeight;
        var eveningReadinessFactors = _branch;
        int eveningReadinessColumn = branchColumn;
        bool hasRepeatedUnreadyEveningAttempts = period == CampusPeriod.Evening && !ready && social.PeriodSentAttempts(actorSeat) >= PlannerSentAttemptThreshold;
        branchWeight = Apply(
            weightBeforeEveningReadiness,
            eveningReadinessFactors,
            31,
            eveningReadinessColumn,
            hasRepeatedUnreadyEveningAttempts);
        float weightBeforeGoHomeRefusal = branchWeight;
        var goHomeRefusalFactors = _branch;
        int goHomeRefusalColumn = branchColumn;
        bool hasIncomingGoHomeRefusal = Enumerable.Range(0, GameSession.SeatCount).Any(
            otherSeat => social.RecentRefusals(otherSeat, actorSeat, (int)CampusAction.GoHome) != 0);
        branchWeight = Apply(
            weightBeforeGoHomeRefusal,
            goHomeRefusalFactors,
            32,
            goHomeRefusalColumn,
            hasIncomingGoHomeRefusal);
        float weightBeforeEveningOuting = branchWeight;
        var eveningOutingFactors = _branch;
        int eveningOutingColumn = branchColumn;
        bool hasAcceptedEveningOuting = details.Weekday != DayOfWeek.Sunday && period == CampusPeriod.Evening && ready &&
            Enumerable.Range((int)CampusAction.HaveFun, PlannerActivityInvitationCount).Any(
                outingActionId => social.PeriodConversationAcceptances(actorSeat, outingActionId, sent: false) != 0 ||
                social.PeriodConversationAcceptances(actorSeat, outingActionId, sent: true) != 0);
        branchWeight = Apply(
            weightBeforeEveningOuting,
            eveningOutingFactors,
            33,
            eveningOutingColumn,
            hasAcceptedEveningOuting);
        int refusals = social.PeriodSentRefusals(actorSeat);
        const int firstRefusalThreshold = 6;
        const int finalRefusalThreshold = 31;
        const int refusalBucketSize = 5;
        const int firstRefusalRow = 34;
        const int finalRefusalRow = 39;
        if (refusals >= firstRefusalThreshold)
        {
            float previousWeight = branchWeight;
            var refusalFactors = _branch;
            int refusalRow = refusals >= finalRefusalThreshold ? finalRefusalRow : firstRefusalRow + (refusals - firstRefusalThreshold) / refusalBucketSize;
            float refusalFactor = Factor(refusalFactors, refusalRow, branchColumn);
            branchWeight = previousWeight * refusalFactor;
        }

        return branchWeight;
    }

    private NpcPlan? TryTargeted(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        int moodAxis,
        int sociability,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        // 579A30 draws a group, an action, and a recipient. Action and recipient have separate acceptance rolls.
        var availableTargets = Array.Exists(targets, candidate => candidate.RequiresContactPursuit)
            ? Array.FindAll(targets, candidate => !candidate.RequiresContactPursuit)
            : targets;
        // 57A090 weighs every group before57A3E0 filters its actions. An empty
        // selected group fails its action draw and participates in the retry loop.
        global::System.Collections.Generic.IEnumerable<(int groupIndex, float)> weightedGroups = Enumerable.Range(0, _groups.Length)
            .Select(
                groupIndex =>
                {
                    float groupWeight = GroupWeight(
                        groupIndex,
                        actorSeat,
                        actorRoom,
                        period,
                        moodAxis,
                        sociability,
                        details,
                        targets,
                        social);

                    return (groupIndex, groupWeight);
                });
        int group = Pick(
            weightedGroups,
            lastAtBoundary: true,
            drawWhenEmpty: true,
            fallback: 0);
        if ((uint)group >= _groups.Length)
        {
            return null;
        }

        var actionWeights = _groups[group].Where(
            IsEnabled)
            .Select(
                candidateActionId =>
                {
                    float actionWeight = ActionWeight(
                        candidateActionId,
                        actorSeat,
                        actorRoom,
                        period,
                        moodAxis,
                        details,
                        targets,
                        subjects,
                        social);

                    return (Id: candidateActionId, Weight: actionWeight);
                })
            .ToArray();
        var actionSelection = PickWeighted(actionWeights, drawWhenEmpty: true);
        int actionId = actionSelection.Id;
        float actionWidth = actionSelection.Width;
        if (actionId < 0 || !Accepted(actionWidth))
        {
            return null;
        }

        var columns = _columns[actionId];
        bool groupAction = CampusGroupRules.Supports(actionId);
        var recipientTargets = CampusAutonomy.IsPublicContactPursuitAction(actionId) ? targets : availableTargets;
        if (actionId is PlannerStalkAction or PlannerStalkFromAfarAction)
            recipientTargets = subjects.Where(CanObserveTarget).OrderBy(candidate => candidate.Seat).ToArray();

        var recipientWeights = recipientTargets.Where(
            candidate => groupAction || CanTarget(candidate))
            .Select(
                candidate =>
                {
                    int recipientSeat = candidate.Seat;
                    float recipientWeight = RecipientWeightInWorld(
                        actionId,
                        columns.Recipient,
                        actorSeat,
                        candidate,
                        null,
                        period,
                        moodAxis,
                        details,
                        social,
                        actorRoom,
                        subjects);

                    return (Id: recipientSeat, Weight: recipientWeight);
                })
            .ToArray();
        var recipientSelection = PickWeighted(recipientWeights, drawWhenEmpty: true);
        int recipient = recipientSelection.Id;
        float recipientWidth = recipientSelection.Width;
        if (recipient < 0 || !Accepted(recipientWidth))
        {
            return null;
        }

        // 517DD0 clears the selected recipient for action 117, which builds a local proposal.
        if (actionId == (int)CampusAction.GroupEncounter)
            return new NpcPlan(actionId, null, actorRoom);

        if (groupAction && actionId != PlannerGroupBefriendAction)
        {
            int destination = CampusGroupRules.Destination(actionId, actorSeat, details);

            return destination is >= 0 and < PlannerPublicRoomCount && recipientTargets.Any(
                groupCandidate =>
                {
                    int groupActionId = actionId;
                    int groupInitiatorSeat = actorSeat;
                    int groupInitiatorRoom = actorRoom;
                    global::AAReborn.Gameplay.AI.NpcCandidate groupInviteCandidate = groupCandidate;
                    global::AAReborn.Gameplay.Class.ClassData classDetails = details;
                    bool includeManualPlayer = !GameSession.EffectiveAutoPlayer;

                    return CampusGroupRules.CanInvite(
                        groupActionId,
                        groupInitiatorSeat,
                        groupInitiatorRoom,
                        groupInviteCandidate,
                        classDetails,
                        includeManualPlayer: includeManualPlayer);
                })
                ? new NpcPlan(actionId, null, destination) : null;
        }

        int? about = null;
        if (columns.About is { } aboutColumn)
        {
            var others = subjects.Where(
                candidate => candidate.Seat != recipient && candidate.Seat != actorSeat &&
                candidate.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(candidate.Seat));
            if (columns.AboutSelf is not null)
            {
                var self = new NpcCandidate(actorSeat, actorRoom);
                others = others.Append(self);
            }

            global::System.Collections.Generic.IEnumerable<(int Seat, float)> weightedTopicSubjects = others.OrderBy(
                candidate => candidate.Seat)
                .Select(
                    candidate =>
                    {
                        int subjectSeat = candidate.Seat;
                        int topicActionId = actionId;
                        int recipientColumn = candidate.Seat == actorSeat ? columns.AboutSelf!.Value : aboutColumn;
                        float subjectWeight = RecipientWeightInWorld(
                            topicActionId,
                            recipientColumn,
                            actorSeat,
                            candidate,
                            recipient,
                            period,
                            moodAxis,
                            details,
                            social,
                            actorRoom,
                            subjects);

                        return (subjectSeat, subjectWeight);
                    });
            int chosen = Pick(
                weightedTopicSubjects,
                lastAtBoundary: true,
                drawWhenEmpty: true);
            if (chosen < 0 || !groupAction && !CanSelectAbout(chosen))
            {
                return null;
            }

            about = chosen;
        }
        // 517F10 writes the second selector output into A.38 for the introduction task.
        if (actionId == PlannerGroupBefriendAction)
        {
            return new NpcPlan(
                actionId,
                null,
                actorRoom,
                about);
        }

        int selectedActionId = actionId;
        int? selectedTargetSeat = recipient;
        int selectedTargetRoom = recipientTargets.First(
            candidate => candidate.Seat == recipient).Room;

        return new NpcPlan(
            selectedActionId,
            selectedTargetSeat,
            selectedTargetRoom,
            about)
        {
            OrdinaryGroup = group
        };

        bool CanObserveTarget(NpcCandidate candidate)
        {
            return candidate.Seat != actorSeat && candidate.Room is >= 0 and < PlannerPublicRoomCount &&
                details.Roster.ContainsKey(candidate.Seat) && MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details);
        }

        bool CanSelectAbout(int chosen)
        {
            return actionId switch
            {
                (int)CampusAction.AskToIgnore or (int)CampusAction.AskAboutSexWithSomeone => social.CanResolveConflict(
                actionId,
                actorSeat,
                recipient,
                chosen),
                (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanResolveConcernReport(
                actionId,
                actorSeat,
                recipient,
                chosen),
                _ => social.CanAttemptAbout(
                actionId,
                actorSeat,
                recipient,
                chosen)
            };
        }

        bool CanTarget(NpcCandidate candidate)
        {
            return actionId switch
            {
                (int)CampusAction.ResumeMeeting or (int)CampusAction.SpecialDoorEncounter => true,
                PlannerStalkAction or PlannerStalkFromAfarAction => true, //579A30 emits one-sided movement tasks, with no social response.
                (int)CampusAction.Insult => social.CanResolveConflict(actionId, actorSeat, candidate.Seat) && !social.HasFightIgnoreHistory(candidate.Seat, actorSeat),
                (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear => (candidate.Seat != details.PlayerSeat || GameSession.EffectiveAutoPlayer) &&
                    social.CanPlanPublicCommand(actionId, actorSeat, candidate.Seat),
                (int)CampusAction.Fight => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
                (int)CampusAction.RecruitToClub or (int)CampusAction.InviteOnDate or (int)CampusAction.AskToBeLovers or (int)CampusAction.BreakUp => social.CanResolveNpcRomance(
                    actionId,
                    actorSeat,
                    candidate.Seat,
                    details,
                    candidate.Room),
                >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss =>
                    social.CanResolvePublicAffection(actionId, actorSeat, candidate.Seat),
                (int)CampusAction.AskAboutSexWithSomeone or (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanPlanConcernReport(actionId, actorSeat, candidate.Seat),
                PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction or PlannerStopFollowingAction => social.CanResolveAutomaticAlias(actionId, actorSeat, candidate.Seat),
                _ when CampusSocialState.IsForcedConversation(actionId) => social.CanResolveAutomaticAlias(actionId, actorSeat, candidate.Seat),
                _ when CampusSocialState.IsRequestConversation(actionId) => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
                (int)CampusAction.PublicSlap => candidate.Seat == details.PlayerSeat && !GameSession.EffectiveAutoPlayer
                    ? canPromptPublicSlap?.Invoke() == true && social.CanBeginManualPublicSlap(actorSeat, candidate.Seat)
                    : social.CanResolvePublicSlap(actorSeat, candidate.Seat),
                >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke => (candidate.Seat != details.PlayerSeat || GameSession.EffectiveAutoPlayer) && social.CanAttempt(actionId, actorSeat, candidate.Seat),
                PlannerTogetherForeverAction or PlannerMurderAction => social.CanPlanSpecialAttack(
                    actionId,
                    actorSeat,
                    candidate.Seat,
                    details.Weekday,
                    period),
                PlannerPregnancyRevealAction => social.PregnancyReveal(actorSeat, candidate.Seat) is not null,
                (int)CampusAction.Confess => social.CanResolveRomance(
                    actionId,
                    actorSeat,
                    candidate.Seat,
                    details,
                    candidate.Room),
                _ when CampusSocialState.IsEncounterConversation(actionId) => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
                _ => social.CanAttempt(actionId, actorSeat, candidate.Seat),
            };
        }

        bool IsEnabled(int candidateActionId)
        {
            if (!_columns.ContainsKey(candidateActionId))
            {
                return false;
            }

            if (CampusGroupRules.Supports(candidateActionId))
            {
                return !Setting("disable_everyone_actions") &&
                    (candidateActionId != (int)CampusAction.GroupEncounter || !Setting("disable_intimate_actions"));
            }

            if (CampusSocialState.IsEncounterConversation(candidateActionId))
            {
                return IsEncounterEnabled(candidateActionId);
            }

            switch (candidateActionId)
            {
                case (int)CampusAction.Insult:
                    return !Setting("disable_insults_and_rumors");
                case (int)CampusAction.Fight or (int)CampusAction.PublicSlap:
                    return !Setting("disable_violence");
                case (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear:
                    return !Setting("disable_commands");
                case (int)CampusAction.RecruitToClub:
                    return !Setting("disable_club_invitations");
                case (int)CampusAction.AskToBeLovers:
                    return !Setting("disable_ask_to_be_lover");
                case (int)CampusAction.BreakUp or (int)CampusAction.ForcedBreakUp or (int)CampusAction.AnnounceCheating:
                    return !Setting("disable_breakup");
                case >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug:
                    return !Setting("disable_close_contact");
                case (int)CampusAction.GoHome:
                    return !Setting("prevent_npc_going_home");
                case (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.SkipClassWithEncounter or (int)CampusAction.SkipClassSurpriseEncounter or
                    (int)CampusAction.LewdReward or (int)CampusAction.UnpromptedEncounter or (int)CampusAction.SpecialDoorEncounter:
                    return !Setting("disable_sexual_acts_outside_scenes");
                case PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction:
                    bool closeContactEnabled = !Setting("disable_close_contact");
                    bool departureEnabled = candidateActionId != PlannerGoodbyeKissAction || !Setting("prevent_npc_going_home");

                    return closeContactEnabled && departureEnabled;
                case PlannerTogetherForeverAction or PlannerMurderAction:
                    foreach (var candidate in availableTargets)
                    {
                        if (social.CanPlanSpecialAttack(
                            candidateActionId,
                            actorSeat,
                            candidate.Seat,
                            details.Weekday,
                            period))
                        {
                            return true;
                        }
                    }

                    return false;
                case PlannerPregnancyRevealAction:
                    return CanPlanPregnancyReveal(actorSeat, availableTargets, social);
                case (int)CampusAction.InviteOnDate or (int)CampusAction.Confess or (int)CampusAction.ResumeMeeting or PlannerStopFollowingAction or PlannerStalkAction or PlannerStalkFromAfarAction:
                    return true;
                case var forced when CampusSocialState.IsForcedConversation(forced):
                case var requested when CampusSocialState.IsRequestConversation(requested):
                    return true;
                default:
                    bool supported = social.SupportsAction(candidateActionId);
                    bool isDisabledBadRumor = candidateActionId == (int)CampusAction.SpreadBadRumor && Setting("disable_insults_and_rumors");

                    return supported && !isDisabledBadRumor;
            }
        }
    }

    private NpcPlan? PlanPassive(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        RosterMember member,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int moodAxis,
        CampusSocialState social)
    {
        int trainingClubRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;
        // 585C00/585D80: prepare, wander, train, or leave. Readiness is reset each period.
        const int operationCount = 4;
        var operationWeights = new (int, float)[operationCount];
        float preparationWeight = 0;
        if (schoolDay is not null)
        {
            preparationWeight = OperationWeight(
                (int)PassiveOperation.Prepare,
                actorSeat,
                actorRoom,
                period,
                details,
                candidates,
                moodAxis,
                social);
        }
        operationWeights[0] = ((int)PassiveOperation.Prepare, preparationWeight);
        float wanderWeight = OperationWeight(
            (int)PassiveOperation.Wander,
            actorSeat,
            actorRoom,
            period,
            details,
            candidates,
            moodAxis,
            social);
        operationWeights[1] = ((int)PassiveOperation.Wander, wanderWeight);
        float trainingWeight = 0;
        if (!Setting("disable_training_study_and_clubs"))
        {
            trainingWeight = OperationWeight(
                (int)PassiveOperation.Train,
                actorSeat,
                actorRoom,
                period,
                details,
                candidates,
                moodAxis,
                social);
        }
        operationWeights[2] = ((int)PassiveOperation.Train, trainingWeight);
        float departureWeight = 0;
        if (schoolDay is not null && !Setting("prevent_npc_going_home"))
        {
            departureWeight = OperationWeight(
                (int)PassiveOperation.GoHome,
                actorSeat,
                actorRoom,
                period,
                details,
                candidates,
                moodAxis,
                social);
        }
        operationWeights[3] = ((int)PassiveOperation.GoHome, departureWeight);
        int selectedOperation = Pick(operationWeights);
        if (selectedOperation < 0)
        {
            return null;
        }

        switch ((PassiveOperation)selectedOperation)
        {
            case PassiveOperation.Prepare:
                int preparationRoom = (int)CampusRoom.MaleLockerRoom + member.Gender;

                return new(PlannerPrepareForPeriodAction, null, preparationRoom);
            case PassiveOperation.GoHome:
                int homeRoom = (int)CampusRoom.MaleHome + member.Gender;

                return new((int)CampusAction.None, null, homeRoom);
            case PassiveOperation.Train:
                return PlanPassiveTraining(
                    actorSeat,
                    details,
                    social,
                    trainingClubRoom);
            case PassiveOperation.Wander:
            default:
                return PlanPassiveWander(
                    actorSeat,
                    actorRoom,
                    period,
                    details,
                    candidates,
                    sociability,
                    moodAxis,
                    social);
        }
    }

    private NpcPlan PlanPassiveTraining(
        int actorSeat,
        ClassData details,
        CampusSocialState social,
        int trainingClubRoom)
    {
        global::System.Collections.Generic.IEnumerable<(int trainingKind, float)> weightedTrainingChoices = Enumerable.Range(0, PlannerRecommendationCount).Select(
            trainingKind =>
            {
                float trainingWeight = TrainingWeight(
                    trainingKind,
                    actorSeat,
                    details,
                    social);

                return (trainingKind, trainingWeight);
            });
        int exercise = Pick(
            weightedTrainingChoices);

        // 585C00 uses the final else for selector result2 and failure-1 alike.
        int trainingActionId = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => PlannerSoloIntelligenceTrainingAction,
            PassiveTrainingDestination.AthleticField => PlannerSoloStrengthTrainingAction,
            PassiveTrainingDestination.ClubRoom => PlannerSoloClubTrainingAction,
            _ => PlannerSoloClubTrainingAction,
        };
        int trainingDestinationRoom = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => (int)CampusRoom.Library,
            PassiveTrainingDestination.AthleticField => (int)CampusRoom.AthleticField,
            PassiveTrainingDestination.ClubRoom => trainingClubRoom,
            _ => trainingClubRoom,
        };

        return new(trainingActionId, null,
            trainingDestinationRoom);
    }

    private NpcPlan PlanPassiveWander(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int moodAxis,
        CampusSocialState social)
    {
        // 586980 weighs all40 public rooms. Gender changes04_01 factors rather
        // than hard-excluding the other changing/bathroom rooms.
        global::System.Collections.Generic.IEnumerable<(int roomId, float)> weightedRooms = Enumerable.Range(0, PlannerPublicRoomCount)
            .Select(
                roomId =>
                {
                    float roomWeight = RoomWeight(
                        roomId,
                        actorSeat,
                        actorRoom,
                        period,
                        details,
                        candidates,
                        sociability,
                        moodAxis,
                        social);

                    return (roomId, roomWeight);
                });
        int destination = Pick(
            weightedRooms);

        int destinationRoom = destination < 0 ? actorRoom : destination;

        return new((int)CampusAction.None, null, destinationRoom);
    }

    private float OperationWeight(
        int operationColumn,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        int moodAxis,
        CampusSocialState social)
    {
        var member = details.Roster[actorSeat];
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        const int completedDateHistoryType = 20;
        const int operationHistoryMaximumClassExclusive = 3;
        const int directEncouragementKindCount = 2;
        bool ready = UniformReady(actorSeat, period, details);
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        bool[] acceptedEncouragements = Enumerable.Range((int)CampusAction.EncourageStudy, PlannerRecommendationCount)
            .Select(
                encouragementActionId =>
            social.DailyConversationAcceptances(actorSeat, encouragementActionId, sent: false) != 0)
            .ToArray();
        float baseWeight = Factor(_passive, 0, operationColumn);
        var moodTable = _passive;
        int moodRow = 1 + moodAxis;
        float moodWeight = Factor(moodTable, moodRow, operationColumn);
        float operationWeight = baseWeight * moodWeight;
        float weightBeforeSeriousTrait = operationWeight;
        float[][] seriousTraitFactors = _passive;
        int seriousTraitColumn = operationColumn;
        bool hasSeriousTrait = social.HasTrait(actorSeat, 14);
        operationWeight = Apply(
            weightBeforeSeriousTrait,
            seriousTraitFactors,
            10,
            seriousTraitColumn,
            hasSeriousTrait);
        float weightBeforeDiligentTrait = operationWeight;
        float[][] diligentTraitFactors = _passive;
        int diligentTraitColumn = operationColumn;
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        operationWeight = Apply(
            weightBeforeDiligentTrait,
            diligentTraitFactors,
            11,
            diligentTraitColumn,
            hasDiligentTrait);
        float weightBeforePeriodFactor = operationWeight;
        float[][] periodFactors = _passive;
        int periodColumn = operationColumn;
        bool isNotEvening = period != CampusPeriod.Evening;
        operationWeight = Apply(
            weightBeforePeriodFactor,
            periodFactors,
            12,
            periodColumn,
            isNotEvening);
        var readinessFactors = _passive;
        int readinessRow = ready ? 14 : 13;
        operationWeight *= Factor(readinessFactors, readinessRow, operationColumn);

        void MultiplyFactor(int coefficientRow, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            operationWeight *= Factor(_passive, coefficientRow, operationColumn);
        }
        bool hasAcceptedEncouragement = acceptedEncouragements.Any(
            wasAccepted => wasAccepted);
        MultiplyFactor(
            15,
            hasAcceptedEncouragement);
        bool hasAnyRoomReservation = social.HasAnyRoomReservation(actorSeat);
        MultiplyFactor(16, hasAnyRoomReservation);
        bool hasSundayMorningDatePromise = sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, GameSession.SeatCount).Any(
                datePartnerSeat => social.HasDatePromise(actorSeat, datePartnerSeat));
        MultiplyFactor(
            17,
            hasSundayMorningDatePromise);
        if (period == CampusPeriod.Evening)
        {
            if (!sunday && population.Count(
                candidate => candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome) >= details.Roster.Count / 2)
            {
                MultiplyFactor(18, true);
            }

            var strong = population.Where(
                candidate => social.RelationshipLevel(actorSeat, candidate.Seat, 0) == 0 ||
                social.RelationshipLevel(actorSeat, candidate.Seat, 1) == 0).ToArray();
            var moderate = population.Where(
                candidate => social.RelationshipLevel(actorSeat, candidate.Seat, 0) == 1 ||
                social.RelationshipLevel(actorSeat, candidate.Seat, 1) == 1).ToArray();
            bool allPositiveContactsAtHome = strong.Length + moderate.Length > 0 &&
                strong.Concat(moderate).All(
                    candidate => candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome);
            MultiplyFactor(
                19,
                allPositiveContactsAtHome);
            bool hasStrongContactAwayFromHome = strong.Any(
                candidate => candidate.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome));
            MultiplyFactor(
                20,
                hasStrongContactAwayFromHome);
            bool hasModerateContactAwayFromHome = moderate.Any(
                candidate => candidate.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome));
            MultiplyFactor(
                21,
                hasModerateContactAwayFromHome);
        }
        bool isInOwnLockerOrShower = actorRoom == (int)CampusRoom.MaleLockerRoom + member.Gender || actorRoom == (int)CampusRoom.MaleShower + member.Gender;
        MultiplyFactor(22, isInOwnLockerOrShower);
        bool hasRecentSundayDateOutcome = sunday && period == CampusPeriod.Evening && social.History(actorSeat, completedDateHistoryType).Any(
            dateHistoryEntry => dateHistoryEntry.Class < operationHistoryMaximumClassExclusive);
        MultiplyFactor(
            23,
            hasRecentSundayDateOutcome);
        for (int encouragementKind = 0; encouragementKind < directEncouragementKindCount; encouragementKind++)
        {
            if (acceptedEncouragements[encouragementKind])
            {
                var encouragementFactors = _passive;
                int encouragementRow = 24 + encouragementKind;
                operationWeight *= Factor(encouragementFactors, encouragementRow, operationColumn);
            }
        }

        MultiplyFactor(26, acceptedEncouragements[2]);
        bool isTeacher = actorSeat == GameSession.TeacherSeat;
        MultiplyFactor(27, isTeacher);
        bool hasLoverAwayOnWeekday = !sunday && population.Any(
            candidate => candidate.Seat != actorSeat &&
            social.HasLover(actorSeat, candidate.Seat) && candidate.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome));
        MultiplyFactor(
            28,
            hasLoverAwayOnWeekday);
        int attempts = social.PeriodSentAttempts(actorSeat);
        if (period == CampusPeriod.Evening)
        {
            bool hasRepeatedUnreadyAttempts = !ready && attempts >= PlannerSentAttemptThreshold;
            MultiplyFactor(29, hasRepeatedUnreadyAttempts);
            bool hasAcceptedOutingWhileReady = ready && new[]
                {
                    (int)CampusAction.HaveFun,
                    (int)CampusAction.GoEat,
                    (int)CampusAction.GoToKaraoke,
                    (int)CampusAction.GroupHaveFun,
                    (int)CampusAction.GroupGoEat,
                    (int)CampusAction.GroupGoToKaraoke
                }.Any(
                    outingActionId =>
                social.DailyConversationAcceptances(actorSeat, outingActionId, sent: false) != 0 ||
                social.DailyConversationAcceptances(actorSeat, outingActionId, sent: true) != 0);
            MultiplyFactor(
                30,
                hasAcceptedOutingWhileReady);
        }
        if (clubCategory <= PlannerLastPhysicalClubCategory && !ready && attempts < PlannerSentAttemptThreshold)
        {
            operationWeight *= Factor(_passive, 31, operationColumn);
        }

        return NativeIntegerWeight(operationWeight);
    }

    private float TrainingWeight(
        int trainingColumn,
        int actorSeat,
        ClassData details,
        CampusSocialState social)
    {
        // 586FF0 reads the first14 rows of the room table for training, too.
        var member = details.Roster[actorSeat];
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        float trainingWeight = Factor(_rooms, 0, trainingColumn);
        const int daysPerWeek = 7;
        const int trainingWeekStride = 2;
        int elapsedDays = details.CycleDay - 1;
        int week = Math.Max(elapsedDays, 0) / daysPerWeek;
        if (week is 1 or 3 or 5)
        {
            var weekFactors = _rooms;
            int weekRow = 1 + (week - 1) / trainingWeekStride;
            trainingWeight *= Factor(weekFactors, weekRow, trainingColumn);
        }

        var categoryFactors = _rooms;
        int categoryRow = clubCategory switch
        {
            < PlannerPhysicalClubCategoryCount => 4,
            < PlannerLastClubCategory => 5,
            _ => 6,
        };
        trainingWeight *= Factor(categoryFactors, categoryRow, trainingColumn);
        for (int encouragementKind = 0; encouragementKind < PlannerRecommendationCount; encouragementKind++)
        {
            int encouragementActionId = (int)CampusAction.EncourageStudy + encouragementKind;
            if (social.DailyConversationAcceptances(actorSeat, encouragementActionId, sent: false) != 0)
            {
                var encouragementFactors = _rooms;
                int encouragementRow = 7 + encouragementKind;
                trainingWeight *= Factor(encouragementFactors, encouragementRow, trainingColumn);
            }
        }

        for (int recommendationKind = 0; recommendationKind < PlannerRecommendationCount; recommendationKind++)
        {
            float weightBeforeRecommendation = trainingWeight;
            float[][] recommendationFactors = _rooms;
            int recommendationRow = 10 + recommendationKind;
            int recommendationColumn = trainingColumn;
            bool hasTrainingRecommendation = social.HasTrainingRecommendation(actorSeat, recommendationKind);
            trainingWeight = Apply(
                weightBeforeRecommendation,
                recommendationFactors,
                recommendationRow,
                recommendationColumn,
                hasTrainingRecommendation);
        }

        float weightBeforeDiligentTrait = trainingWeight;
        float[][] diligentTraitFactors = _rooms;
        int diligentTraitColumn = trainingColumn;
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        float adjustedTrainingWeight = Apply(
            weightBeforeDiligentTrait,
            diligentTraitFactors,
            13,
            diligentTraitColumn,
            hasDiligentTrait);

        return NativeIntegerWeight(adjustedTrainingWeight);
    }

    private float RoomWeight(
        int candidateRoom,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int moodAxis,
        CampusSocialState social)
    {
        var member = details.Roster[actorSeat];
        int gender = member.Gender;
        int clubActivityRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        bool ready = UniformReady(actorSeat, period, details);
        bool empty = candidateRoom != actorRoom && !candidates.Any(
            candidate => candidate.Room == candidateRoom);
        int weekdayIndex = (int)details.Weekday;
        float destinationWeight = Factor(_rooms, 0, candidateRoom);
        var weekdayFactors = _rooms;
        int weekdayCoefficientRow = actorSeat == GameSession.TeacherSeat ? 11 : weekdayIndex == (int)DayOfWeek.Sunday ? 10 : period == CampusPeriod.BeforeClass ? 1 : 1 + weekdayIndex;
        destinationWeight *= Factor(weekdayFactors, weekdayCoefficientRow, candidateRoom);
        // 586BD6 calls51A500(room,1), then selects each reserved/unreserved
        // pair by actor gender. Both request vectors1AC and1CC participate.
        var reservationFactors = _rooms;
        int reservationBaseRow = social.HasRoomReservation(actorSeat, candidateRoom) ? 13 : 15;
        int reservationRow = reservationBaseRow + gender;
        destinationWeight *= Factor(reservationFactors, reservationRow, candidateRoom);
        float weightBeforeDatePromise = destinationWeight;
        float[][] datePromiseFactors = _rooms;
        int datePromiseColumn = candidateRoom;
        bool hasSundayMorningDatePromise = weekdayIndex == (int)DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, GameSession.SeatCount).Any(
                datePartnerSeat => social.HasDatePromise(actorSeat, datePartnerSeat));
        destinationWeight = Apply(
            weightBeforeDatePromise,
            datePromiseFactors,
            17,
            datePromiseColumn,
            hasSundayMorningDatePromise);
        float weightBeforeHungryTrait = destinationWeight;
        float[][] hungryTraitFactors = _rooms;
        int hungryTraitColumn = candidateRoom;
        bool hasAlwaysHungryTrait = social.HasTrait(actorSeat, 23);
        destinationWeight = Apply(
            weightBeforeHungryTrait,
            hungryTraitFactors,
            18,
            hungryTraitColumn,
            hasAlwaysHungryTrait);
        float weightBeforeDiligentTrait = destinationWeight;
        float[][] diligentTraitFactors = _rooms;
        int diligentTraitColumn = candidateRoom;
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        destinationWeight = Apply(
            weightBeforeDiligentTrait,
            diligentTraitFactors,
            19,
            diligentTraitColumn,
            hasDiligentTrait);
        float weightBeforeLockerLocation = destinationWeight;
        float[][] lockerLocationFactors = _rooms;
        int lockerLocationColumn = candidateRoom;
        bool isInOwnLockerRoom = actorRoom == (int)CampusRoom.MaleLockerRoom + gender;
        destinationWeight = Apply(
            weightBeforeLockerLocation,
            lockerLocationFactors,
            20,
            lockerLocationColumn,
            isInOwnLockerRoom);
        float weightBeforeShowerLocation = destinationWeight;
        float[][] showerLocationFactors = _rooms;
        int showerLocationColumn = candidateRoom;
        bool isInOwnShower = actorRoom == (int)CampusRoom.MaleShower + gender;
        destinationWeight = Apply(
            weightBeforeShowerLocation,
            showerLocationFactors,
            21,
            showerLocationColumn,
            isInOwnShower);
        float weightBeforeRestroomLocation = destinationWeight;
        float[][] restroomLocationFactors = _rooms;
        int restroomLocationColumn = candidateRoom;
        bool isInOwnRestroom = actorRoom == (int)CampusRoom.MaleRestroom + gender;
        destinationWeight = Apply(
            weightBeforeRestroomLocation,
            restroomLocationFactors,
            22,
            restroomLocationColumn,
            isInOwnRestroom);
        if (candidateRoom == clubActivityRoom && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
        {
            var clubPeriodFactors = _rooms;
            int clubPeriodRow = period == CampusPeriod.BeforeClass ? 23 : 24;
            destinationWeight *= Factor(clubPeriodFactors, clubPeriodRow, candidateRoom);
        }

        if (sociability <= 1 && empty)
        {
            var emptyRoomFactors = _rooms;
            int emptyRoomRow = 25 + sociability;
            destinationWeight *= Factor(emptyRoomFactors, emptyRoomRow, candidateRoom);
        }

        if (social.HasTrait(actorSeat, 31) && moodAxis == PlannerArousedMoodAxis && period == CampusPeriod.Evening)
        {
            var moodFactors = _rooms;
            int moodRoomRow = empty ? 28 + gender : 27;
            destinationWeight *= Factor(moodFactors, moodRoomRow, candidateRoom);
        }

        var genderFactors = _rooms;
        int genderRow = 32 + gender;
        destinationWeight *= Factor(genderFactors, genderRow, candidateRoom);
        float weightBeforeSweatyTrait = destinationWeight;
        float[][] sweatyTraitFactors = _rooms;
        int sweatyTraitRow = 34 + gender;
        int sweatyTraitColumn = candidateRoom;
        bool hasSweatyTrait = social.HasTrait(actorSeat, 32);
        destinationWeight = Apply(
            weightBeforeSweatyTrait,
            sweatyTraitFactors,
            sweatyTraitRow,
            sweatyTraitColumn,
            hasSweatyTrait);
        if (weekdayIndex != (int)DayOfWeek.Sunday && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
        {
            var uniformFactors = _rooms;
            int uniformBaseRow = clubCategory >= PlannerPhysicalClubCategoryCount ? 36 : !ready ? 38 : 40;
            int uniformRow = uniformBaseRow + (period == CampusPeriod.Evening ? 1 : 0);
            destinationWeight *= Factor(uniformFactors, uniformRow, candidateRoom);
        }

        const int fightOutcomeHistoryType = 30;
        const int fightLossPayload = 1;
        const int roomHistoryMaximumClassExclusive = 2;
        bool hasRecentFightLoss = social.History(actorSeat, fightOutcomeHistoryType).Any(
            historyEntry => historyEntry.Class < roomHistoryMaximumClassExclusive && historyEntry.Payload == fightLossPayload);
        destinationWeight = Apply(
            destinationWeight,
            _rooms,
            42,
            candidateRoom,
            hasRecentFightLoss);

        return NativeIntegerWeight(destinationWeight);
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
            _ => 0,
        };
    }

    private static int EffectiveMoodAxis(int actorSeat, CampusSocialState social)
    {
        if (Setting("everyone_in_mood"))
        {
            return PlannerArousedMoodAxis;
        }

        int moodAxis = social.MoodAxis(actorSeat);

        return Math.Clamp(moodAxis, 0, PlannerMaximumMoodAxis);
    }

    private bool HasVisitedClassroom(int actorSeat, int actorRoom)
    {
        return actorRoom == (int)CampusRoom.Classroom || schoolDay?.HasVisitedClassroom(actorSeat) == true;
    }

    private static bool Setting(string settingKey)
    {
        return GameSettings.Instance?.GetValue("additional", settingKey).AsBool() == true;
    }

    private bool Accepted(float selectedIntervalWidth)
    {
        // 57A3E0/579A30 draw before rejecting a selected zero-width interval.
        float roll = CampusRandom.ToUnit(draw()) * PlannerAcceptanceScale;

        // 57A940..57A958 rejects zero, then rejects only width < roll.
        // Its unordered comparison is distinct from a positive-width gate.
        return selectedIntervalWidth != 0 && !(roll > selectedIntervalWidth);
    }

    private int Pick(
        IEnumerable<(int Id, float Weight)> candidates,
        bool lastAtBoundary = false,
        bool drawWhenEmpty = false,
        int fallback = -1)
    {
        return PickWeighted(
            candidates,
            lastAtBoundary,
            drawWhenEmpty,
            fallback).Id;
    }

    private readonly record struct WeightedSelection(int Id, float Width);

    private WeightedSelection PickWeighted(
        IEnumerable<(int Id, float Weight)> candidates,
        bool lastAtBoundary = false,
        bool drawWhenEmpty = false,
        int fallback = -1)
    {
        float selectedWidth = 0;
        var choices = candidates.Where(
            candidate => candidate.Weight > 0).ToArray();
        if (choices.Length == 0)
        {
            if (drawWhenEmpty)
            {
                _ = draw();
            }

            return new(fallback, selectedWidth);
        }
        float total = 0;
        foreach (var choice in choices)
        {
            total += choice.Weight;
        }

        float drawThreshold = CampusRandom.ToUnit(draw()) * total;
        float intervalEnd = 0;
        int selected = fallback;
        foreach (var choice in choices)
        {
            float intervalStart = intervalEnd;
            intervalEnd += choice.Weight;
            if (!(drawThreshold >= intervalStart && drawThreshold <= intervalEnd))
            {
                continue;
            }
            // 57A3E0/579A30 accept against the stored float interval's width.
            selectedWidth = intervalEnd - intervalStart;
            if (!lastAtBoundary)
            {
                return new(choice.Id, selectedWidth);
            }

            selected = choice.Id;
        }

        return new(selected, selectedWidth);
    }

    private static float NativeIntegerWeight(float floatWeight)
    {
        return CampusAiMath.RoundWeight(floatWeight);
    }

    private static float Apply(
        float currentWeight,
        float[][] table,
        int coefficientRow,
        int coefficientColumn,
        bool enabled)
    {
        return enabled ? currentWeight * Factor(table, coefficientRow, coefficientColumn) : currentWeight;
    }

    private static float Factor(float[][] table, int coefficientRow, int coefficientColumn)
    {
        return (uint)coefficientRow < table.Length && (uint)coefficientColumn < table[coefficientRow].Length ? table[coefficientRow][coefficientColumn] : 0;
    }

    private static bool IsOrdinary(int actionId)
    {
        return CampusSocialState.IsEncounterConversation(actionId) ||
        actionId is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.Insult or (int)CampusAction.Fight or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.Kiss or >= PlannerFirstGroupAction and <= PlannerGroupBefriendAction or PlannerTogetherForeverAction or PlannerMurderAction or PlannerPregnancyRevealAction or (int)CampusAction.PublicSlap or PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction or PlannerStopFollowingAction or (int)CampusAction.ResumeMeeting or PlannerStalkAction or PlannerStalkFromAfarAction or (int)CampusAction.SpecialDoorEncounter or (int)CampusAction.GroupEncounter || CampusSocialState.IsRequestConversation(actionId) || CampusSocialState.IsForcedConversation(actionId);
    }

}
