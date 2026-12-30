using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int FirstSoloTrainingAction = 108;
    private const int LastSoloTrainingAction = 110;
    private const int ClassesSkippedCounter = 1;
    private const int ActivityRelationshipRows = 53;
    private const int GroupCycleWeekLength = 14;
    private const int GroupTrainingModeCount = 3;
    private const int GroupBestOutcome = 3;
    private const float GroupMaximumHardEffort = 40;
    private const float GroupMinimumQuickEffort = 5;
    private const float GroupMaximumQuickEffort = 35;
    private const float GroupBaseNormalEffort = 10f;
    private const float GroupNormalEffortRange = 20f;
    private const float GroupRandomMaximum = 32767f;

    private static readonly int[] GroupTrainingWeights =
    [
        35,
        20,
        25,
        10,
        5,
        0,
        15,
        40,
        30
    ];

    private static readonly int[] GroupBreakWeights =
    [
        40,
        25,
        10,
        5,
        0,
        15,
        35,
        20,
        30
    ];

    private static readonly float[] GroupTeacherFactors =
    [
        0.6f,
        0.8f,
        1f,
        1.1f,
        1.2f,
        1.4f,
        1.6f,
        1.8f,
        2f
    ];

    private int[][]? _activityRelationships;
    private bool _activityRelationshipsLoaded;

    internal int? CompleteTraining(int seat, int action, Func<int> draw)
    {
        if (action is < FirstSoloTrainingAction or > LastSoloTrainingAction || seat == GameSession.TeacherSeat || (seat == _playerSeat && !GameSession.EffectiveAutoPlayer) || !_actors.TryGetValue(seat, out Actor? actor) || GetRules() is not { } rules)
            return null;

        int clubCategory = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;

        int trainingKind = action - FirstSoloTrainingAction;

        return rules.CompleteTraining(trainingKind, clubCategory, actor, draw);
    }

    internal int? CompletePlayerGroupOuting(int action, int initiatorSeat, IReadOnlyList<int> participants, ClassData details, CampusPeriod period, Func<int>? draw = null)
    {
        if (!CampusGroupRules.IsOuting(action))

            return null;

        Func<int> effectiveDraw = draw ?? CampusRandom.Draw;
        CampusPeriod? absencePeriod = IsCampusTime(details, period) ? period : null;

        return ApplyGroup(action, initiatorSeat, participants, effectiveDraw, absencePeriod: absencePeriod, contactsApplied: initiatorSeat != _playerSeat);
    }

    internal int? ApplyPairedActivity(int action, int initiatorSeat, int partnerSeat, Func<int> draw, int? playerChoice = null)
    {
        if (action is not (>= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.GoHome or (int)CampusAction.StudyAtHome or (int)CampusAction.RequestMassage or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter) || initiatorSeat == partnerSeat || !_actors.TryGetValue(initiatorSeat, out Actor? initiator) || !_actors.TryGetValue(partnerSeat, out Actor? partner))
            return null;

        int activityMode = action switch
        {
            >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity => action - (int)CampusAction.StudyTogether,
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => 4,
            (int)CampusAction.GoToClass or (int)CampusAction.StudyAtHome or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter => 0,
            _ => 3
        };

        bool manualPlayerPair = !GameSession.EffectiveAutoPlayer && (initiatorSeat == _playerSeat || partnerSeat == _playerSeat);
        // The manual player's With handler (5AAE20) stops at attendance and observer effects.
        int? outcomeTier = null;

        if (!(action == (int)CampusAction.GoHome || (action == (int)CampusAction.GoToClass && manualPlayerPair)))
        {
            Actor[] attendees = [partner];
            outcomeTier = ApplyActivityOutcome(action, activityMode, initiator, attendees, draw, playerChoice);
        }

        // WithNonChat 5ACF80 tests action24 only after 59EB90 clears the action.
        // The manual With24 handler and the shared action27 handler call it directly.
        if ((action == (int)CampusAction.GoHome || (action == (int)CampusAction.GoToClass && manualPlayerPair)) && GetRules() is { } rules)
            // 5A1050 checks observers' directed love level independently for each member of the pair.
            foreach (Actor observer in _actors.Values)
            {
                if (observer == initiator || observer == partner)
                    continue;

                if (RelationshipLevel(observer.Seat, initiatorSeat, 0) == 0)
                {
                    int initiatorObserverMoodRow = action == (int)CampusAction.GoToClass ? 25 : 26;
                    rules.ApplySpecialMood(initiatorObserverMoodRow, observer, draw);
                }

                if (RelationshipLevel(observer.Seat, partnerSeat, 0) == 0)
                {
                    int partnerObserverMoodRow = action == (int)CampusAction.GoToClass ? 25 : 26;
                    rules.ApplySpecialMood(partnerObserverMoodRow, observer, draw);
                }
            }

        return outcomeTier;
    }

    internal int? CompletePlayerOuting(int action, int initiatorSeat, int partnerSeat, ClassData details, CampusPeriod period)
    {
        if (action is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke) || !_actors.TryGetValue(initiatorSeat, out Actor? initiator) || !_actors.TryGetValue(partnerSeat, out Actor? partner))
            return null;

        Actor[] attendees = [partner];
        int? outcomeTier = ApplyActivityOutcome(action, 3, initiator, attendees, CampusRandom.Draw, null);

        if (outcomeTier is not null && IsCampusTime(details, period))
            foreach (Actor actor in new[]
            {
                initiator,
                partner
            })
            {
                int[] absenceSeats =
                [
                    initiatorSeat,
                    partnerSeat
                ];

                RecordOutingAbsence(actor, period, absenceSeats);
                SchoolDay?.MarkOutingAbsence(actor.Seat);
            }

        return outcomeTier;
    }

    internal int? ApplyNpcOuting(int action, int initiatorSeat, IReadOnlyList<int> participants, ClassData details, CampusPeriod period, Func<int> draw)
    {
        bool manualPlayer = !GameSession.EffectiveAutoPlayer;

        if (action is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke or >= 58 and <= 60) || (manualPlayer && (initiatorSeat == _playerSeat || participants.Contains(_playerSeat))) || !_actors.TryGetValue(initiatorSeat, out Actor? initiator))
            return null;

        CampusPeriod? absence = IsCampusTime(details, period) ? period : null;

        if (action >= 58)
            return ApplyGroup(action, initiatorSeat, participants, draw, absencePeriod: absence);

        Actor[] attendees = GroupAttendees(initiatorSeat, participants);

        return attendees.Length == 0 ? null : ApplyActivityOutcome(action, 3, initiator, attendees, draw, null, absence);
    }

    internal static bool IsCampusTime(ClassData details, CampusPeriod period) => details.Weekday != DayOfWeek.Sunday && period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs && !(period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % GroupCycleWeekLength == 0);

    internal int LiveClassesSkipped(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Status.FixedCounter(ClassesSkippedCounter) : 0;

    internal void RecordClassSkipped(int seat)
    {
        if (_actors.TryGetValue(seat, out Actor? actor))
            actor.Status.IncrementFixedCounter(ClassesSkippedCounter); // 0x51AF00 increments the native status at +0x1E0.
    }

    internal void RecordSkipClass(int initiator, int recipient, CampusPeriod period)
    {
        int[] seats =
        [
            initiator,
            recipient
        ];

        RecordOutingAbsence(_actors[initiator], period, seats);
        RecordOutingAbsence(_actors[recipient], period, seats);
    }

    private void RecordOutingAbsence(Actor actor, CampusPeriod period, int[] seats)
    {
        var skippedPeriodCode = (int)period;
        actor.Status.RecordEvent(44, skippedPeriodCode, seats);
        actor.Status.RecordEvent(45, 0, seats);
        RecordClassSkipped(actor.Seat);
    }

    private int? ApplyActivityOutcome(int action, int activityMode, Actor initiator, IReadOnlyList<Actor> attendees, Func<int> draw, int? playerChoice, CampusPeriod? absencePeriod = null)
    {
        // 59EE50 dispatches 568910. The three opening rolls are taken even in NPC-only groups.
        float allOut = draw() % 2 == 0 ? 0 : GroupMaximumHardEffort;
        float slackOff = draw() % 2 == 0 ? GroupMinimumQuickEffort : GroupMaximumQuickEffort;
        float normal = GroupBaseNormalEffort + draw() * (1f / GroupRandomMaximum) * GroupNormalEffortRange;

        Actor[] group = attendees.Prepend(initiator).ToArray();
        bool training = activityMode < GroupTrainingModeCount;
        Actor[] scored = group.Where(actor => activityMode == GroupTrainingModeCount || actor.Seat != GameSession.TeacherSeat).ToArray();

        if (scored.Length == 0)
            return null;

        var teacherMultiplier = 1f;

        if (training && group.FirstOrDefault(actor => actor.Seat == GameSession.TeacherSeat) is { } teacher)
        {
            _ = draw();
            _ = draw();
            teacherMultiplier = GroupTeacherFactors[Math.Clamp(teacher.Grades[activityMode], 0, GroupTeacherFactors.Length - 1)];
        }

        float total = 0;
        var scoreCount = 0;

        foreach (Actor actor in scored)
        {
            if (actor.IsPlayer && playerChoice is null)
                continue;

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
            return null;

        int outcomeTier;

        if (group.Any(actor => actor.IsPlayer) && CampusSocialRules.AdditionalFlag("max_training_bonus"))
        {
            outcomeTier = GroupBestOutcome;
        }
        else
        {
            float averageEffort = total / scoreCount;
            outcomeTier = CampusSocialRules.PickActivityOutcomeTier(averageEffort, draw);
        }

        if (training)
            foreach (Actor actor in scored)
            {
                int clubCategory = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;
                CampusSocialRules.ApplyTrainingGains(activityMode, clubCategory, outcomeTier, actor);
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
            _ => null
        };

        int[] seats = group.Select(actor => actor.Seat).ToArray();

        if (absencePeriod is { } skipped)
            foreach (Actor actor in group)
            {
                RecordOutingAbsence(actor, skipped, seats);
                SchoolDay?.MarkOutingAbsence(actor.Seat);
            }

        foreach (Actor actor in group)
        {
            if (outcomeTier == GroupBestOutcome)
                actor.Status.RecordEvent(18, outcomeTier, seats);

            if (eventType is { } historyEventType)
            {
                actor.Status.RecordEvent(historyEventType, outcomeTier, seats);

                // 568910 writes A5/A7/A6 for native events37/38/39; 519D30 clears them per period.
                if (historyEventType is 37 or 38 or 39)
                {
                    (int Seat, int historyEventType) completion = (actor.Seat, historyEventType);
                    _periodEventCompletions.Add(completion);
                }

                if (historyEventType is 37 or 38)
                {
                    (int Seat, int) groupCompletionKey = (actor.Seat, historyEventType == 37 ? (int)CampusAction.GroupHaveLunch : (int)CampusAction.GroupTakeRest);
                    _groupCompletions.Add(groupCompletionKey);
                }
            }
        }

        ApplyActivityEffects(action, outcomeTier, initiator, attendees, draw);

        return outcomeTier;

        float AverageEffort(Actor actor)
        {
            int[] weights = activityMode == GroupTrainingModeCount ? GroupBreakWeights : GroupTrainingWeights;

            return actor.Mood.CurrentAverage(weights);
        }
    }

    private void ApplyActivityEffects(int action, int outcomeTier, Actor initiator, IReadOnlyList<Actor> attendees, Func<int> draw)
    {
        if (GetRules() is not { } rules)
            return;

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
            _ => -1
        };

        if (relationshipBaseRow < 0)
            return;

        Actor[] contacts = attendees.Append(initiator).ToArray();

        if (LoadActivityRelationships() is { } rows)
        {
            int[] points = rows[relationshipBaseRow + outcomeTier];

            foreach (Actor owner in contacts)
            {
                foreach (Actor other in contacts)
                {
                    (int, int) relationshipKey = (owner.Seat, other.Seat);

                    if (owner != other && _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation))
                        rules.ApplyRelationshipValues(points, owner, other, relation, draw);
                }
            }
        }

        int moodRow = relationshipBaseRow + outcomeTier + (action is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke ? 1 : 0);

        foreach (Actor actor in contacts)
            rules.ApplyTrainingMood(moodRow, actor, draw);
    }

    private int[][]? LoadActivityRelationships()
    {
        if (!_activityRelationshipsLoaded)
        {
            _activityRelationshipsLoaded = true;
            _activityRelationships = ReadActivityTable("jg2_01_02_03.lst", ActivityRelationshipRows, GroupRelationshipColumns)?.Select(relationshipRow => relationshipRow.Select(pointValue => (int)pointValue).ToArray()).ToArray();
        }

        return _activityRelationships;
    }
}