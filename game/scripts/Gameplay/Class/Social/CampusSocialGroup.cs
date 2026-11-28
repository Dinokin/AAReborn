using AAReborn.Gameplay.AI;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int IntroductionBottomCount = 3;
    private const int GroupTraitMaximum = 4;
    private const int GroupRepeatedAttemptLimit = 3;
    private const int GroupResponseRows = 58;
    private const int GroupResponseColumns = 10;
    private const int GroupRelationshipRows = 32;
    private const int GroupRelationshipColumns = 4;
    private const int GroupEncounterResponseRows = 43;
    private const int ActivityRelationshipRows = 53;
    private const int GroupCycleWeekLength = 14;
    private const float GroupMinimumPositiveScore = 0.01f;
    private const int GroupTrainingModeCount = 3;
    private const int GroupBestOutcome = 3;
    private const float GroupMaximumHardEffort = 40;
    private const float GroupMinimumQuickEffort = 5;
    private const float GroupMaximumQuickEffort = 35;
    private const float GroupBaseNormalEffort = 10f;
    private const float GroupNormalEffortRange = 20f;
    private const float GroupRandomMaximum = 32767f;
    private static readonly int[] GroupMoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private static readonly int[] GroupTrainingWeights = [35, 20, 25, 10, 5, 0, 15, 40, 30];
    private static readonly int[] GroupBreakWeights = [40, 25, 10, 5, 0, 15, 35, 20, 30];
    private static readonly float[] GroupTeacherFactors = [0.6f, 0.8f, 1f, 1.1f, 1.2f, 1.4f, 1.6f, 1.8f, 2f];

    private readonly HashSet<(int Seat, int ActionId)> _groupCompletions = [];
    private readonly HashSet<(int Seat, int Event)> _periodEventCompletions = [];
    private float[][]? _groupResponses;
    private int[][]? _groupRelationships;
    private float[][]? _groupEncounterResponses;
    private int[][]? _activityRelationships;
    private bool _groupTablesLoaded;
    private bool _groupEncounterResponsesLoaded;
    private bool _activityRelationshipsLoaded;

    internal bool HasGroupCompletion(int seat, int action)
    {
        var completionKey = (seat, action);

        return _groupCompletions.Contains(completionKey);
    }

    internal bool HasPeriodEventCompletion(int seat, int eventType)
    {
        var periodCompletionKey = (seat, eventType);

        return _periodEventCompletions.Contains(periodCompletionKey);
    }

    internal int IntroductionPopularityTier(int seat)
    {
        return CalculatePopularityTier(seat);
    }

    // 57E960 passes [seat, low byte of popularity] records to the stable signed-byte sort at 584F30.
    internal bool IsIntroductionBottomThree(int seat)
    {
        return _actors.Count >= IntroductionBottomCount && _actors.Keys.Order()
        .OrderByDescending(
            candidateSeat => unchecked((sbyte)Popularity(candidateSeat)))
            .TakeLast(IntroductionBottomCount)
            .Contains(seat);
    }

    partial void ClearGroupState()
    {
        _groupCompletions.Clear();
        _periodEventCompletions.Clear();
    }

    internal bool AcceptGroup(
        int action,
        int initiatorSeat,
        int participantSeat,
        CampusPeriod period,
        ClassData details,
        Func<int> draw,
        int recipientOutfit = 0,
        int initiatorDestination = -1)
    {
        var relationshipKey = (participantSeat, initiatorSeat);
        bool autoPlayer = GameSession.EffectiveAutoPlayer;
        if (!CampusGroupRules.SupportsPlayer(action) || initiatorSeat == participantSeat ||
            participantSeat == _playerSeat && !autoPlayer ||
            !_actors.TryGetValue(initiatorSeat, out var initiator) || !_actors.TryGetValue(participantSeat, out var recipient) ||
            !_relationships.TryGetValue(relationshipKey, out var relation) ||
            !(action == (int)CampusAction.GroupEncounter ? LoadGroupEncounterResponses() : LoadGroupTables()))
        {
            return false;
        }

        var invitationKey = (initiatorSeat, participantSeat, action);
        var prior = _recent.GetValueOrDefault(invitationKey);
        int score = GroupResponseScore(
            action,
            period,
            details,
            initiator,
            recipient,
            relation,
            prior,
            recipientOutfit,
            autoPlayer,
            initiatorDestination);
        if (score != 0 && initiator.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            score = ForcedPlayerResponseChance; // 587C00 calls 5889E0 for group responses too.
        }

        int roll = draw() % ResponseLotterySize;
        int response = score >= GuaranteedResponseChance || score > 0 && roll <= score ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        bool canIgnore = action is not (>= (int)CampusAction.NeverMind and <= (int)CampusAction.GatherAround or >= 103 and <= (int)CampusAction.GroupEncounter);
        if (canIgnore && response == (int)CampusResponse.Accepted && score < GuaranteedResponseChance && recipient.HasTrait(PardonTraitIndex) && GetRules() is { } responseRules)
        {
            int ignoreDraw = draw();
            if (responseRules.Ignores(action, ignoreDraw))
                response = (int)CampusResponse.Pardon;
        }

        var moduleReply = Modules is { WatchesNpcReply: true }
            ? ApplyModuleNpcReply(null, new(initiatorSeat, action, response, score), participantSeat, draw)
            : null;
        if (moduleReply is not null)
        {
            if (!ModuleReplyParticipantsCurrent(initiator, recipient))
                return false;

            response = moduleReply.Response;
            CompleteModuleNpcReply(participantSeat, moduleReply, draw);
            if (!ModuleReplyParticipantsCurrent(initiator, recipient))
                return false;
        }

        // 59FA70 records the recipient-side answer after 587C00 returns and keeps only an acceptance.
        recipient.Status.RecordAction(
            initiatorSeat,
            action,
            response,
            sent: false);
        _recent[invitationKey] = prior.Add(response);

        return response == (int)CampusResponse.Accepted;
    }

    private int GroupResponseScore(
        int action,
        CampusPeriod period,
        ClassData details,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        CampusActionRecord prior,
        int recipientOutfit,
        bool autoPlayer,
        int initiatorDestination)
    {
        // 58D4D0 shares the first 27 response factors with the ordinary conversation families.
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 :
            relation.Levels[3] != 2 ? 4 : 5;
        int ambienceRow = ResponseAmbienceFactorRow();
        float common = (int)Factor(baseRow) * Factor(ambienceRow);
        int recipientMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode;
        int moodRow = GroupMoodRows[recipientMoodAxis];
        common *= Factor(moodRow);
        if (prior.Refusals > 0)
        {
            int refusalRow = 22 + (int)Math.Min(GroupRepeatedAttemptLimit, prior.Refusals);
            common *= Factor(refusalRow);
        }

        bool outing = CampusGroupRules.IsOuting(action);
        if (prior.Total >= GroupRepeatedAttemptLimit && initiator.IsPlayer && !GameSession.EffectiveAutoPlayer)
        {
            common *= Factor(26);
        }

        if (action == (int)CampusAction.GroupEncounter)
        {
            float encounterScore = common;
            if (recipient.Opinion(initiator.Seat, 6))
            {
                encounterScore *= Factor(27);
            }
            // 58E430 uses the recipient's per-seat experience counters to choose its virtue row.
            bool experienced = Enumerable.Range(0, GameSession.SeatCount)
                .Any(
                    seat => recipient.Status.PairEncounterCount(seat) != 0);
            if ((uint)recipient.Virtue <= GroupTraitMaximum)
            {
                int virtueRow = (experienced ? 33 : 28) + recipient.Virtue;
                encounterScore *= Factor(virtueRow);
            }

            if ((uint)recipient.Sociability <= GroupTraitMaximum)
            {
                int sociabilityRow = 38 + recipient.Sociability;
                encounterScore *= Factor(sociabilityRow);
            }

            return RoundScore(encounterScore);
        }
        float score = common;
        if (recipient.Opinion(initiator.Seat, 6))
        {
            score *= Factor(27);
        }

        if ((uint)recipient.Sociability <= GroupTraitMaximum)
        {
            int sociabilityRow = 28 + recipient.Sociability;
            score *= Factor(sociabilityRow);
        }

        bool campusDay = IsCampusTime(details, period);
        if (campusDay)
        {
            score *= Factor(33);
            if (recipient.HasTrait(14))
            {
                score *= Factor(34);
            }

            if (recipient.HasTrait(21))
            {
                score *= Factor(35);
            }

            if (recipient.Seat == GameSession.TeacherSeat)
            {
                score *= Factor(36);
            }

            if (initiator.Seat == GameSession.TeacherSeat && (!outing || !initiator.IsPlayer || autoPlayer))
            {
                score *= Factor(37);
            }
        }

        bool sameClub = initiator.Club == recipient.Club;
        if (initiator.Seat == GameSession.TeacherSeat)
        {
            score *= Factor(38);
            if (sameClub)
            {
                score *= Factor(39);
            }
        }
        if (recipient.AbilityValues[0] < initiator.AbilityValues[0])
        {
            score *= Factor(40);
        }

        if (recipient.AbilityValues[1] < initiator.AbilityValues[1])
        {
            score *= Factor(41);
        }

        if (!sameClub)
        {
            score *= Factor(43);
        }
        else if (recipient.AbilityValues[2] < initiator.AbilityValues[2])
        {
            score *= Factor(42);
        }

        if (recipient.HasTrait(23))
        {
            score *= Factor(44);
        }
        else if (HasGroupCompletion(recipient.Seat, 56))
        {
            score *= Factor(45);
        }

        if (recipient.HasTrait(22))
        {
            score *= Factor(46);
        }

        if (HasGroupCompletion(recipient.Seat, 57))
        {
            score *= Factor(47);
        }

        bool restrictedRoom = CampusIntrusionReactionRules.WrongGenderRoom(initiatorDestination, recipient.Gender);
        if (restrictedRoom)
        {
            score *= Factor(48);
            if ((uint)recipient.Virtue <= GroupTraitMaximum)
            {
                int virtueRow = 50 + recipient.Virtue;
                score *= Factor(virtueRow);
            }
        }
        if (recipientOutfit == 0)
        {
            score *= Factor(49);
        }
        else
        {
            score *= Factor(55);
        }

        if (period == CampusPeriod.BeforeClass)
        {
            score *= Factor(56);
        }

        if (campusDay && recipient.IsPlayer && autoPlayer)
        {
            score *= Factor(57);
        }

        return CampusAiMath.RoundWeight(score);

        float Factor(int responseRow)
        {
            return action == (int)CampusAction.GroupEncounter ? _groupEncounterResponses![responseRow][0] : _groupResponses![responseRow][action - (int)CampusAction.GroupStudyTogether];
        }

        static int RoundScore(float rawScore)
        {
            return rawScore is >= GroupMinimumPositiveScore and <= 1 ? 1 :
                    (int)MathF.Round(rawScore, MidpointRounding.AwayFromZero);
        }
    }

    internal int? ApplyGroup(
        int action,
        int initiatorSeat,
        IReadOnlyList<int> participants,
        Func<int> draw,
        int? playerChoice = null,
        CampusPeriod? absencePeriod = null,
        bool contactsApplied = false)
    {
        if (action is not (>= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke) ||
            !_actors.TryGetValue(initiatorSeat, out var initiator) || GetRules() is not { } rules || !LoadGroupTables())
        {
            return null;
        }

        var attendees = GroupAttendees(initiatorSeat, participants);
        if (attendees.Length == 0)
        {
            return null;
        }

        // 5A94E0 and 5A95D0 commit the same ordered updates on arrival and timeout.
        if (!contactsApplied)
        {
            ApplyGroupContacts(
                initiator,
                attendees,
                rules,
                draw);
        }

        int activityActionId = action;
        int activityMode = action <= (int)CampusAction.GroupDoClubActivity ? action - (int)CampusAction.GroupStudyTogether : GroupTrainingModeCount;

        return ApplyActivityOutcome(
            activityActionId,
            activityMode,
            initiator,
            attendees,
            draw,
            playerChoice,
            absencePeriod);
    }

    internal void BeginSocialGathering(CampusGroupTask group, Func<int> draw)
    {
        if (GetRules() is not { } rules || !LoadGroupTables() || !_actors.TryGetValue(group.Initiator, out var initiator))
        {
            return;
        }

        if (group.ActionId == (int)CampusAction.GroupBefriend && group.SubjectSeat is { } subject && _actors.ContainsKey(subject))
        {
            if (group.PlayerResponded)
            {
                return;
            }
            // 5A4F80 records the introduction for each observer before the response finishes.
            if (group.Participants.Count == 0)
            {
                rules.ApplySpecialMood(
                    12,
                    initiator,
                    draw);
            }

            if (initiator.IsPlayer)
            {
                RecordFriendIntroduction(group, subject);
            }
        }
        else if (group.ActionId == (int)CampusAction.GatherAround || group.PlayerResponded && group.ActionId is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke)
        {
            // 5A5440 calls 5A0BC0 and 5A0C10 before the accepted group moves.
            var attendees = GroupAttendees(group.Initiator, group.Participants);
            if (attendees.Length != 0)
            {
                ApplyGroupContacts(
                    initiator,
                    attendees,
                    rules,
                    draw);
            }
        }
    }

    internal void CompleteFriendIntroduction(CampusGroupTask group, Func<int> draw)
    {
        if (group.SubjectSeat is not { } subject || group.Participants.Count == 0 ||
            !_actors.TryGetValue(group.Initiator, out var initiator) || !_actors.TryGetValue(subject, out var partner) ||
            GetRules() is not { } rules || !LoadGroupTables())
        {
            return;
        }

        // 5A530E..5A537A keeps these changes directional and applies them in this order.
        rules.ApplySpecialMood(
            10,
            partner,
            draw);
        ApplyGroupRelationship(
            3,
            partner,
            initiator,
            rules,
            draw);
        rules.ApplySpecialMood(
            11,
            initiator,
            draw);
        foreach (int seat in group.Participants)
        {
            if (seat == initiator.Seat || seat == subject || !_actors.TryGetValue(seat, out var observer))
            {
                continue;
            }

            ApplyGroupRelationship(
                5,
                initiator,
                observer,
                rules,
                draw);
            ApplyGroupRelationship(
                4,
                partner,
                observer,
                rules,
                draw);
        }
        // The non-chat variant 5A99C0 writes the same observer event after the effects.
        if (!initiator.IsPlayer && !group.PlayerResponded)
        {
            RecordFriendIntroduction(group, subject);
        }
    }

    internal void RecordIncomingFriendIntroduction(CampusGroupTask group)
    {
        if (group.ActionId == (int)CampusAction.GroupBefriend && group.SubjectSeat is { } subject)
        {
            RecordFriendIntroduction(group, subject);
        }
    }

    private Actor[] GroupAttendees(int initiator, IReadOnlyList<int> participants)
    {
        return participants.Where(
            seat => seat != initiator && _actors.ContainsKey(seat))
            .Distinct()
            .Select(
                seat => _actors[seat])
            .ToArray();
    }

    private void RecordFriendIntroduction(CampusGroupTask group, int subject)
    {
        foreach (int seat in group.Participants)
        {
            if (seat != group.Initiator && seat != subject && _actors.TryGetValue(seat, out var observer))
            {
                observer.RecordEvent(
                    62,
                    1,
                    group.Initiator,
                    seat,
                    subject);
            }
        }
    }

    private void ApplyGroupRelationship(
        int relationshipRow,
        Actor owner,
        Actor other,
        CampusSocialRules rules,
        Func<int> draw)
    {
        const int introductionSubjectToInitiatorRow = 3;
        const int introductionSubjectToObserverRow = 4;
        const int unscaledGroupRelationshipRow = 6;
        var points = _groupRelationships![relationshipRow];
        if (points[0] + points[1] + points[2] + points[3] == 0)
        {
            return;
        }

        var relationshipKey = (owner.Seat, other.Seat);
        if (_relationships.TryGetValue(relationshipKey, out var relation))
        {
            // 543880 bypasses 5465C0 for these table rows.
            bool backlog = relationshipRow is not (introductionSubjectToInitiatorRow or introductionSubjectToObserverRow or unscaledGroupRelationshipRow);
            rules.ApplyRelationshipValues(
                points,
                owner,
                other,
                relation,
                draw,
                backlog: backlog,
                requireTransformedSum: false);
        }
    }

    private void ApplyGroupContacts(
        Actor initiator,
        Actor[] attendees,
        CampusSocialRules rules,
        Func<int> draw)
    {
        foreach (var attendee in attendees)
        {
            ApplyGroupRelationship(
                5,
                initiator,
                attendee,
                rules,
                draw);
        }

        var contacts = attendees.Append(initiator).ToArray();
        foreach (var owner in contacts)
        {
            foreach (var other in contacts)
            {
                if (owner == other)
                {
                    continue;
                }

                owner.RecordEvent(0, 1, other.Seat);
                owner.RecordEvent(1, 1, other.Seat);
            }
        }

        foreach (var owner in contacts)
        {
            foreach (var other in contacts)
            {
                if (owner != other && owner.HasOpinion(other.Seat))
                {
                    owner.RefreshContactHistory(other.Seat);
                }
            }
        }
    }

    internal int? CompletePlayerGroupOuting(
        int action,
        int initiatorSeat,
        IReadOnlyList<int> participants,
        ClassData details,
        CampusPeriod period,
        Func<int>? draw = null)
    {
        if (!CampusGroupRules.IsOuting(action))

            return null;

        Func<int> effectiveDraw = draw ?? Draw;
        CampusPeriod? absencePeriod = IsCampusTime(details, period) ? period : null;

        return ApplyGroup(
            action,
            initiatorSeat,
            participants,
            effectiveDraw,
            absencePeriod: absencePeriod,
            contactsApplied: initiatorSeat != _playerSeat);
    }

    internal int? ApplyPairedActivity(
        int action,
        int initiatorSeat,
        int partnerSeat,
        Func<int> draw,
        int? playerChoice = null)
    {
        if (action is not (>= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.GoHome or (int)CampusAction.StudyAtHome or (int)CampusAction.RequestMassage or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter) || initiatorSeat == partnerSeat ||
            !_actors.TryGetValue(initiatorSeat, out var initiator) || !_actors.TryGetValue(partnerSeat, out var partner))
        {
            return null;
        }

        int activityMode = action switch
        {
            >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity => action - (int)CampusAction.StudyTogether,
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => 4,
            (int)CampusAction.GoToClass or (int)CampusAction.StudyAtHome or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter => 0,
            _ => 3,
        };
        bool manualPlayerPair = !GameSession.EffectiveAutoPlayer &&
            (initiatorSeat == _playerSeat || partnerSeat == _playerSeat);
        // The manual player's With handler (5AAE20) stops at attendance and observer effects.
        int? outcomeTier = null;
        if (!(action == (int)CampusAction.GoHome || action == (int)CampusAction.GoToClass && manualPlayerPair))
        {
            Actor[] attendees = [partner];
            outcomeTier = ApplyActivityOutcome(
                action,
                activityMode,
                initiator,
                attendees,
                draw,
                playerChoice);
        }
        // WithNonChat 5ACF80 tests action24 only after 59EB90 clears the action.
        // The manual With24 handler and the shared action27 handler call it directly.
        if ((action == (int)CampusAction.GoHome || action == (int)CampusAction.GoToClass && manualPlayerPair) &&
            GetRules() is { } rules)
        {
            // 5A1050 checks observers' directed love level independently for each member of the pair.
            foreach (var observer in _actors.Values)
            {
                if (observer == initiator || observer == partner)
                {
                    continue;
                }

                if (RelationshipLevel(observer.Seat, initiatorSeat, 0) == 0)
                {
                    global::AAReborn.Gameplay.Class.Social.CampusSocialRules initiatorObserverRules = rules;
                    int initiatorObserverMoodRow = action == (int)CampusAction.GoToClass ? 25 : 26;
                    initiatorObserverRules.ApplySpecialMood(
                        initiatorObserverMoodRow,
                        observer,
                        draw);
                }

                if (RelationshipLevel(observer.Seat, partnerSeat, 0) == 0)
                {
                    global::AAReborn.Gameplay.Class.Social.CampusSocialRules partnerObserverRules = rules;
                    int partnerObserverMoodRow = action == (int)CampusAction.GoToClass ? 25 : 26;
                    partnerObserverRules.ApplySpecialMood(
                        partnerObserverMoodRow,
                        observer,
                        draw);
                }
            }
        }

        return outcomeTier;
    }

    internal int? CompletePlayerOuting(
        int action,
        int initiatorSeat,
        int partnerSeat,
        ClassData details,
        CampusPeriod period)
    {
        if (action is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke) || !_actors.TryGetValue(initiatorSeat, out var initiator) ||
            !_actors.TryGetValue(partnerSeat, out var partner))
        {
            return null;
        }

        Actor[] attendees = [partner];
        int? outcomeTier = ApplyActivityOutcome(
            action,
            3,
            initiator,
            attendees,
            Draw,
            null);
        if (outcomeTier is not null && IsCampusTime(details, period))
        {
            foreach (var actor in new[]
            {
                initiator,
                partner
            })
            {
                int[] absenceSeats = [initiatorSeat, partnerSeat];
                RecordOutingAbsence(actor, period, absenceSeats);
                SchoolDay?.MarkOutingAbsence(actor.Seat);
            }
        }

        return outcomeTier;
    }

    internal static bool IsCampusTime(ClassData details, CampusPeriod period)
    {
        return details.Weekday != DayOfWeek.Sunday &&
        period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
        !(period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % GroupCycleWeekLength == 0);
    }

    private void RecordOutingAbsence(Actor actor, CampusPeriod period, int[] seats)
    {
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor absentActor = actor;
        int skippedPeriodCode = (int)period;
        absentActor.RecordEvent(44, skippedPeriodCode, seats);
        actor.RecordEvent(45, 0, seats);
        RecordClassSkipped(actor.Seat);
    }

    private int? ApplyActivityOutcome(
        int action,
        int activityMode,
        Actor initiator,
        IReadOnlyList<Actor> attendees,
        Func<int> draw,
        int? playerChoice,
        CampusPeriod? absencePeriod = null)
    {
        // 59EE50 dispatches 568910. The three opening rolls are taken even in NPC-only groups.
        float allOut = draw() % 2 == 0 ? 0 : GroupMaximumHardEffort;
        float slackOff = draw() % 2 == 0 ? GroupMinimumQuickEffort : GroupMaximumQuickEffort;
        float normal = GroupBaseNormalEffort + draw() * (1f / GroupRandomMaximum) * GroupNormalEffortRange;

        var group = attendees.Prepend(initiator).ToArray();
        bool training = activityMode < GroupTrainingModeCount;
        var scored = group.Where(
            actor => activityMode == GroupTrainingModeCount || actor.Seat != GameSession.TeacherSeat).ToArray();
        if (scored.Length == 0)
        {
            return null;
        }

        float teacherMultiplier = 1f;
        if (training && group.FirstOrDefault(
            actor => actor.Seat == GameSession.TeacherSeat) is { } teacher)
        {
            _ = draw();
            _ = draw();
            teacherMultiplier = GroupTeacherFactors[Math.Clamp(teacher.Grades[activityMode], 0, GroupTeacherFactors.Length - 1)];
        }

        float total = 0;
        int scoreCount = 0;
        foreach (var actor in scored)
        {
            if (actor.IsPlayer && playerChoice is null)
            {
                continue;
            }

            float effortScore = actor.IsPlayer
                ? playerChoice switch
                {
                    (int)CampusEffortChoice.WorkHard => allOut,
                    (int)CampusEffortChoice.WorkQuick => slackOff,
                    (int)CampusEffortChoice.WorkNormally => normal,
                    _ => normal
                }
                : AverageEffort(actor);
            total += teacherMultiplier * effortScore;
            scoreCount++;
        }
        if (scoreCount == 0)
        {
            return null;
        }

        int outcomeTier;
        if (group.Any(
            actor => actor.IsPlayer) && CampusSocialRules.AdditionalFlag("max_training_bonus"))
        {
            outcomeTier = GroupBestOutcome;
        }
        else
        {
            float averageEffort = total / scoreCount;
            outcomeTier = CampusSocialRules.PickActivityOutcomeTier(
                averageEffort,
                draw);
        }

        if (training)
        {
            foreach (var actor in scored)
            {
                int clubCategory = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;
                CampusSocialRules.ApplyTrainingGains(
                    activityMode,
                    clubCategory,
                    outcomeTier,
                    actor);
            }
        }

        int? eventType = action switch
        {
            (int)CampusAction.StudyTogether or (int)CampusAction.GroupStudyTogether => 34,
            (int)CampusAction.DoSports or (int)CampusAction.GroupDoSports => 35,
            (int)CampusAction.DoClubActivity or (int)CampusAction.GroupDoClubActivity => 36,
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => 57,
            (int)CampusAction.HaveLunch or (int)CampusAction.GroupHaveLunch => 37,
            (int)CampusAction.TakeRest or (int)CampusAction.GroupTakeRest => 38,
            (int)CampusAction.HaveFun or (int)CampusAction.GroupHaveFun => 40,
            (int)CampusAction.GoEat or (int)CampusAction.GroupGoEat => 39,
            (int)CampusAction.GoToKaraoke or (int)CampusAction.GroupGoToKaraoke => 41,
            (int)CampusAction.StudyAtHome => 42,
            _ => null,
        };
        var seats = group.Select(
            actor => actor.Seat).ToArray();
        if (absencePeriod is { } skipped)
        {
            foreach (var actor in group)
            {
                RecordOutingAbsence(actor, skipped, seats);
                SchoolDay?.MarkOutingAbsence(actor.Seat);
            }
        }

        foreach (var actor in group)
        {
            if (outcomeTier == GroupBestOutcome)
            {
                actor.RecordEvent(18, outcomeTier, seats);
            }

            if (eventType is { } historyEventType)
            {
                actor.RecordEvent(historyEventType, outcomeTier, seats);
                // 568910 writes A5/A7/A6 for native events37/38/39; 519D30 clears them per period.
                if (historyEventType is 37 or 38 or 39)
                {
                    var completion = (actor.Seat, historyEventType);
                    _periodEventCompletions.Add(completion);
                }

                if (historyEventType is 37 or 38)
                {
                    var groupCompletionKey = (actor.Seat, historyEventType == 37 ? (int)CampusAction.GroupHaveLunch : (int)CampusAction.GroupTakeRest);
                    _groupCompletions.Add(groupCompletionKey);
                }
            }
        }
        ApplyActivityEffects(
            action,
            outcomeTier,
            initiator,
            attendees,
            draw);

        return outcomeTier;

        float AverageEffort(Actor actor)
        {
            var weights = activityMode == GroupTrainingModeCount ? GroupBreakWeights : GroupTrainingWeights;

            return actor.Mood.CurrentAverage(weights);
        }
    }

    private void ApplyActivityEffects(
        int action,
        int outcomeTier,
        Actor initiator,
        IReadOnlyList<Actor> attendees,
        Func<int> draw)
    {
        if (GetRules() is not { } rules)
        {
            return;
        }

        // 569900 and 569870 dispatch the post-result rows via 545140 and 53DF80.
        int relationshipBaseRow = action switch
        {
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatFood => 0,
            (int)CampusAction.ChatLove => 4,
            (int)CampusAction.ChatLewdTopics => 8,
            >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity => 12,
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => 16,
            (int)CampusAction.HaveLunch or (int)CampusAction.TakeRest => 20,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke => 24,
            (int)CampusAction.StudyAtHome => 28,
            >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupDoClubActivity => 39,
            (int)CampusAction.GroupHaveLunch or (int)CampusAction.GroupTakeRest => 43,
            >= (int)CampusAction.GroupHaveFun and <= (int)CampusAction.GroupGoToKaraoke => 47,
            _ => -1,
        };
        if (relationshipBaseRow < 0)
        {
            return;
        }

        var contacts = attendees.Append(initiator).ToArray();
        if (LoadActivityRelationships() is { } rows)
        {
            var points = rows[relationshipBaseRow + outcomeTier];
            foreach (var owner in contacts)
            {
                foreach (var other in contacts)
                {
                    var relationshipKey = (owner.Seat, other.Seat);
                    if (owner != other && _relationships.TryGetValue(relationshipKey, out var relation))
                    {
                        rules.ApplyRelationshipValues(
                            points,
                            owner,
                            other,
                            relation,
                            draw);
                    }
                }
            }
        }

        int moodRow = relationshipBaseRow + outcomeTier + (action is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke ? 1 : 0);
        foreach (var actor in contacts)
        {
            rules.ApplyTrainingMood(
                moodRow,
                actor,
                draw);
        }
    }

    private bool LoadGroupTables()
    {
        if (!_groupTablesLoaded)
        {
            _groupTablesLoaded = true;
            _groupResponses = ReadActivityTable(
                "jg2_01_00_11.lst",
                GroupResponseRows,
                GroupResponseColumns,
                skipIndex: true);
            _groupRelationships = ReadActivityTable("jg2_01_02_07.lst", GroupRelationshipRows, GroupRelationshipColumns)
                ?.Select(
                    relationshipRow => relationshipRow.Select(
                        pointValue => (int)pointValue).ToArray()).ToArray();
        }

        return _groupResponses is not null && _groupRelationships is not null;
    }

    private bool LoadGroupEncounterResponses()
    {
        if (!_groupEncounterResponsesLoaded)
        {
            _groupEncounterResponsesLoaded = true;
            _groupEncounterResponses = ReadActivityTable(
                "jg2_01_00_17.lst",
                GroupEncounterResponseRows,
                1,
                skipIndex: true);
        }

        return _groupEncounterResponses is not null;
    }

    private int[][]? LoadActivityRelationships()
    {
        if (!_activityRelationshipsLoaded)
        {
            _activityRelationshipsLoaded = true;
            _activityRelationships = ReadActivityTable("jg2_01_02_03.lst", ActivityRelationshipRows, GroupRelationshipColumns)
                ?.Select(
                    relationshipRow => relationshipRow.Select(
                        pointValue => (int)pointValue).ToArray()).ToArray();
        }

        return _activityRelationships;
    }

    private float[][]? ReadActivityTable(
        string file,
        int rows,
        int columns,
        bool skipIndex = false)
    {
        try
        {
            return OriginalSocialTables.Read(_read, new(file, rows, columns, skipIndex));
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string warningMessage = $"Could not load the original campus activity table. {error.Message}";
            Godot.GD.PushWarning(warningMessage);

            return null;
        }
    }
}
