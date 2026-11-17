using System.Globalization;
using System.Text;

internal readonly record struct NpcCandidate(int Seat, int Room);
internal readonly record struct NpcPlan(
    int Action,
    int? TargetSeat,
    int Room,
    int? AboutSeat = null);

internal sealed partial class NpcPlanner(
    Func<int> draw,
    Func<int, bool>? hasVisitedClassroom = null,
    CampusSchoolDay? schoolDay = null,
    Func<bool>? canPromptPublicSlap = null)
{
    private const string Tables = "jg2p00_00_00";
    private const int AttemptsPerUpdate = 256;
    private const int PlannerPublicRoomCount = 40;
    private const int PlannerMaximumSociability = 4;
    private const int PlannerEveryoneMood = 6;
    private const int PlannerMaximumMood = 8;
    private const int PlannerPassiveBranch = 0;
    private const int PlannerTargetedBranch = 1;
    private const int PlannerRetryFactorLimit = 3;
    private const int PlannerSentAttemptThreshold = 3;
    private const int PlannerPreparationAction105 = 105;
    private const int PlannerMovementAction106 = 106;
    private const int PlannerMovementAction107 = 107;
    private const int PlannerTrainingAction108 = 108;
    private const int PlannerTrainingAction109 = 109;
    private const int PlannerTrainingAction110 = 110;
    private const int PlannerIntroductionAction61 = (int)CampusAction.GroupBefriend;
    private const int PlannerGoodMorningKissAction = (int)CampusAction.GoodMorningKiss;
    private const int PlannerGoodbyeKissAction = (int)CampusAction.GoodbyeKiss;
    private const int PlannerUnpromptedKissAction = (int)CampusAction.UnpromptedKiss;
    private const int PlannerStopFollowingAction = (int)CampusAction.StopFollowing;
    private const int PlannerSpecialAttack81 = 81;
    private const int PlannerSpecialAttack82 = 82;
    private const int PlannerFirstGroupAction53 = (int)CampusAction.GroupStudyTogether;
    private const int PlannerRecommendationCount = 3;
    private const int PlannerActivityInvitationCount = 3;
    private const int PlannerPhysicalClubCategoryCount = 5;
    private const int PlannerLastPhysicalClubCategory = 4;
    private const int PlannerOtherClubCategory = 7;
    private const int PlannerTargetColumnCount = 109;
    private const int PlannerColumnMinimumFields = 3;
    private const int PlannerColumnDataStart = 2;
    private const int PlannerNativeUnitBits = 0x38000100;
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

    private static readonly float NativeUnit = BitConverter.Int32BitsToSingle(PlannerNativeUnitBits);
    private readonly record struct ActionColumns(
        int Action,
        int Recipient,
        int? About,
        int? AboutSelf);

    private readonly float[][] _branch = ReadTable("03_00");
    private readonly float[][] _passive = ReadTable("04_00");
    private readonly float[][] _rooms = ReadTable("04_01");
    private readonly float[][] _groupFactors = ReadTable("05_00");
    private readonly int[][] _groups = ReadTable("05_01").Select(
        row => row
        .Where(
            value =>
            {
                if (value != (int)value)
                {
                    return false;
                }

                int action = (int)value;

                return IsOrdinary(action);
            })
        .Select(
            value => (int)value)
            .Distinct()
            .ToArray()).ToArray();
    private readonly float[][] _actionFactors = ReadTable("05_02");
    private readonly float[][] _targetFactors = ReadTable("05_03");
    private readonly Dictionary<int, ActionColumns> _columns = ReadColumns();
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
        int computedValue = social.Sociability(actorSeat);
        int sociability = Math.Clamp(computedValue, 0, PlannerMaximumSociability);
        int mood = Mood(actorSeat, social);
        byte retry = _pendingRetries.GetValueOrDefault(actorSeat);
        // 578080 retries both planners until success, incrementing an unsigned byte.
        // A degenerate/modded table can never succeed: yield one complete byte cycle
        // cooperatively, retaining state and probabilities instead of forcing passive.
        for (int index = 0; index < AttemptsPerUpdate; index++, retry = unchecked((byte)(retry + 1)))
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
                    mood,
                    sociability,
                    details,
                    targets,
                    selectedTargets,
                    social);
                // 579E1D ages selection history before checking whether the targeted attempt succeeded.
                social.AgeSelectionHistory(actorSeat);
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
                    mood,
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

    }

    private float BranchWeight(
        int column,
        int retry,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        CampusSocialState social)
    {
        int computedValue2 = social.Sociability(seat);
        int sociability = Math.Clamp(computedValue2, 0, PlannerMaximumSociability);
        int mood = Mood(seat, social);
        bool ready = UniformReady(seat, period, details);
        var nearby = population.Where(
            candidate => candidate.Seat != seat && candidate.Room == room).ToArray();
        bool waiting = social.HasOutgoingRoomReservation(seat, room);
        bool reservedPersonPresent = social.OutgoingRoomReservationSeats(seat, room)
            .Any(
                other => population.Any(
                    candidate => candidate.Seat == other && candidate.Room == room));
        float baseWeight = Factor(_branch, 0, column);
        var sociabilityFactors = _branch;
        int sociabilityRow = 1 + sociability;
        float sociabilityFactor = Factor(sociabilityFactors, sociabilityRow, column);
        float sociabilityWeight = baseWeight * sociabilityFactor;
        var moodFactors = _branch;
        int moodRow = 6 + mood;
        float moodFactor = Factor(moodFactors, moodRow, column);
        float weight = sociabilityWeight * moodFactor;

        void MultiplyFactor(int row, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            weight *= Factor(_branch, row, column);
        }
        bool computedEnabled = social.HasAnyRoomReservation(seat) && !social.HasRoomReservation(seat, room);
        MultiplyFactor(15, computedEnabled);
        if (waiting)
        {
            bool computedEnabled2 = !reservedPersonPresent;
            MultiplyFactor(16, computedEnabled2);
        }

        if (details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasDatePromise(seat, other)))
        {
            int computedRow = room == (int)CampusRoom.Station ? 18 : 17;
            MultiplyFactor(computedRow, true);
        }

        bool computedEnabled3 = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.HasLover(seat, other)) &&
            nearby.Any(
                target => !social.HasLover(seat, target.Seat));
        MultiplyFactor(
            19,
            computedEnabled3);
        bool computedEnabled4 = nearby.Any(
            target => Affinity(seat, target.Seat, social) == 0);
        MultiplyFactor(
            20,
            computedEnabled4);
        bool computedEnabled5 = nearby.Any(
            target => Affinity(seat, target.Seat, social) < 2);
        MultiplyFactor(
            21,
            computedEnabled5);
        bool computedEnabled6 = nearby.Length == 1;
        MultiplyFactor(22, computedEnabled6);
        bool computedEnabled7 = Enumerable.Range(0, ClassSaves.SeatCount).All(
            other =>
            social.RelationshipCount(seat, other, 0) == 0 && social.RelationshipCount(seat, other, 1) == 0);
        MultiplyFactor(
            23,
            computedEnabled7);
        if (retry > 0)
        {
            int computedRow2 = 23 + Math.Min(retry, PlannerRetryFactorLimit);
            MultiplyFactor(computedRow2, true);
        }

        const int branchHistoryType = 20;
        const int branchHistoryMaximumClassExclusive = 3;
        const int branchHistoryValueBoundary = 3;
        if (social.History(seat, branchHistoryType).LastOrDefault(
            entry => entry.Class < branchHistoryMaximumClassExclusive) is { } latest)
        {
            int computedRow3 = latest.Value < branchHistoryValueBoundary ? 27 : 28;
            MultiplyFactor(computedRow3, true);
        }

        bool computedEnabled8 = !ready;
        MultiplyFactor(29, computedEnabled8);
        float weightBeforeRow30 = weight;
        var factorsForRow30 = _branch;
        int columnForRow30 = column;
        bool row30Applies = waiting && reservedPersonPresent;
        weight = Apply(
            weightBeforeRow30,
            factorsForRow30,
            30,
            columnForRow30,
            row30Applies);
        float weightBeforeRow31 = weight;
        var factorsForRow31 = _branch;
        int columnForRow31 = column;
        bool row31Applies = period == CampusPeriod.Evening && !ready && social.PeriodSentAttempts(seat) >= PlannerSentAttemptThreshold;
        weight = Apply(
            weightBeforeRow31,
            factorsForRow31,
            31,
            columnForRow31,
            row31Applies);
        float weightBeforeRow32 = weight;
        var factorsForRow32 = _branch;
        int columnForRow32 = column;
        bool row32Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.RecentRefusals(other, seat, (int)CampusAction.GoHome) != 0);
        weight = Apply(
            weightBeforeRow32,
            factorsForRow32,
            32,
            columnForRow32,
            row32Applies);
        float weightBeforeRow33 = weight;
        var factorsForRow33 = _branch;
        int columnForRow33 = column;
        bool row33Applies = details.Weekday != DayOfWeek.Sunday && period == CampusPeriod.Evening && ready &&
            Enumerable.Range((int)CampusAction.HaveFun, PlannerActivityInvitationCount).Any(
                action => social.PeriodConversationAcceptances(seat, action, sent: false) != 0 ||
                social.PeriodConversationAcceptances(seat, action, sent: true) != 0);
        weight = Apply(
            weightBeforeRow33,
            factorsForRow33,
            33,
            columnForRow33,
            row33Applies);
        int refusals = social.PeriodSentRefusals(seat);
        const int firstRefusalThreshold = 6;
        const int finalRefusalThreshold = 31;
        const int refusalBucketSize = 5;
        const int firstRefusalRow = 34;
        const int finalRefusalRow = 39;
        if (refusals >= firstRefusalThreshold)
        {
            float previousWeight = weight;
            var refusalFactors = _branch;
            int refusalRow = refusals >= finalRefusalThreshold ? finalRefusalRow : firstRefusalRow + (refusals - firstRefusalThreshold) / refusalBucketSize;
            float refusalFactor = Factor(refusalFactors, refusalRow, column);
            weight = previousWeight * refusalFactor;
        }

        return weight;
    }

    private NpcPlan? TryTargeted(
        int seat,
        int room,
        CampusPeriod period,
        int mood,
        int sociability,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        // 579A30 draws a group, an action, and a recipient. Action and recipient have separate acceptance rolls.
        // 57A090 weighs every group before57A3E0 filters its actions. An empty
        // selected group fails its action draw and participates in the retry loop.
        global::System.Collections.Generic.IEnumerable<(int index, float)> computedCandidates = Enumerable.Range(0, _groups.Length)
            .Select(
                index =>
                {
                    float weight = GroupWeight(
                        index,
                        seat,
                        room,
                        period,
                        mood,
                        sociability,
                        details,
                        targets,
                        social);

                    return (index, weight);
                });
        int group = Pick(
            computedCandidates,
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
                id =>
                {
                    float weight = ActionWeight(
                        id,
                        seat,
                        room,
                        period,
                        mood,
                        details,
                        targets,
                        subjects,
                        social);

                    return (Id: id, Weight: weight);
                })
            .ToArray();
        var actionSelection = PickWeighted(actionWeights, drawWhenEmpty: true);
        int action = actionSelection.Id;
        float actionWidth = actionSelection.Width;
        if (action < 0 || !Accepted(actionWidth))
        {
            return null;
        }

        var columns = _columns[action];
        bool groupAction = CampusGroupRules.Supports(action);
        var recipientTargets = action is PlannerMovementAction106 or PlannerMovementAction107 ? subjects.Where(
            target => target.Seat != seat &&
            target.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(target.Seat) &&
            MaySelectOrdinaryCandidate(seat, target.Seat, details))
            .OrderBy(
                target => target.Seat)
            .ToArray() : targets;
        var recipientWeights = recipientTargets.Where(
            target => groupAction || CanTarget(target))
            .Select(
                target =>
                {
                    int candidateSeat = target.Seat;
                    float weight = RecipientWeightInWorld(
                        action,
                        columns.Recipient,
                        seat,
                        target,
                        null,
                        period,
                        mood,
                        details,
                        social,
                        room,
                        subjects);

                    return (Id: candidateSeat, Weight: weight);
                })
            .ToArray();
        var recipientSelection = PickWeighted(recipientWeights, drawWhenEmpty: true);
        int recipient = recipientSelection.Id;
        float recipientWidth = recipientSelection.Width;
        if (recipient < 0 || !Accepted(recipientWidth))
        {
            return null;
        }

        if (groupAction && action != PlannerIntroductionAction61)
        {
            int destination = CampusGroupRules.Destination(action, seat, details);

            return destination is >= 0 and < PlannerPublicRoomCount && targets.Any(
                target =>
                {
                    int computedAction9 = action;
                    int computedInitiatorSeat2 = seat;
                    int computedInitiatorRoom = room;
                    global::NpcCandidate computedCandidate = target;
                    global::ClassData computedDetails2 = details;
                    bool computedIncludeManualPlayer = !Setting("pc_auto_mode");

                    return CampusGroupRules.CanInvite(
                        computedAction9,
                        computedInitiatorSeat2,
                        computedInitiatorRoom,
                        computedCandidate,
                        computedDetails2,
                        includeManualPlayer: computedIncludeManualPlayer);
                })
                ? new NpcPlan(action, null, destination) : null;
        }

        int? about = null;
        if (columns.About is { } aboutColumn)
        {
            var others = subjects.Where(
                candidate => candidate.Seat != recipient && candidate.Seat != seat &&
                candidate.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(candidate.Seat));
            if (columns.AboutSelf is not null)
            {
                var self = new NpcCandidate(seat, room);
                others = others.Append(self);
            }

            global::System.Collections.Generic.IEnumerable<(int Seat, float)> computedCandidates2 = others.OrderBy(
                candidate => candidate.Seat)
                .Select(
                    candidate =>
                    {
                        int candidateSeat = candidate.Seat;
                        int selectedAction = action;
                        int recipientColumn = candidate.Seat == seat ? columns.AboutSelf!.Value : aboutColumn;
                        float weight = RecipientWeightInWorld(
                            selectedAction,
                            recipientColumn,
                            seat,
                            candidate,
                            recipient,
                            period,
                            mood,
                            details,
                            social,
                            room,
                            subjects);

                        return (candidateSeat, weight);
                    });
            int chosen = Pick(
                computedCandidates2,
                lastAtBoundary: true,
                drawWhenEmpty: true);
            if (chosen < 0 || !groupAction && !CanSelectAbout(chosen))
            {
                return null;
            }

            about = chosen;
        }
        // 517F10 writes the second selector output into A.38 for the introduction task.
        if (action == PlannerIntroductionAction61)
        {
            return new NpcPlan(
                action,
                null,
                room,
                about);
        }

        int computedAction = action;
        int? computedTargetSeat = recipient;
        int computedRoom = recipientTargets.First(
            target => target.Seat == recipient).Room;

        return new NpcPlan(
            computedAction,
            computedTargetSeat,
            computedRoom,
            about);

        bool CanSelectAbout(int chosen)
        {
            return action switch
            {
                (int)CampusAction.AskToIgnore or (int)CampusAction.AskAboutSexWithSomeone => social.CanResolveConflict(
                action,
                seat,
                recipient,
                chosen),
                (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanResolveConcernReport(
                action,
                seat,
                recipient,
                chosen),
                _ => social.CanAttemptAbout(
                action,
                seat,
                recipient,
                chosen)
            };
        }

        bool CanTarget(NpcCandidate target)
        {
            return action switch
            {
                PlannerMovementAction106 or PlannerMovementAction107 => true, //579A30 emits one-sided movement tasks, with no social response.
                (int)CampusAction.Insult => social.CanResolveConflict(action, seat, target.Seat) && !social.HasFightIgnoreHistory(target.Seat, seat),
                (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) &&
                    social.CanPlanPublicCommand(action, seat, target.Seat),
                (int)CampusAction.Fight => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) && social.CanResolvePublicFight(seat, target.Seat),
                (int)CampusAction.RecruitToClub or (int)CampusAction.InviteOnDate or (int)CampusAction.AskToBeLovers or (int)CampusAction.BreakUp => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) &&
                    social.CanResolveNpcRomance(
                        action,
                        seat,
                        target.Seat,
                        details,
                        target.Room),
                >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss =>
                    social.CanResolvePublicAffection(action, seat, target.Seat),
                (int)CampusAction.AskAboutSexWithSomeone or (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanPlanConcernReport(action, seat, target.Seat),
                PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction or PlannerStopFollowingAction => social.CanResolveAutomaticAlias(action, seat, target.Seat),
                _ when CampusSocialState.IsForcedConversation(action) => social.CanResolveAutomaticAlias(action, seat, target.Seat),
                _ when CampusSocialState.IsRequestConversation(action) => social.CanResolveConflict(action, seat, target.Seat),
                (int)CampusAction.PublicSlap => target.Seat == details.PlayerSeat && !Setting("pc_auto_mode")
                    ? canPromptPublicSlap?.Invoke() == true && social.CanBeginManualPublicSlap(seat, target.Seat)
                    : social.CanResolvePublicSlap(seat, target.Seat),
                >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) && social.CanAttempt(action, seat, target.Seat),
                PlannerSpecialAttack81 or PlannerSpecialAttack82 => social.CanPlanSpecialAttack(
                    action,
                    seat,
                    target.Seat,
                    details.Weekday,
                    period),
                PlannerPregnancyReveal88 => social.PregnancyReveal(seat, target.Seat) is not null,
                (int)CampusAction.Confess => social.CanResolveRomance(
                    action,
                    seat,
                    target.Seat,
                    details,
                    target.Room),
                _ when CampusSocialState.IsEncounterConversation(action) => social.CanResolveConflict(action, seat, target.Seat),
                _ => social.CanAttempt(action, seat, target.Seat),
            };
        }

        bool IsEnabled(int id)
        {
            if (!_columns.ContainsKey(id))
            {
                return false;
            }

            if (CampusGroupRules.Supports(id))
            {
                return !Setting("disable_everyone_actions");
            }

            if (CampusSocialState.IsEncounterConversation(id))
            {
                return IsEncounterEnabled(id);
            }

            switch (id)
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
                case (int)CampusAction.BreakUp:
                    return !Setting("disable_breakup");
                case >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss:
                    return !Setting("disable_close_contact");
                case PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction:
                    bool closeContactEnabled = !Setting("disable_close_contact");
                    bool departureEnabled = id != PlannerGoodbyeKissAction || !Setting("prevent_npc_going_home");

                    return closeContactEnabled && departureEnabled;
                case PlannerSpecialAttack81 or PlannerSpecialAttack82:
                    foreach (var candidate in targets)
                    {
                        if (social.CanPlanSpecialAttack(
                            id,
                            seat,
                            candidate.Seat,
                            details.Weekday,
                            period))
                        {
                            return true;
                        }
                    }

                    return false;
                case PlannerPregnancyReveal88:
                    return CanPlanPregnancyReveal(seat, targets, social);
                case (int)CampusAction.InviteOnDate or (int)CampusAction.Confess or PlannerStopFollowingAction or PlannerMovementAction106 or PlannerMovementAction107:
                    return true;
                case var forced when CampusSocialState.IsForcedConversation(forced):
                case var requested when CampusSocialState.IsRequestConversation(requested):
                    return true;
                default:
                    bool supported = social.SupportsAction(id);
                    bool blockedRumor = id == (int)CampusAction.SpreadBadRumor && Setting("disable_insults_and_rumors");

                    return supported && !blockedRumor;
            }
        }
    }

    private NpcPlan? PlanPassive(
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        RosterMember member,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int mood,
        CampusSocialState social)
    {
        int clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;
        // 585C00/585D80: prepare, wander, train, or leave. Readiness is reset each period.
        const int operationCount = 4;
        var operationWeights = new (int, float)[operationCount];
        float preparationWeight = 0;
        if (schoolDay is not null)
        {
            preparationWeight = OperationWeight(
                (int)PassiveOperation.Prepare,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social);
        }
        operationWeights[0] = ((int)PassiveOperation.Prepare, preparationWeight);
        float wanderingWeight = OperationWeight(
            (int)PassiveOperation.Wander,
            seat,
            room,
            period,
            details,
            candidates,
            mood,
            social);
        operationWeights[1] = ((int)PassiveOperation.Wander, wanderingWeight);
        float trainingWeight = 0;
        if (!Setting("disable_training_study_and_clubs"))
        {
            trainingWeight = OperationWeight(
                (int)PassiveOperation.Train,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social);
        }
        operationWeights[2] = ((int)PassiveOperation.Train, trainingWeight);
        float departureWeight = 0;
        if (schoolDay is not null && !Setting("prevent_npc_going_home"))
        {
            departureWeight = OperationWeight(
                (int)PassiveOperation.GoHome,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social);
        }
        operationWeights[3] = ((int)PassiveOperation.GoHome, departureWeight);
        int operation = Pick(operationWeights);
        if (operation < 0)
        {
            return null;
        }

        switch ((PassiveOperation)operation)
        {
            case PassiveOperation.Prepare:
                int preparationRoom = (int)CampusRoom.MaleLockerRoom + member.Gender;

                return new(PlannerPreparationAction105, null, preparationRoom);
            case PassiveOperation.GoHome:
                int homeRoom = (int)CampusRoom.MaleHome + member.Gender;

                return new((int)CampusAction.None, null, homeRoom);
            case PassiveOperation.Train:
                return PlanPassiveTraining(
                    seat,
                    details,
                    social,
                    clubRoom);
            case PassiveOperation.Wander:
            default:
                return PlanPassiveWander(
                    seat,
                    room,
                    period,
                    details,
                    candidates,
                    sociability,
                    mood,
                    social);
        }
    }

    private NpcPlan PlanPassiveTraining(
        int seat,
        ClassData details,
        CampusSocialState social,
        int clubRoom)
    {
        global::System.Collections.Generic.IEnumerable<(int kind, float)> computedCandidates3 = Enumerable.Range(0, PlannerRecommendationCount).Select(
            kind =>
            {
                float weight = TrainingWeight(
                    kind,
                    seat,
                    details,
                    social);

                return (kind, weight);
            });
        int exercise = Pick(
            computedCandidates3);

        // 585C00 uses the final else for selector result2 and failure-1 alike.
        int computedAction2 = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => PlannerTrainingAction108,
            PassiveTrainingDestination.AthleticField => PlannerTrainingAction109,
            PassiveTrainingDestination.ClubRoom => PlannerTrainingAction110,
            _ => PlannerTrainingAction110,
        };
        int computedRoom4 = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => (int)CampusRoom.Library,
            PassiveTrainingDestination.AthleticField => (int)CampusRoom.AthleticField,
            PassiveTrainingDestination.ClubRoom => clubRoom,
            _ => clubRoom,
        };

        return new(computedAction2, null,
            computedRoom4);
    }

    private NpcPlan PlanPassiveWander(
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int mood,
        CampusSocialState social)
    {
        // 586980 weighs all40 public rooms. Gender changes04_01 factors rather
        // than hard-excluding the other changing/bathroom rooms.
        global::System.Collections.Generic.IEnumerable<(int id, float)> computedCandidates4 = Enumerable.Range(0, PlannerPublicRoomCount)
            .Select(
                id =>
                {
                    float weight = RoomWeight(
                        id,
                        seat,
                        room,
                        period,
                        details,
                        candidates,
                        sociability,
                        mood,
                        social);

                    return (id, weight);
                });
        int destination = Pick(
            computedCandidates4);

        int computedRoom5 = destination < 0 ? room : destination;

        return new((int)CampusAction.None, null, computedRoom5);
    }

    private float OperationWeight(
        int column,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        int mood,
        CampusSocialState social)
    {
        var member = details.Roster[seat];
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        const int operationHistoryType = 20;
        const int operationHistoryMaximumClassExclusive = 3;
        const int directEncouragementKinds = 2;
        bool ready = UniformReady(seat, period, details);
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        bool[] encouraged = Enumerable.Range((int)CampusAction.EncourageStudy, PlannerRecommendationCount)
            .Select(
                action =>
            social.DailyConversationAcceptances(seat, action, sent: false) != 0)
            .ToArray();
        float baseWeight = Factor(_passive, 0, column);
        var moodTable = _passive;
        int moodRow = 1 + mood;
        float moodWeight = Factor(moodTable, moodRow, column);
        float weight = baseWeight * moodWeight;
        float computedWeight2 = weight;
        float[][] computedTable3 = _passive;
        int computedColumn5 = column;
        bool computedEnabled21 = social.HasTrait(seat, 14);
        weight = Apply(
            computedWeight2,
            computedTable3,
            10,
            computedColumn5,
            computedEnabled21);
        float computedWeight3 = weight;
        float[][] computedTable4 = _passive;
        int computedColumn6 = column;
        bool computedEnabled22 = social.HasTrait(seat, 29);
        weight = Apply(
            computedWeight3,
            computedTable4,
            11,
            computedColumn6,
            computedEnabled22);
        float computedWeight4 = weight;
        float[][] computedTable5 = _passive;
        int computedColumn7 = column;
        bool computedEnabled23 = period != CampusPeriod.Evening;
        weight = Apply(
            computedWeight4,
            computedTable5,
            12,
            computedColumn7,
            computedEnabled23);
        var readinessFactors = _passive;
        int readinessRow = ready ? 14 : 13;
        weight *= Factor(readinessFactors, readinessRow, column);

        void MultiplyFactor(int row, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            weight *= Factor(_passive, row, column);
        }
        bool computedEnabled9 = encouraged.Any(
            value => value);
        MultiplyFactor(
            15,
            computedEnabled9);
        bool computedEnabled10 = social.HasAnyRoomReservation(seat);
        MultiplyFactor(16, computedEnabled10);
        bool computedEnabled11 = sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasDatePromise(seat, other));
        MultiplyFactor(
            17,
            computedEnabled11);
        if (period == CampusPeriod.Evening)
        {
            if (!sunday && population.Count(
                candidate => candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome) >= details.Roster.Count / 2)
            {
                MultiplyFactor(18, true);
            }

            var strong = population.Where(
                candidate => social.RelationshipLevel(seat, candidate.Seat, 0) == 0 ||
                social.RelationshipLevel(seat, candidate.Seat, 1) == 0).ToArray();
            var moderate = population.Where(
                candidate => social.RelationshipLevel(seat, candidate.Seat, 0) == 1 ||
                social.RelationshipLevel(seat, candidate.Seat, 1) == 1).ToArray();
            bool computedEnabled12 = strong.Length + moderate.Length > 0 &&
                strong.Concat(moderate).All(
                    candidate => candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome);
            MultiplyFactor(
                19,
                computedEnabled12);
            bool computedEnabled13 = strong.Any(
                candidate => candidate.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome));
            MultiplyFactor(
                20,
                computedEnabled13);
            bool computedEnabled14 = moderate.Any(
                candidate => candidate.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome));
            MultiplyFactor(
                21,
                computedEnabled14);
        }
        bool computedEnabled15 = room == (int)CampusRoom.MaleLockerRoom + member.Gender || room == (int)CampusRoom.MaleShower + member.Gender;
        MultiplyFactor(22, computedEnabled15);
        bool computedEnabled16 = sunday && period == CampusPeriod.Evening && social.History(seat, operationHistoryType).Any(
            entry => entry.Class < operationHistoryMaximumClassExclusive);
        MultiplyFactor(
            23,
            computedEnabled16);
        for (int kind = 0; kind < directEncouragementKinds; kind++)
        {
            if (encouraged[kind])
            {
                var encouragementFactors = _passive;
                int encouragementRow = 24 + kind;
                weight *= Factor(encouragementFactors, encouragementRow, column);
            }
        }

        MultiplyFactor(26, encouraged[2]);
        bool computedEnabled17 = seat == ClassSaves.TeacherSeat;
        MultiplyFactor(27, computedEnabled17);
        bool computedEnabled18 = !sunday && population.Any(
            candidate => candidate.Seat != seat &&
            social.HasLover(seat, candidate.Seat) && candidate.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome));
        MultiplyFactor(
            28,
            computedEnabled18);
        int attempts = social.PeriodSentAttempts(seat);
        if (period == CampusPeriod.Evening)
        {
            bool computedEnabled19 = !ready && attempts >= PlannerSentAttemptThreshold;
            MultiplyFactor(29, computedEnabled19);
            bool computedEnabled20 = ready && new[]
                {
                    (int)CampusAction.HaveFun,
                    (int)CampusAction.GoEat,
                    (int)CampusAction.GoToKaraoke,
                    (int)CampusAction.GroupHaveFun,
                    (int)CampusAction.GroupGoEat,
                    (int)CampusAction.GroupGoToKaraoke
                }.Any(
                    action =>
                social.DailyConversationAcceptances(seat, action, sent: false) != 0 ||
                social.DailyConversationAcceptances(seat, action, sent: true) != 0);
            MultiplyFactor(
                30,
                computedEnabled20);
        }
        if (category <= PlannerLastPhysicalClubCategory && !ready && attempts < PlannerSentAttemptThreshold)
        {
            weight *= Factor(_passive, 31, column);
        }

        return NativeIntegerWeight(weight);
    }

    private float TrainingWeight(
        int column,
        int seat,
        ClassData details,
        CampusSocialState social)
    {
        // 586FF0 reads the first14 rows of the room table for training, too.
        var member = details.Roster[seat];
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        float weight = Factor(_rooms, 0, column);
        const int daysPerWeek = 7;
        const int trainingWeekStride = 2;
        int elapsedDays = details.CycleDay - 1;
        int week = Math.Max(elapsedDays, 0) / daysPerWeek;
        if (week is 1 or 3 or 5)
        {
            var weekFactors = _rooms;
            int weekRow = 1 + (week - 1) / trainingWeekStride;
            weight *= Factor(weekFactors, weekRow, column);
        }

        var categoryFactors = _rooms;
        int categoryRow = category switch
        {
            < PlannerPhysicalClubCategoryCount => 4,
            < PlannerOtherClubCategory => 5,
            _ => 6,
        };
        weight *= Factor(categoryFactors, categoryRow, column);
        for (int kind = 0; kind < PlannerRecommendationCount; kind++)
        {
            int action = (int)CampusAction.EncourageStudy + kind;
            if (social.DailyConversationAcceptances(seat, action, sent: false) != 0)
            {
                var encouragementFactors = _rooms;
                int encouragementRow = 7 + kind;
                weight *= Factor(encouragementFactors, encouragementRow, column);
            }
        }

        for (int kind = 0; kind < PlannerRecommendationCount; kind++)
        {
            float computedWeight5 = weight;
            float[][] computedTable6 = _rooms;
            int computedRow7 = 10 + kind;
            int computedColumn8 = column;
            bool computedEnabled24 = social.HasTrainingRecommendation(seat, kind);
            weight = Apply(
                computedWeight5,
                computedTable6,
                computedRow7,
                computedColumn8,
                computedEnabled24);
        }

        float computedWeight6 = weight;
        float[][] computedTable7 = _rooms;
        int computedColumn9 = column;
        bool computedEnabled25 = social.HasTrait(seat, 29);
        float computedWeight = Apply(
            computedWeight6,
            computedTable7,
            13,
            computedColumn9,
            computedEnabled25);

        return NativeIntegerWeight(computedWeight);
    }

    private float RoomWeight(
        int id,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int mood,
        CampusSocialState social)
    {
        var member = details.Roster[seat];
        int gender = member.Gender;
        int clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        bool ready = UniformReady(seat, period, details);
        bool empty = id != room && !candidates.Any(
            candidate => candidate.Room == id);
        int weekday = (int)details.Weekday;
        float weight = Factor(_rooms, 0, id);
        var weekdayFactors = _rooms;
        int weekdayRow = seat == ClassSaves.TeacherSeat ? 11 : weekday == (int)DayOfWeek.Sunday ? 10 : period == CampusPeriod.BeforeClass ? 1 : 1 + weekday;
        weight *= Factor(weekdayFactors, weekdayRow, id);
        // 586BD6 calls51A500(room,1), then selects each reserved/unreserved
        // pair by actor gender. Both request vectors1AC and1CC participate.
        var reservationFactors = _rooms;
        int reservationBaseRow = social.HasRoomReservation(seat, id) ? 13 : 15;
        int reservationRow = reservationBaseRow + gender;
        weight *= Factor(reservationFactors, reservationRow, id);
        float computedWeight7 = weight;
        float[][] computedTable8 = _rooms;
        int computedColumn10 = id;
        bool computedEnabled26 = weekday == (int)DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasDatePromise(seat, other));
        weight = Apply(
            computedWeight7,
            computedTable8,
            17,
            computedColumn10,
            computedEnabled26);
        float computedWeight8 = weight;
        float[][] computedTable9 = _rooms;
        int computedColumn11 = id;
        bool computedEnabled27 = social.HasTrait(seat, 23);
        weight = Apply(
            computedWeight8,
            computedTable9,
            18,
            computedColumn11,
            computedEnabled27);
        float computedWeight9 = weight;
        float[][] computedTable10 = _rooms;
        int computedColumn12 = id;
        bool computedEnabled28 = social.HasTrait(seat, 29);
        weight = Apply(
            computedWeight9,
            computedTable10,
            19,
            computedColumn12,
            computedEnabled28);
        float computedWeight10 = weight;
        float[][] computedTable11 = _rooms;
        int computedColumn13 = id;
        bool computedEnabled29 = room == (int)CampusRoom.MaleLockerRoom + gender;
        weight = Apply(
            computedWeight10,
            computedTable11,
            20,
            computedColumn13,
            computedEnabled29);
        float computedWeight11 = weight;
        float[][] computedTable12 = _rooms;
        int computedColumn14 = id;
        bool computedEnabled30 = room == (int)CampusRoom.MaleShower + gender;
        weight = Apply(
            computedWeight11,
            computedTable12,
            21,
            computedColumn14,
            computedEnabled30);
        float computedWeight12 = weight;
        float[][] computedTable13 = _rooms;
        int computedColumn15 = id;
        bool computedEnabled31 = room == (int)CampusRoom.MaleRestroom + gender;
        weight = Apply(
            computedWeight12,
            computedTable13,
            22,
            computedColumn15,
            computedEnabled31);
        if (id == clubRoom && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
        {
            var clubPeriodFactors = _rooms;
            int clubPeriodRow = period == CampusPeriod.BeforeClass ? 23 : 24;
            weight *= Factor(clubPeriodFactors, clubPeriodRow, id);
        }

        if (sociability <= 1 && empty)
        {
            var emptyRoomFactors = _rooms;
            int emptyRoomRow = 25 + sociability;
            weight *= Factor(emptyRoomFactors, emptyRoomRow, id);
        }

        if (social.HasTrait(seat, 31) && mood == PlannerEveryoneMood && period == CampusPeriod.Evening)
        {
            var moodFactors = _rooms;
            int moodRoomRow = empty ? 28 + gender : 27;
            weight *= Factor(moodFactors, moodRoomRow, id);
        }

        var genderFactors = _rooms;
        int genderRow = 32 + gender;
        weight *= Factor(genderFactors, genderRow, id);
        float computedWeight13 = weight;
        float[][] computedTable14 = _rooms;
        int computedRow8 = 34 + gender;
        int computedColumn16 = id;
        bool computedEnabled32 = social.HasTrait(seat, 32);
        weight = Apply(
            computedWeight13,
            computedTable14,
            computedRow8,
            computedColumn16,
            computedEnabled32);
        if (weekday != (int)DayOfWeek.Sunday && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
        {
            var uniformFactors = _rooms;
            int uniformBaseRow = category >= PlannerPhysicalClubCategoryCount ? 36 : !ready ? 38 : 40;
            int uniformRow = uniformBaseRow + (period == CampusPeriod.Evening ? 1 : 0);
            weight *= Factor(uniformFactors, uniformRow, id);
        }

        float computedWeight14 = weight;
        float[][] computedTable15 = _rooms;
        int computedColumn17 = id;
        const int roomHistoryType = 30;
        const int roomHistoryMaximumClassExclusive = 2;
        bool computedEnabled33 = social.History(seat, roomHistoryType).Any(
            entry => entry.Class < roomHistoryMaximumClassExclusive && entry.Value == 1);
        weight = Apply(
            computedWeight14,
            computedTable15,
            42,
            computedColumn17,
            computedEnabled33);

        return NativeIntegerWeight(weight);
    }

    private static int Affinity(int seat, int other, CampusSocialState social)
    {
        int computedVal1 = social.RelationshipLevel(seat, other, 0);
        int computedVal2 = social.RelationshipLevel(seat, other, 1);

        return Math.Min(computedVal1, computedVal2);
    }

    private static int OrientationPair(int seat, bool sameGender, CampusSocialState social)
    {
        return social.Orientation(seat) switch
        {
            0 => sameGender ? -1 : 1,
            1 => sameGender ? 0 : 1,
            2 => 1,
            3 => sameGender ? 1 : 0,
            4 => sameGender ? 1 : -1,
            _ => 0,
        };
    }

    private static int Mood(int seat, CampusSocialState social)
    {
        if (Setting("everyone_in_mood"))
        {
            return PlannerEveryoneMood;
        }

        int mood = social.Mood(seat);

        return Math.Clamp(mood, 0, PlannerMaximumMood);
    }

    private bool HasVisitedClassroom(int seat, int room)
    {
        return room == (int)CampusRoom.Classroom || hasVisitedClassroom?.Invoke(seat) == true;
    }

    private static bool Setting(string key)
    {
        return GameSettings.Instance?.GetValue("additional", key).AsBool() == true;
    }

    private bool Accepted(float weight)
    {
        // 57A3E0/579A30 draw before rejecting a selected zero-width interval.
        float roll = draw() * NativeUnit * PlannerAcceptanceScale;

        // 57A940..57A958 rejects zero, then rejects only width < roll.
        // Its unordered comparison is distinct from a positive-width gate.
        return weight != 0 && !(roll > weight);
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
            item => item.Weight > 0).ToArray();
        if (choices.Length == 0)
        {
            if (drawWhenEmpty)
            {
                _ = draw();
            }

            return new(fallback, selectedWidth);
        }
        float total = 0;
        foreach (var item in choices)
        {
            total += item.Weight;
        }

        float threshold = draw() * NativeUnit * total;
        float end = 0;
        int selected = fallback;
        foreach (var item in choices)
        {
            float start = end;
            end += item.Weight;
            if (!(threshold >= start && threshold <= end))
            {
                continue;
            }
            // 57A3E0/579A30 accept against the stored float interval's width.
            selectedWidth = end - start;
            if (!lastAtBoundary)
            {
                return new(item.Id, selectedWidth);
            }

            selected = item.Id;
        }

        return new(selected, selectedWidth);
    }

    private static float NativeIntegerWeight(float weight)
    {
        return CampusAiMath.RoundWeight(weight);
    }

    private static float Apply(
        float weight,
        float[][] table,
        int row,
        int column,
        bool enabled)
    {
        return enabled ? weight * Factor(table, row, column) : weight;
    }

    private static float Factor(float[][] table, int row, int column)
    {
        return (uint)row < table.Length && (uint)column < table[row].Length ? table[row][column] : 0;
    }

    private static bool IsOrdinary(int action)
    {
        return CampusSocialState.IsEncounterConversation(action) ||
        action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.Insult or (int)CampusAction.Fight or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.Kiss or >= PlannerFirstGroupAction53 and <= PlannerIntroductionAction61 or PlannerSpecialAttack81 or PlannerSpecialAttack82 or PlannerPregnancyReveal88 or (int)CampusAction.PublicSlap or PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction or PlannerStopFollowingAction or PlannerMovementAction106 or PlannerMovementAction107 || CampusSocialState.IsRequestConversation(action) || CampusSocialState.IsForcedConversation(action);
    }

    private static Dictionary<int, ActionColumns> ReadColumns()
    {
        var rows = ReadTable("05_08");
        var columns = new Dictionary<int, ActionColumns>();
        for (int ordinal = 0; ordinal < rows.Length; ordinal++)
        {
            var row = rows[ordinal];
            if (row.Length < PlannerColumnMinimumFields || row[0] != (int)row[0])
            {
                continue;
            }

            int action = (int)row[0];
            if (!IsOrdinary(action) || row[1] is not (0 or 1 or 2))
            {
                continue;
            }

            int count = (int)row[1] + 1;
            if (row.Length < count + PlannerColumnDataStart || row.Skip(PlannerColumnDataStart)
                .Take(count)
                .Any(
                    value => value is < 0 or >= PlannerTargetColumnCount || value != (int)value))
            {
                continue;
            }

            global::System.Collections.Generic.Dictionary<int, global::NpcPlanner.ActionColumns> receiverColumns = columns;
            int computedKey = (int)row[0];
            int computedAction8 = ordinal;
            int computedRecipient2 = (int)row[2];
            int? computedAbout = count > 1 ? (int)row[3] : null;
            int? computedAboutSelf = count > 2 ? (int)row[4] : null;
            global::NpcPlanner.ActionColumns computedValue3 = new ActionColumns(
                computedAction8,
                computedRecipient2,
                computedAbout,
                computedAboutSelf);
            receiverColumns.TryAdd(computedKey, computedValue3);
        }

        return columns;
    }

    private static float[][] ReadTable(string suffix)
    {
        global::Assets receiverInstance = Assets.Instance;
        string computedName = $"jg2_01_{suffix}.lst";
        var bytes = receiverInstance.ReadMember(Tables, computedName);

        return bytes is null ? [] : Encoding.ASCII.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(
                line => line.TrimEnd('\r', '\t')
                    .Split('\t')
                    .Select(
                        cell =>
                float.TryParse(
                    cell,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value) && float.IsFinite(value)
                    ? value : -1)
                    .ToArray())
            .ToArray();
    }
}
