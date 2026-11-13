internal sealed partial class CampusSocialState
{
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
        int kind = period switch
        {
            CampusPeriod.MorningLessons => 0,
            CampusPeriod.AfternoonLessons => 1,
            CampusPeriod.ClubActivity => 2,
            _ => -1,
        };
        if (kind < 0 || effort is < -1 or > 2 || !_actors.TryGetValue(_playerSeat, out var player) ||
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
        Actor? teacher = _actors.GetValueOrDefault(24);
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
                float factor = 1;
                if (teacher is not null && (kind != 2 || actor.Club == teacher.Club))
                {
                    // 56AE20 consumes both opening rolls even for an NPC teacher.
                    int hardShift = draw() % 2 == 0 ? 254 : 2;
                    int quickShift = draw() % 2 == 0 ? 255 : 1;
                    int grade = teacher.Grades[kind];
                    if (teacher.IsPlayer)
                    {
                        // MOVZX at 56AEF3/56AF0C/56AF29 preserves the unsigned byte:
                        // the nominal -2/-1 branches are 254/255 before clamping.
                        grade += effort switch
                        {
                            0 => hardShift,
                            1 => quickShift,
                            _ => 0
                        };
                    }
                    factor = GroupTeacherFactors[Math.Clamp(grade, 0, 8)];
                }
                Complete(actor, CampusSocialRules.PickTrainingOutcome(
                    actor.Mood.CurrentAverage(GroupTrainingWeights) * factor, draw));
            }
        }

        // 45DB63..DBCB rolls all three efforts after resolving the NPC pupils.
        float hard = draw() % 2 == 0 ? 0 : 40;
        float quick = draw() % 2 == 0 ? 5 : 35;
        float normal = 10f + draw() * (1f / 32767f) * 20f;
        bool playerTeacher = player.Seat == 24;
        int playerOutcome;
        if (playerTeacher)
        {
            // The teacher does not receive pupil training or mood. 45DD1A..27 truncates
            // the mean of completed, non-absent pupils rather than running a lottery.
            var pupils = outcomes.Values.Where(
                outcome => outcome != -1).ToArray();
            playerOutcome = Absent(player.Seat) ? -1 : pupils.Length == 0 ? -2 : pupils.Sum() / pupils.Length;
            outcomes[player.Seat] = playerOutcome;
        }
        else
        {
            float score = effort switch
            {
                0 => hard,
                1 => quick,
                2 => normal,
                _ => 0
            };
            playerOutcome = Absent(player.Seat) ? -1
                : CampusSocialRules.AdditionalFlag("max_training_bonus") ? 3
                : CampusSocialRules.PickTrainingOutcome(score, draw);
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
                    if (owner != other && _relationships.TryGetValue((owner.Seat, other.Seat), out var relation))
                    {
                        rules.ApplyRelationshipValues(
                            rows[outcomes.GetValueOrDefault(owner.Seat) != -1 &&
                        outcomes.GetValueOrDefault(other.Seat) == -1 ? 51 : 52],
                            owner,
                            other,
                            relation,
                            draw);
                    }
                }
            }
        }

        int baseRow = kind switch
        {
            0 => 82,
            1 => 90,
            _ => 98
        };
        // Native absence rows213/214 depend on a separate runtime mode at actor+54.
        // Return no presentation row until the caller supplies that provenance.
        int row = playerOutcome == -1 ? -1 : playerTeacher && _actors.Count == 1 ? 216
            : baseRow + (playerTeacher ? 4 : 0) + playerOutcome;

        return new(
            playerOutcome,
            playerTeacher,
            row,
            outcomes);

        void Complete(Actor actor, int outcome)
        {
            int category = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;
            if (outcome == -1)
            {
                var (intelligence, strength) = (kind, category) switch
                {
                    (0, _) or (2, 5 or 6) => (-6, -2),
                    (1, _) or (2, < 5) => (-2, -6),
                    _ => (-3, -3),
                };
                actor.Train(intelligence, strength, category);
            }
            else
            {
                CampusSocialRules.ApplyTrainingGains(
                    kind,
                    category,
                    outcome,
                    actor);
            }

            outcomes[actor.Seat] = outcome;
            // 53DF80 uses the scheduled flag and selects54+result, including absence53.
            rules.ApplyTrainingMood(54 + outcome, actor, draw);
        }
    }
}
