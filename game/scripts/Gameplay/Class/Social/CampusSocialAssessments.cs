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

        if (assessmentKind < 0 || !_actors.TryGetValue(_playerSeat, out Actor? player) || GetRules() is not { } rules)
            return null;

        draw ??= CampusRandom.Draw;
        var outcomes = new Dictionary<int, int>();
        var playerRankedFirst = false;
        Actor[] pupils = _actors.Values.Where(actor => actor.Seat != GameSession.TeacherSeat).ToArray();
        Actor? teacher = _actors.GetValueOrDefault(GameSession.TeacherSeat);
        int teacherOutcome = -2;

        Span<int> tickets = stackalloc int[AssessmentTicketCount];

        if (assessmentKind < 2)
        {
            // 56A470 builds and shuffles a weighted ticket vector before drawing.
            foreach (Actor actor in pupils)
            {
                ExamTickets(actor.Grades[assessmentKind], tickets);
                outcomes[actor.Seat] = PickAssessmentTickets(tickets, draw);
            }

            // 569970 processes buckets from5 down to0. The shuffled pairs are then
            // sorted by (stat, seat), both descending; equal stats therefore use seat.
            var nextRank = 0;

            var bucket = new List<Actor>(pupils.Length);
            const int highestOutcome = 5;

            for (int outcome = highestOutcome; outcome >= 0; outcome--)
            {
                bucket.Clear();

                foreach (Actor pupil in pupils)
                {
                    if (outcomes[pupil.Seat] == outcome)
                        bucket.Add(pupil);
                }

                CampusRandom.ConsumeShuffleDraws(bucket.Count, draw);
                bucket.Sort(CompareAbility);

                foreach (Actor actor in bucket)
                {
                    if (nextRank == 0)
                        playerRankedFirst = actor.Seat == player.Seat;

                    actor.Status.SetEncounterCounter(EncounterCounterKind.IntelligenceRank + assessmentKind, nextRank);
                    nextRank++;
                    int moodRow = outcome < 2 ? 7 : outcome < 4 ? 6 : 5;
                    rules.ApplySpecialMood(moodRow, actor, draw);
                }
            }

            int CompareAbility(Actor left, Actor right)
            {
                int difference = right.AbilityValues[assessmentKind].CompareTo(left.AbilityValues[assessmentKind]);

                return difference == 0 ? right.Seat.CompareTo(left.Seat) : difference;
            }

            if (teacher is not null && pupils.Length != 0)
            {
                // The divisor includes the teacher (569DC3), unlike ordinary teaching.
                int summedOneBasedOutcomes = outcomes.Values.Sum(pupilOutcome => pupilOutcome + 1);
                double average = summedOneBasedOutcomes / (double)_actors.Count;
                int unclampedTeacherOutcome = (int)Math.Round(average, MidpointRounding.AwayFromZero) - 1;
                teacherOutcome = Math.Clamp(unclampedTeacherOutcome, 0, 3);

                int gain = outcomes.Values.Sum(pupilOutcome => pupilOutcome switch
                {
                    0 => -3,
                    1 => -1,
                    4 => 2,
                    5 => 4,
                    _ => 0
                });

                int intelligenceGain = assessmentKind == 0 ? gain : 0;
                int strengthGain = assessmentKind == 1 ? gain : 0;
                int teacherClubCategory = AssessmentClubCategory(teacher);
                teacher.Train(intelligenceGain, strengthGain, teacherClubCategory);
            }

            if (teacher is not null)
                outcomes[teacher.Seat] = teacherOutcome;
        }
        else
        {
            // 569F30 excludes the teacher from each club's mean and head count.
            var clubResults = new Dictionary<int, int>();

            foreach (IGrouping<int, Actor> club in pupils.GroupBy(actor => actor.Club).OrderBy(group => group.Key))
            {
                double average = club.Average(actor => actor.Grades[2]);
                var clubGrade = (int)Math.Round(average, MidpointRounding.AwayFromZero);
                int clubPupilCount = club.Count();
                ClubAssessmentTickets(clubGrade, clubPupilCount, tickets);
                int clubOutcome = PickAssessmentTickets(tickets, draw);
                clubResults[club.Key] = clubOutcome;

                foreach (Actor actor in club)
                    outcomes[actor.Seat] = clubOutcome;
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

                    int clubTrainingCategory = AssessmentClubCategory(teacher);
                    teacher.Train(gain, gain, clubTrainingCategory);
                }
            }
        }

        foreach (Actor actor in _actors.Values)
        {
            if (actor.Seat != GameSession.TeacherSeat || assessmentKind == 2)
            {
                EncounterCounterKind grade = EncounterCounterKind.IntelligenceAssessment + assessmentKind;
                actor.Status.SetEncounterCounter(grade, outcomes[actor.Seat]);
            }

            actor.Status.ResolveAssessmentAgreements(assessmentKind, outcomes[actor.Seat], seat => _actors.GetValueOrDefault(seat)?.Status, actor.Seat);
        }

        foreach (Actor actor in _actors.Values)
        {
            actor.Status.PruneAssessmentAgreements(assessmentKind);

            foreach (Actor otherActor in _actors.Values)
            {
                if (actor != otherActor)
                {
                    int counterpartSeat = otherActor.Seat;
                    bool hasAgreement = actor.Status.EncounterAgreement(0, otherActor.Seat) is not null || actor.Status.EncounterAgreement(1, otherActor.Seat) is not null;
                    actor.SetOpinion(counterpartSeat, 0x3f, hasAgreement);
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
            int presentationTier = playerRankedFirst ? 3 : playerOutcome == 5 ? 2 : playerOutcome is >= 2 and <= 4 ? 1 : 0;
            resultRow = (assessmentKind == 0 ? 194 : 198) + presentationTier;
            sound = 8 + presentationTier;
        }

        return new AssessmentResult(resultRow, sound);
    }

    private int AssessmentClubCategory(Actor actor) => (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;

    private static void ExamTickets(int grade, Span<int> tickets)
    {
        const int evenSplit = AssessmentTicketCount / 2;
        const int lowGradeSplit = 80;
        const int highGradeSplit = AssessmentTicketCount - lowGradeSplit;

        switch (grade)
        {
            case 1:
                tickets[..lowGradeSplit].Fill(0);
                tickets[lowGradeSplit..].Fill(1);

                break;
            case >= 2 and <= 6:
                tickets[..evenSplit].Fill(grade - 2);
                tickets[evenSplit..].Fill(grade - 1);

                break;
            case 7:
                tickets[..highGradeSplit].Fill(4);
                tickets[highGradeSplit..].Fill(5);

                break;
            case 8:
                tickets.Fill(5);

                break;
            default:
                tickets.Clear();

                break;
        }
    }

    // Instruction-derived weights: 56A99E selects pupil-count bands <=3,4..9,>=10.
    private static void ClubAssessmentTickets(int grade, int pupilCount, Span<int> tickets)
    {
        int band = pupilCount >= AssessmentLargeGroup ? 2 : pupilCount >= AssessmentMediumGroup ? 1 : 0;
        var cursor = 0;

        switch (grade)
        {
            case 1:
                cursor += Fill(tickets[cursor..], 0, [
                    50,
                    0,
                    0
                ], band);

                cursor += Fill(tickets[cursor..], 1, [
                    50,
                    50,
                    50
                ], band);

                Fill(tickets[cursor..], 2, [
                    0,
                    50,
                    50
                ], band);

                break;
            case 2:
                cursor += Fill(tickets[cursor..], 1, [
                    50,
                    0,
                    0
                ], band);

                cursor += Fill(tickets[cursor..], 2, [
                    50,
                    50,
                    50
                ], band);

                Fill(tickets[cursor..], 3, [
                    0,
                    50,
                    50
                ], band);

                break;
            case 3:
                cursor += Fill(tickets[cursor..], 2, [
                    50,
                    0,
                    0
                ], band);

                cursor += Fill(tickets[cursor..], 3, [
                    50,
                    50,
                    50
                ], band);

                Fill(tickets[cursor..], 4, [
                    0,
                    50,
                    50
                ], band);

                break;
            case 4:
                cursor += Fill(tickets[cursor..], 3, [
                    50,
                    20,
                    20
                ], band);

                Fill(tickets[cursor..], 4, [
                    50,
                    80,
                    80
                ], band);

                break;
            case 5:
                cursor += Fill(tickets[cursor..], 3, [
                    20,
                    0,
                    0
                ], band);

                cursor += Fill(tickets[cursor..], 4, [
                    80,
                    80,
                    50
                ], band);

                Fill(tickets[cursor..], 5, [
                    0,
                    20,
                    50
                ], band);

                break;
            case 6:
                cursor += Fill(tickets[cursor..], 4, [
                    80,
                    50,
                    20
                ], band);

                Fill(tickets[cursor..], 5, [
                    20,
                    50,
                    80
                ], band);

                break;
            case 7:
                cursor += Fill(tickets[cursor..], 4, [
                    50,
                    20,
                    0
                ], band);

                Fill(tickets[cursor..], 5, [
                    50,
                    80,
                    100
                ], band);

                break;
            case 8:
                cursor += Fill(tickets[cursor..], 4, [
                    20,
                    0,
                    0
                ], band);

                Fill(tickets[cursor..], 5, [
                    80,
                    100,
                    100
                ], band);

                break;
            default:
                tickets.Clear();

                break;
        }
    }

    private static int Fill(Span<int> tickets, int outcome, ReadOnlySpan<int> weights, int band)
    {
        tickets[..weights[band]].Fill(outcome);

        return weights[band];
    }

    private static int PickAssessmentTickets(Span<int> tickets, Func<int> draw)
    {
        AssessmentShuffle(tickets, draw);

        return tickets[draw() % tickets.Length];
    }

    // 595FC0 / 56B1D0 use forward Fisher-Yates, unlike the existing reverse helper.
    private static void AssessmentShuffle<T>(Span<T> entries, Func<int> draw)
    {
        for (var index = 1; index < entries.Length; index++)
        {
            int swapIndex = (draw() & AssessmentRandomMask) % (index + 1);
            (entries[index], entries[swapIndex]) = (entries[swapIndex], entries[index]);
        }
    }

    internal sealed record AssessmentResult(int ResultRow, int SoundSlot);
}

internal sealed partial class CampusSocialStatus
{
    // 56ACD0 marks reciprocal assessment promises only for a top-grade result.
    internal void ResolveAssessmentAgreements(int assessmentKind, int assessmentOutcome, Func<int, CampusSocialStatus?> find, int ownerSeat)
    {
        for (var index = 0; index < _agreements[0].Count; index++)
        {
            Agreement agreement = _agreements[0][index];

            if (agreement.AssessmentKind != assessmentKind || (byte)agreement.EarnedFlag != 0)
                continue;

            CampusSocialStatus? counterpartStatus = find(agreement.CounterpartSeat);
            int reciprocal = counterpartStatus?._agreements[1].FindIndex(entry => entry.CounterpartSeat == ownerSeat) ?? -1;

            if (reciprocal < 0)
            {
                _agreements[0][index] = new Agreement(-1, 0, 0);
                _planningCopy = null;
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

                counterpartStatus._planningCopy = null;
                _planningCopy = null;
            }
        }
    }

    // 519840 keeps only completed promises for this assessment kind.
    internal void PruneAssessmentAgreements(int assessmentKind)
    {
        foreach (List<Agreement> entries in _agreements)
        {
            if (entries.RemoveAll(entry => (byte)entry.EarnedFlag == 0 || entry.AssessmentKind != assessmentKind) != 0)
                _planningCopy = null;
        }
    }
}