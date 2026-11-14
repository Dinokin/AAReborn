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
        int Kind,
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
        int kind = cycleDay switch
        {
            AssessmentFirstDay => 0,
            AssessmentSecondDay => 1,
            AssessmentThirdDay => 2,
            _ => -1
        };
        if (kind < 0 || !_actors.TryGetValue(_playerSeat, out var player) || GetRules() is not { } rules)
        {
            return null;
        }

        draw ??= Draw;
        var outcomes = new Dictionary<int, int>();
        var rankings = new Dictionary<int, int>();
        var pupils = _actors.Values.Where(
            actor => actor.Seat != ClassSaves.TeacherSeat).ToArray();
        Actor? teacher = _actors.GetValueOrDefault(ClassSaves.TeacherSeat);
        int teacherOutcome = -2;
        if (kind < 2)
        {
            // 56A470 builds and shuffles a weighted ticket vector before drawing.
            foreach (var actor in pupils)
            {
                var tickets = ExamTickets(actor.Grades[kind]);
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
                var entries = bucket.ToList();
                AssessmentShuffle(
                    entries,
                    draw);
                foreach (var actor in entries.OrderByDescending(
                    actor => actor.Values[kind]).ThenByDescending(
                        actor => actor.Seat))
                {
                    rankings[actor.Seat] = rankings.Count;
                    global::CampusSocialStatus receiverStatus = actor.Status;
                    int computedOffset = 0x1fc + kind * 4;
                    receiverStatus.SetEncounterWord(computedOffset, rankings[actor.Seat]);
                    global::CampusSocialRules receiverRules = rules;
                    int computedRow = bucket.Key < 2 ? 7 : bucket.Key < 4 ? 6 : 5;
                    receiverRules.ApplySpecialMood(
                        computedRow,
                        actor,
                        draw);
                }
            }
            if (teacher is not null && pupils.Length != 0)
            {
                // The divisor includes the teacher (569DC3), unlike ordinary teaching.
                int summedOutcomes = outcomes.Values.Sum(
                    value => value + 1);
                double average = summedOutcomes / (double)_actors.Count;
                int computedValue10 = (int)Math.Round(
                    average,
                    MidpointRounding.AwayFromZero) - 1;
                teacherOutcome = Math.Clamp(
                    computedValue10,
                    0,
                    3);
                int gain = outcomes.Values.Sum(
                    value => value switch { 0 => -3, 1 => -1, 4 => 2, 5 => 4, _ => 0 });
                global::CampusSocialState.Actor receiverTeacher = teacher;
                int computedIntelligence = kind == 0 ? gain : 0;
                int computedStrength = kind == 1 ? gain : 0;
                int computedCategory = AssessmentClubCategory(teacher);
                receiverTeacher.Train(computedIntelligence, computedStrength, computedCategory);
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
                int grade = (int)Math.Round(
                    average,
                    MidpointRounding.AwayFromZero);
                int computedGrade = grade;
                int computedCount6 = club.Count();
                global::System.Collections.Generic.List<int> computedTickets = ClubAssessmentTickets(computedGrade, computedCount6);
                int result = PickAssessmentTickets(
                    computedTickets,
                    draw);
                clubResults[club.Key] = result;
                foreach (var actor in club)
                {
                    outcomes[actor.Seat] = result;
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
                    global::CampusSocialState.Actor receiverTeacher2 = teacher;
                    int computedIntelligence2 = gain;
                    int computedStrength2 = gain;
                    int computedCategory2 = AssessmentClubCategory(teacher);
                    receiverTeacher2.Train(computedIntelligence2, computedStrength2, computedCategory2);
                }
            }
        }

        foreach (var actor in _actors.Values)
        {
            if (actor.Seat != ClassSaves.TeacherSeat || kind == 2)
            {
                global::CampusSocialStatus receiverStatus2 = actor.Status;
                int computedOffset2 = 0x1f0 + kind * 4;
                receiverStatus2.SetEncounterWord(computedOffset2, outcomes[actor.Seat]);
            }

            actor.Status.ResolveAssessmentAgreements(
                kind,
                outcomes[actor.Seat],
                seat => _actors.GetValueOrDefault(seat)?.Status,
                actor.Seat);
        }
        foreach (var actor in _actors.Values)
        {
            actor.Status.PruneAssessmentAgreements(kind);
            foreach (var other in _actors.Values)
            {
                if (actor != other)
                {
                    global::CampusSocialState.Actor receiverActor = actor;
                    int computedTarget = other.Seat;
                    bool computedValue = actor.Status.EncounterAgreement(0, other.Seat) is not null ||
                        actor.Status.EncounterAgreement(1, other.Seat) is not null;
                    receiverActor.SetOpinion(computedTarget, 0x3f, computedValue);
                }
            }
        }

        bool playerTeacher = player.Seat == ClassSaves.TeacherSeat;
        int outcome = outcomes[player.Seat];
        int row, sound;
        if (kind == 2)
        {
            row = playerTeacher && outcome < 0 ? 212 : 206 + outcome;
            sound = outcome switch
            {
                5 => 11,
                4 => 10,
                2 or 3 => 9,
                _ => 8
            };
        }
        else if (playerTeacher)
        {
            row = pupils.Length == 0 ? 217 : 202 + outcome;
            sound = pupils.Length == 0 ? 8 : outcome + 8;
        }
        else
        {
            int result = rankings[player.Seat] == 0 ? 3 : outcome == 5 ? 2 : outcome is >= 2 and <= 4 ? 1 : 0;
            row = (kind == 0 ? 194 : 198) + result;
            sound = 8 + result;
        }

        return new(
            kind,
            outcome,
            playerTeacher,
            row,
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

        void Add(int result, int count)
        {
            global::System.Collections.Generic.List<int> receiverTickets = tickets;
            global::System.Collections.Generic.IEnumerable<int> computedCollection = Enumerable.Repeat(result, count);
            receiverTickets.AddRange(computedCollection);
        }
    }

    // Instruction-derived weights: 56A99E selects pupil-count bands <=3,4..9,>=10.
    private static List<int> ClubAssessmentTickets(int grade, int count)
    {
        int band = count >= AssessmentLargeGroup ? 2 : count >= AssessmentMediumGroup ? 1 : 0;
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

        void Add(int result, int[] weights)
        {
            global::System.Collections.Generic.List<int> receiverTickets2 = tickets;
            global::System.Collections.Generic.IEnumerable<int> computedCollection2 = Enumerable.Repeat(result, weights[band]);
            receiverTickets2.AddRange(computedCollection2);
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
            int other = (draw() & AssessmentRandomMask) % (index + 1);
            (entries[index], entries[other]) = (entries[other], entries[index]);
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    // 56ACD0 marks reciprocal assessment promises only for a top-grade result.
    internal void ResolveAssessmentAgreements(
        int kind,
        int result,
        Func<int, CampusSocialStatus?> find,
        int owner)
    {
        for (int index = 0; index < _agreements[0].Count; index++)
        {
            var agreement = _agreements[0][index];
            if (agreement.State != kind || (byte)agreement.Flag != 0)
            {
                continue;
            }

            var other = find(agreement.Seat);
            int reciprocal = other?._agreements[1].FindIndex(
                entry => entry.Seat == owner) ?? -1;
            if (reciprocal < 0)
            {
                _agreements[0][index] = new(-1, 0, 0);
                Changed = _agreementsChanged = true;
            }
            else if (result == 5)
            {
                _agreements[0][index] = agreement with
                {
                    Flag = (agreement.Flag & ~255) | 1
                };
                other!._agreements[1][reciprocal] = other._agreements[1][reciprocal] with
                {
                    Flag = (other._agreements[1][reciprocal].Flag & ~255) | 1
                };
                Changed = _agreementsChanged = other.Changed = other._agreementsChanged = true;
            }
        }
    }

    // 519840 keeps only completed promises for this assessment kind.
    internal void PruneAssessmentAgreements(int kind)
    {
        foreach (var entries in _agreements)
        {
            if (entries.RemoveAll(
                entry => (byte)entry.Flag == 0 || entry.State != kind) != 0)
            {
                Changed = _agreementsChanged = true;
            }
        }
    }
}
