namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int AssessmentTicketCount = 100;
    private const int AssessmentFirstDay = 14;
    private const int AssessmentSecondDay = 28;
    private const int AssessmentThirdDay = 42;
    private const int AssessmentMediumGroup = 4;
    private const int AssessmentLargeGroup = 10;
    private const int AssessmentRandomMask = 0x7fff;
    internal sealed record AssessmentResult(
        int AssessmentKind,
        int PlayerOutcome,
        bool PlayerIsTeacher,
        int ResultRow,
        int SoundSlot,
        IReadOnlyDictionary<int, int> Outcomes,
        IReadOnlyDictionary<int, int> Rankings);

    // 45D750 case11 dispatches the three fortnightly assessments. These grades are
    // status records, distinct from the skill grades stored on the character card.
    internal AssessmentResult? ApplyAssessment(int cycleDay, Func<int>? draw = null)
    {
        int assessmentKind = cycleDay switch
        {
            AssessmentFirstDay => 0,
            AssessmentSecondDay => 1,
            AssessmentThirdDay => 2,
            _ => -1
        };
        if (assessmentKind < 0 || !_actors.TryGetValue(_playerSeat, out var player) || GetRules() is not { } rules)
        {
            return null;
        }

        draw ??= Draw;
        var outcomes = new Dictionary<int, int>();
        var rankings = new Dictionary<int, int>();
        var pupils = _actors.Values.Where(
            actor => actor.Seat != GameSession.TeacherSeat).ToArray();
        Actor? teacher = _actors.GetValueOrDefault(GameSession.TeacherSeat);
        int teacherOutcome = -2;
        if (assessmentKind < 2)
        {
            // 56A470 builds and shuffles a weighted ticket vector before drawing.
            foreach (var actor in pupils)
            {
                var tickets = ExamTickets(actor.Grades[assessmentKind]);
                outcomes[actor.Seat] = PickAssessmentTickets(
                    tickets,
                    draw);
            }
            // 569970 processes buckets from5 down to0. The shuffled pairs are then
            // sorted by (stat, seat), both descending; equal stats therefore use seat.
            foreach (var bucket in pupils.GroupBy(
                actor => outcomes[actor.Seat]).OrderByDescending(
                    group => group.Key))
            {
                var sameOutcomePupils = bucket.ToList();
                AssessmentShuffle(
                    sameOutcomePupils,
                    draw);
                foreach (var actor in sameOutcomePupils.OrderByDescending(
                    actor => actor.AbilityValues[assessmentKind]).ThenByDescending(
                        actor => actor.Seat))
                {
                    rankings[actor.Seat] = rankings.Count;
                    global::AAReborn.Gameplay.Class.Social.CampusSocialStatus pupilStatus = actor.Status;
                    int rankingOffset = 0x1fc + assessmentKind * 4;
                    pupilStatus.SetEncounterWord(rankingOffset, rankings[actor.Seat]);
                    global::AAReborn.Gameplay.Class.Social.CampusSocialRules assessmentRules = rules;
                    int moodRow = bucket.Key < 2 ? 7 : bucket.Key < 4 ? 6 : 5;
                    assessmentRules.ApplySpecialMood(
                        moodRow,
                        actor,
                        draw);
                }
            }
            if (teacher is not null && pupils.Length != 0)
            {
                // The divisor includes the teacher (569DC3), unlike ordinary teaching.
                int summedOneBasedOutcomes = outcomes.Values.Sum(
                    pupilOutcome => pupilOutcome + 1);
                double average = summedOneBasedOutcomes / (double)_actors.Count;
                int unclampedTeacherOutcome = (int)Math.Round(
                    average,
                    MidpointRounding.AwayFromZero) - 1;
                teacherOutcome = Math.Clamp(
                    unclampedTeacherOutcome,
                    0,
                    3);
                int gain = outcomes.Values.Sum(
                    pupilOutcome => pupilOutcome switch { 0 => -3, 1 => -1, 4 => 2, 5 => 4, _ => 0 });
                global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor examTeacher = teacher;
                int intelligenceGain = assessmentKind == 0 ? gain : 0;
                int strengthGain = assessmentKind == 1 ? gain : 0;
                int teacherClubCategory = AssessmentClubCategory(teacher);
                examTeacher.Train(intelligenceGain, strengthGain, teacherClubCategory);
            }
            if (teacher is not null)
            {
                outcomes[teacher.Seat] = teacherOutcome;
            }
        }
        else
        {
            // 569F30 excludes the teacher from each club's mean and head count.
            var clubResults = new Dictionary<int, int>();
            foreach (var club in pupils.GroupBy(
                actor => actor.Club).OrderBy(
                    group => group.Key))
            {
                double average = club.Average(
                    actor => actor.Grades[2]);
                int clubGrade = (int)Math.Round(
                    average,
                    MidpointRounding.AwayFromZero);
                int ticketGrade = clubGrade;
                int clubPupilCount = club.Count();
                global::System.Collections.Generic.List<int> clubOutcomeTickets = ClubAssessmentTickets(ticketGrade, clubPupilCount);
                int clubOutcome = PickAssessmentTickets(
                    clubOutcomeTickets,
                    draw);
                clubResults[club.Key] = clubOutcome;
                foreach (var actor in club)
                {
                    outcomes[actor.Seat] = clubOutcome;
                }
            }
            if (teacher is not null)
            {
                // Native MOV dword,+1F8,FE stores254, not signed-2. Its subsequent
                // table access is out of range; no stat gain is reconstructed for it.
                teacherOutcome = clubResults.GetValueOrDefault(teacher.Club, 254);
                outcomes[teacher.Seat] = teacherOutcome;
                if (teacherOutcome is >= 0 and <= 6)
                {
                    int gain = teacherOutcome switch
                    {
                        4 => 10,
                        5 => 20,
                        6 => 40,
                        _ => 0
                    };
                    global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor clubTeacher = teacher;
                    int clubIntelligenceGain = gain;
                    int clubStrengthGain = gain;
                    int clubTrainingCategory = AssessmentClubCategory(teacher);
                    clubTeacher.Train(clubIntelligenceGain, clubStrengthGain, clubTrainingCategory);
                }
            }
        }

        foreach (var actor in _actors.Values)
        {
            if (actor.Seat != GameSession.TeacherSeat || assessmentKind == 2)
            {
                global::AAReborn.Gameplay.Class.Social.CampusSocialStatus assessedStatus = actor.Status;
                int outcomeOffset = 0x1f0 + assessmentKind * 4;
                assessedStatus.SetEncounterWord(outcomeOffset, outcomes[actor.Seat]);
            }

            actor.Status.ResolveAssessmentAgreements(
                assessmentKind,
                outcomes[actor.Seat],
                seat => _actors.GetValueOrDefault(seat)?.Status,
                actor.Seat);
        }
        foreach (var actor in _actors.Values)
        {
            actor.Status.PruneAssessmentAgreements(assessmentKind);
            foreach (var otherActor in _actors.Values)
            {
                if (actor != otherActor)
                {
                    global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor opinionOwner = actor;
                    int counterpartSeat = otherActor.Seat;
                    bool hasAgreement = actor.Status.EncounterAgreement(0, otherActor.Seat) is not null ||
                        actor.Status.EncounterAgreement(1, otherActor.Seat) is not null;
                    opinionOwner.SetOpinion(counterpartSeat, 0x3f, hasAgreement);
                }
            }
        }

        bool playerTeacher = player.Seat == GameSession.TeacherSeat;
        int playerOutcome = outcomes[player.Seat];
        int resultRow, sound;
        if (assessmentKind == 2)
        {
            resultRow = playerTeacher && playerOutcome < 0 ? 212 : 206 + playerOutcome;
            sound = playerOutcome switch
            {
                5 => 11,
                4 => 10,
                2 or 3 => 9,
                _ => 8
            };
        }
        else if (playerTeacher)
        {
            resultRow = pupils.Length == 0 ? 217 : 202 + playerOutcome;
            sound = pupils.Length == 0 ? 8 : playerOutcome + 8;
        }
        else
        {
            int presentationTier = rankings[player.Seat] == 0 ? 3 : playerOutcome == 5 ? 2 : playerOutcome is >= 2 and <= 4 ? 1 : 0;
            resultRow = (assessmentKind == 0 ? 194 : 198) + presentationTier;
            sound = 8 + presentationTier;
        }

        return new(
            assessmentKind,
            playerOutcome,
            playerTeacher,
            resultRow,
            sound,
            outcomes,
            rankings);
    }

    private int AssessmentClubCategory(Actor actor)
    {
        return (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;
    }

    private static List<int> ExamTickets(int grade)
    {
        var tickets = new List<int>(AssessmentTicketCount);
        switch (grade)
        {
            case 1:
                Add(0, 80);
                Add(1, 20);
                break;
            case 2:
                Add(0, 50);
                Add(1, 50);
                break;
            case 3:
                Add(1, 50);
                Add(2, 50);
                break;
            case 4:
                Add(2, 50);
                Add(3, 50);
                break;
            case 5:
                Add(3, 50);
                Add(4, 50);
                break;
            case 6:
                Add(4, 50);
                Add(5, 50);
                break;
            case 7:
                Add(4, 20);
                Add(5, 80);
                break;
            case 8:
                Add(5, 100);
                break;
            default:
                Add(0, 100);
                break;
        }

        return tickets;

        void Add(int outcome, int ticketCount)
        {
            global::System.Collections.Generic.List<int> weightedTickets = tickets;
            global::System.Collections.Generic.IEnumerable<int> outcomeTickets = Enumerable.Repeat(outcome, ticketCount);
            weightedTickets.AddRange(outcomeTickets);
        }
    }

    // Instruction-derived weights: 56A99E selects pupil-count bands <=3,4..9,>=10.
    private static List<int> ClubAssessmentTickets(int grade, int pupilCount)
    {
        int band = pupilCount >= AssessmentLargeGroup ? 2 : pupilCount >= AssessmentMediumGroup ? 1 : 0;
        var tickets = new List<int>(AssessmentTicketCount);
        switch (grade)
        {
            case 1:
                Add(0, [50, 0, 0]);
                Add(1, [50, 50, 50]);
                Add(2, [0, 50, 50]);
                break;
            case 2:
                Add(1, [50, 0, 0]);
                Add(2, [50, 50, 50]);
                Add(3, [0, 50, 50]);
                break;
            case 3:
                Add(2, [50, 0, 0]);
                Add(3, [50, 50, 50]);
                Add(4, [0, 50, 50]);
                break;
            case 4:
                Add(3, [50, 20, 20]);
                Add(4, [50, 80, 80]);
                break;
            case 5:
                Add(3, [20, 0, 0]);
                Add(4, [80, 80, 50]);
                Add(5, [0, 20, 50]);
                break;
            case 6:
                Add(4, [80, 50, 20]);
                Add(5, [20, 50, 80]);
                break;
            case 7:
                Add(4, [50, 20, 0]);
                Add(5, [50, 80, 100]);
                break;
            case 8:
                Add(4, [20, 0, 0]);
                Add(5, [80, 100, 100]);
                break;
            default:
                var defaultTickets = Enumerable.Repeat(0, AssessmentTicketCount);
                tickets.AddRange(defaultTickets);
                break;
        }

        return tickets;

        void Add(int outcome, int[] weights)
        {
            global::System.Collections.Generic.List<int> weightedTickets = tickets;
            global::System.Collections.Generic.IEnumerable<int> outcomeTickets = Enumerable.Repeat(outcome, weights[band]);
            weightedTickets.AddRange(outcomeTickets);
        }
    }

    private static int PickAssessmentTickets(List<int> tickets, Func<int> draw)
    {
        AssessmentShuffle(
            tickets,
            draw);

        return tickets[draw() % tickets.Count];
    }

    // 595FC0 / 56B1D0 use forward Fisher-Yates, unlike the existing reverse helper.
    private static void AssessmentShuffle<T>(IList<T> entries, Func<int> draw)
    {
        for (int index = 1; index < entries.Count; index++)
        {
            int swapIndex = (draw() & AssessmentRandomMask) % (index + 1);
            (entries[index], entries[swapIndex]) = (entries[swapIndex], entries[index]);
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    // 56ACD0 marks reciprocal assessment promises only for a top-grade result.
    internal void ResolveAssessmentAgreements(
        int assessmentKind,
        int assessmentOutcome,
        Func<int, CampusSocialStatus?> find,
        int ownerSeat)
    {
        for (int index = 0; index < _agreements[0].Count; index++)
        {
            var agreement = _agreements[0][index];
            if (agreement.AssessmentKind != assessmentKind || (byte)agreement.EarnedFlag != 0)
            {
                continue;
            }

            var counterpartStatus = find(agreement.CounterpartSeat);
            int reciprocal = counterpartStatus?._agreements[1].FindIndex(
                entry => entry.CounterpartSeat == ownerSeat) ?? -1;
            if (reciprocal < 0)
            {
                _agreements[0][index] = new(-1, 0, 0);
                Changed = true;
            }
            else if (assessmentOutcome == 5)
            {
                _agreements[0][index] = agreement with
                {
                    EarnedFlag = (agreement.EarnedFlag & ~255) | 1
                };
                counterpartStatus!._agreements[1][reciprocal] = counterpartStatus._agreements[1][reciprocal] with
                {
                    EarnedFlag = (counterpartStatus._agreements[1][reciprocal].EarnedFlag & ~255) | 1
                };
                Changed = counterpartStatus.Changed = true;
            }
        }
    }

    // 519840 keeps only completed promises for this assessment kind.
    internal void PruneAssessmentAgreements(int assessmentKind)
    {
        foreach (var entries in _agreements)
        {
            if (entries.RemoveAll(
                entry => (byte)entry.EarnedFlag == 0 || entry.AssessmentKind != assessmentKind) != 0)
            {
                Changed = true;
            }
        }
    }
}
