using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private enum ScheduledKind
    {
        MorningLesson = 0,
        AfternoonLesson = 1,
        Club = 2
    }

    private const int ScheduledAbsent = -1;
    private const int ScheduledNoPupils = -2;
    private const int ScheduledMaximumGrade = 8;
    private const float ScheduledHardBonus = 40;
    private const float ScheduledQuickMinimum = 5;
    private const float ScheduledQuickMaximum = 35;
    private const float ScheduledNormalBase = 10f;
    private const float ScheduledNormalRange = 20f;
    private const float ScheduledRandomMaximum = 32767f;
    private const int ScheduledTeacherAloneRow = 216;
    private const int ScheduledPrimaryAbsencePenalty = -6;
    private const int ScheduledSecondaryAbsencePenalty = -2;
    private const int ScheduledFallbackAbsencePenalty = -3;
    internal sealed record ScheduledActivityResult(
        int PlayerOutcome,
        bool PlayerIsTeacher,
        int ResultRow,
        IReadOnlyDictionary<int, int> Outcomes);

    // 45DB40 / 569460 / 5696C0. Attendance is supplied by the campus transition that owns
    // native actor flag +22; distance or a room number alone does not establish that flag.
    internal ScheduledActivityResult? ApplyScheduledActivity(
        CampusPeriod period,
        int effort,
        IReadOnlySet<int>? absentSeats = null,
        Func<int>? draw = null)
    {
        int scheduledKind = period switch
        {
            CampusPeriod.MorningLessons => (int)ScheduledKind.MorningLesson,
            CampusPeriod.AfternoonLessons => (int)ScheduledKind.AfternoonLesson,
            CampusPeriod.ClubActivity => (int)ScheduledKind.Club,
            CampusPeriod.BeforeClass or CampusPeriod.Homeroom or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or
                CampusPeriod.Evening or CampusPeriod.Home or CampusPeriod.Exam => -1,
            _ => -1,
        };
        if (scheduledKind < 0 || effort is < -1 or > 2 || !_actors.TryGetValue(_playerSeat, out var player) ||
            GetRules() is not { } rules)
        {
            return null;
        }

        draw ??= Draw;

        bool Absent(int seat)
        {
            return absentSeats?.Contains(seat) == true;
        }

        var outcomes = new Dictionary<int, int>();
        // 5694B5..C5 removes an absent teacher from the instruction bonus.
        Actor? teacher = _actors.GetValueOrDefault(GameSession.TeacherSeat);
        if (teacher is not null && Absent(teacher.Seat))
        {
            teacher = null;
        }

        foreach (var actor in _actors.Values)
        {
            if (actor == player || actor == teacher)
            {
                continue;
            }

            if (Absent(actor.Seat))
            {
                Complete(actor, -1);
            }
            else
            {
                float teacherMultiplier = 1;
                if (teacher is not null && ((ScheduledKind)scheduledKind != ScheduledKind.Club || actor.Club == teacher.Club))
                {
                    // 56AE20 consumes both opening rolls even for an NPC teacher.
                    int hardShift = draw() % 2 == 0 ? 254 : 2;
                    int quickShift = draw() % 2 == 0 ? 255 : 1;
                    int adjustedTeacherGrade = teacher.Grades[scheduledKind];
                    if (teacher.IsPlayer)
                    {
                        // MOVZX at 56AEF3/56AF0C/56AF29 preserves the unsigned byte:
                        // the nominal -2/-1 branches are 254/255 before clamping.
                        adjustedTeacherGrade += effort switch
                        {
                            (int)CampusEffortChoice.WorkHard => hardShift,
                            (int)CampusEffortChoice.WorkQuick => quickShift,
                            (int)CampusEffortChoice.WorkNormally => 0,
                            _ => 0
                        };
                    }
                    teacherMultiplier = GroupTeacherFactors[Math.Clamp(adjustedTeacherGrade, 0, ScheduledMaximumGrade)];
                }
                global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor pupilActor = actor;
                float weightedMoodAverage = actor.Mood.CurrentAverage(GroupTrainingWeights) * teacherMultiplier;
                int pupilOutcomeTier = CampusSocialRules.PickActivityOutcomeTier(
                    weightedMoodAverage,
                    draw);
                Complete(pupilActor, pupilOutcomeTier);
            }
        }

        // 45DB63..DBCB rolls all three efforts after resolving the NPC pupils.
        float hard = draw() % 2 == 0 ? 0 : ScheduledHardBonus;
        float quick = draw() % 2 == 0 ? ScheduledQuickMinimum : ScheduledQuickMaximum;
        float normal = ScheduledNormalBase + draw() * (1f / ScheduledRandomMaximum) * ScheduledNormalRange;
        bool playerTeacher = player.Seat == GameSession.TeacherSeat;
        int playerOutcome;
        if (playerTeacher)
        {
            // The teacher does not receive pupil training or mood. 45DD1A..27 truncates
            // the mean of completed, non-absent pupils rather than running a lottery.
            var pupils = outcomes.Values.Where(
                outcome => outcome != -1).ToArray();
            playerOutcome = Absent(player.Seat) ? ScheduledAbsent : pupils.Length == 0 ? ScheduledNoPupils : pupils.Sum() / pupils.Length;
            outcomes[player.Seat] = playerOutcome;
        }
        else
        {
            float playerEffortScore = effort switch
            {
                (int)CampusEffortChoice.WorkHard => hard,
                (int)CampusEffortChoice.WorkQuick => quick,
                (int)CampusEffortChoice.WorkNormally => normal,
                _ => 0
            };
            playerOutcome = Absent(player.Seat) ? -1
                : CampusSocialRules.AdditionalFlag("max_training_bonus") ? 3
                : CampusSocialRules.PickActivityOutcomeTier(
                    playerEffortScore,
                    draw);
            Complete(player, playerOutcome);
        }

        // 5697B0 / 545140: all directed classmates, including the present NPC teacher.
        // A result of-1 on the target uses row51 only when the owner's result differs.
        // The present NPC teacher has no pupil outcome and takes the ordinary row52.
        if (LoadActivityRelationships() is { } rows)
        {
            foreach (var owner in _actors.Values)
            {
                foreach (var other in _actors.Values)
                {
                    var relationshipKey = (owner.Seat, other.Seat);
                    if (owner != other && _relationships.TryGetValue(relationshipKey, out var relation))
                    {
                        int relationshipRow = outcomes.GetValueOrDefault(owner.Seat) != ScheduledAbsent &&
                            outcomes.GetValueOrDefault(other.Seat) == ScheduledAbsent ? 51 : 52;
                        rules.ApplyRelationshipValues(
                            rows[relationshipRow],
                            owner,
                            other,
                            relation,
                            draw);
                    }
                }
            }
        }

        int resultBaseRow = scheduledKind switch
        {
            (int)ScheduledKind.MorningLesson => 82,
            (int)ScheduledKind.AfternoonLesson => 90,
            (int)ScheduledKind.Club => 98,
            _ => 98
        };
        // Native absence rows213/214 depend on a separate runtime mode at actor+54.
        // Return no presentation row until the caller supplies that provenance.
        int resultRow = playerOutcome == ScheduledAbsent ? ScheduledAbsent : playerTeacher && _actors.Count == 1 ? ScheduledTeacherAloneRow
            : resultBaseRow + (playerTeacher ? 4 : 0) + playerOutcome;

        return new(
            playerOutcome,
            playerTeacher,
            resultRow,
            outcomes);

        void Complete(Actor actor, int participantOutcome)
        {
            int clubCategory = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;
            if (participantOutcome == -1)
            {
                var (intelligence, strength) = (scheduledKind, clubCategory) switch
                {
                    ((int)ScheduledKind.MorningLesson, _) or ((int)ScheduledKind.Club, 5 or 6) => (ScheduledPrimaryAbsencePenalty, ScheduledSecondaryAbsencePenalty),
                    ((int)ScheduledKind.AfternoonLesson, _) or ((int)ScheduledKind.Club, < 5) => (ScheduledSecondaryAbsencePenalty, ScheduledPrimaryAbsencePenalty),
                    _ => (ScheduledFallbackAbsencePenalty, ScheduledFallbackAbsencePenalty),
                };
                actor.Train(intelligence, strength, clubCategory);
            }
            else
            {
                CampusSocialRules.ApplyTrainingGains(
                    scheduledKind,
                    clubCategory,
                    participantOutcome,
                    actor);
            }

            outcomes[actor.Seat] = participantOutcome;
            // 53DF80 uses the scheduled flag and selects54+result, including absence53.
            global::AAReborn.Gameplay.Class.Social.CampusSocialRules moodRules = rules;
            int moodRow = 54 + participantOutcome;
            moodRules.ApplyTrainingMood(
                moodRow,
                actor,
                draw);
        }
    }
}
