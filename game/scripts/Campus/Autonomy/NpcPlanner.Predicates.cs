internal sealed partial class NpcPlanner
{
    private float GroupWeight(
        int group,
        int seat,
        int room,
        CampusPeriod period,
        int mood,
        int sociability,
        ClassData details,
        NpcCandidate[] targets,
        CampusSocialState social)
    {
        // 57AF40 emits the shared sociability, mood, virtue, and trait flags in consecutive rows.
        int virtue = Math.Clamp(social.Virtue(seat), 0, 4);
        var flags = new SortedSet<int>
        {
            0,
            1 + sociability,
            6 + mood,
            15 + virtue
        };
        for (int trait = 0; trait < 39; trait++)
        {
            if (social.HasTrait(seat, trait))
            {
                flags.Add(21 + trait);
            }
        }

        var related = details.Roster.Keys.Where(
            other => other != seat);
        if (related.Any(
            other => social.HasLover(seat, other)))
        {
            flags.Add(62);
        }

        if (related.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0))
        {
            flags.Add(63);
        }

        if (related.Any(
            other => social.RelationshipLevel(seat, other, 0) == 1))
        {
            flags.Add(64);
        }

        if (related.Any(
            other => social.RelationshipLevel(seat, other, 3) != 2))
        {
            flags.Add(65);
        }

        Flag(flags, 60, social.HasNpcRoomReservation(seat, room));
        if (room == 39 && details.Weekday == DayOfWeek.Sunday &&
            period is >= CampusPeriod.BeforeClass and <= CampusPeriod.BeforeClubs &&
            related.Any(
                other => social.HasDatePromise(seat, other)))
        {
            flags.Add(61);
        }

        for (int kind = 0; kind < 5; kind++)
        {
            Flag(flags, 66 + kind, social.HasDailyAcceptedReceived(seat, 5 + kind));
        }

        if (seat == 24)
        {
            flags.Add(71);
        }

        return CoefficientProduct(_groupFactors, group, flags);
    }

    private void EmitActionFlags(
        SortedSet<int> flags,
        int action,
        int seat,
        int room,
        CampusPeriod period,
        int mood,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        int column = _columns[action].Action;
        flags.Add(0);
        var member = details.Roster[seat];
        var roster = details.Roster.Keys.Where(
            other => other != seat).ToArray();
        bool groupAction = CampusGroupRules.Supports(action);
        bool ready = UniformReady(seat, period, details);
        bool visited = HasVisitedClassroom(seat, room);
        bool ate = social.HasGroupCompletion(seat, 56);
        bool rested = social.HasGroupCompletion(seat, 57);
        Flag(flags, 5, period != CampusPeriod.BeforeClass);
        Flag(
            flags,
            6,
            subjects.Count(
                target => target.Seat != seat && target.Room == room) < 3);
        Flag(flags, 8, seat == 24);
        Flag(
            flags,
            9,
            roster.All(
                other => details.Roster[other].Club != member.Club));
        Flag(flags, 10, period != CampusPeriod.Lunch);
        Flag(flags, 11, period != CampusPeriod.BeforeClubs);
        Flag(flags, 13, !ready);
        Flag(flags, 19, details.Weekday == DayOfWeek.Sunday);
        Flag(flags, 47, social.HasTrait(seat, 5));
        Flag(flags, 49, social.HasTrait(seat, 7));
        Flag(flags, 50, social.HasTrait(seat, 8));
        Flag(flags, 51, social.HasTrait(seat, 9));
        Flag(flags, 52, social.HasTrait(seat, 10));
        Flag(flags, 54, social.HasTrait(seat, 12));
        Flag(flags, 55, social.HasTrait(seat, 13));
        Flag(flags, 57, social.HasTrait(seat, 14));
        Flag(flags, 58, social.HasTrait(seat, 15));
        Flag(flags, 62, social.HasTrait(seat, 19));
        Flag(flags, 63, social.HasTrait(seat, 20));
        Flag(flags, 65, social.HasTrait(seat, 21));
        Flag(flags, 66, social.HasTrait(seat, 22));
        Flag(flags, 67, social.HasTrait(seat, 23));
        Flag(flags, 68, !social.HasTrait(seat, 23) && ate);
        Flag(flags, 69, !social.HasTrait(seat, 23) && rested);
        Flag(flags, 71, social.HasTrait(seat, 24));
        Flag(
            flags,
            76,
            social.HasTrait(seat, 27) && roster.Any(
                other =>
            social.Grade(other, 0) > social.Grade(seat, 0) && social.Grade(other, 1) > social.Grade(seat, 1)));
        if (social.HasTrait(seat, 28))
        {
            var loves = roster.Where(
                other => social.RelationshipLevel(seat, other, 0) == 0).ToArray();
            var hates = roster.Where(
                other => social.RelationshipLevel(seat, other, 3) < 2).ToArray();
            Flag(flags, 78, loves.Length > 0);
            Flag(
                flags,
                79,
                loves.Any(
                    other => roster.Any(
                        third =>
                third != other && social.RelationshipLevel(other, third, 0) < 2)));
            Flag(
                flags,
                80,
                loves.Any(
                    other => roster.Any(
                        third =>
                third != other && social.RelationshipLevel(third, other, 0) < 2)));
            Flag(flags, 81, hates.Length > 0);
            Flag(
                flags,
                82,
                hates.Any(
                    other => roster.Any(
                        third =>
                third != other && social.RelationshipLevel(other, third, 0) == 0)));
        }
        Flag(flags, 83, social.HasTrait(seat, 29));
        Flag(flags, 88, social.HasTrait(seat, 32));
        // 57B1E0 emits the actor's Rainbow flag at row96, independently of recipient row115.
        Flag(flags, 96, social.HasTrait(seat, 38));
        for (int positive = 0; positive < 2; positive++)
        {
            int favoredMood = positive == 0 ? 4 : 3;
            int firstRow = positive == 0 ? 97 : 99;
            Flag(
                flags,
                firstRow,
                subjects.Any(
                    target => target.Seat != seat && Mood(target.Seat, social) == favoredMood && Affinity(seat, target.Seat, social) == 0));
            Flag(
                flags,
                firstRow + 1,
                subjects.Any(
                    target => target.Seat != seat && Mood(target.Seat, social) == favoredMood && Affinity(seat, target.Seat, social) < 2));
        }
        for (int kind = 0; kind < 3; kind++)
        {
            int grade = social.Grade(seat, kind);
            Flag(flags, 106 + kind * 2, grade >= 6);
            Flag(flags, 107 + kind * 2, grade < 3);
        }
        Flag(flags, 112, social.HasHistoryEvent(
            seat,
            13,
            null,
            2));
        Flag(flags, 113, social.HasHistoryEvent(
            seat,
            15,
            null,
            2));
        Flag(flags, 114, social.HasHistoryEvent(
            seat,
            16,
            null,
            2));
        Flag(flags, 115, social.HasHistoryEvent(
            seat,
            10,
            null,
            2) ||
            social.HasHistoryEvent(
                seat,
                9,
                null,
                2) || social.HasHistoryEvent(
                    seat,
                    11,
                    null,
                    2));
        Flag(flags, 116, social.HasHistoryEvent(
            seat,
            7,
            null,
            2));
        Flag(flags, 118, social.HasHistoryEvent(
            seat,
            59,
            1,
            null,
            -1,
            seat));
        Flag(flags, 119, social.HasHistoryEvent(
            seat,
            59,
            1,
            null,
            seat));
        Flag(flags, 120, social.HasHistoryEvent(
            seat,
            60,
            1,
            null,
            -1,
            seat));
        Flag(flags, 121, social.HasHistoryEvent(
            seat,
            60,
            1,
            null,
            seat));
        Flag(flags, 122, social.HasHistoryEvent(
            seat,
            62,
            1,
            null,
            -1,
            seat));
        Flag(flags, 123, social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            seat));
        Flag(flags, 124, social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            -1,
            seat));
        Flag(flags, 125, social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat));
        int week = Math.Max(details.CycleDay - 1, 0) / 7;
        if (week is 1 or 3 or 5)
        {
            Flag(flags, 126 + (week - 1) / 2, true);
        }

        for (int kind = 0; kind < 3; kind++)
        {
            Flag(flags, 135 + kind, social.HasDailyReceived(seat, 5 + kind, acceptedOnly: true));
        }
        // 57B1E0 emits four distinct outfit flags (modes 0..3).
        Flag(flags, 138 + Math.Clamp(schoolDay?.Outfit(seat) ?? 0, 0, 3), true);
        Flag(
            flags,
            143,
            period == CampusPeriod.Evening &&
            social.History(seat, 33).Any(
                entry => entry.Class == 3));
        Flag(flags, 144, details.Weekday != DayOfWeek.Sunday &&
            period == CampusPeriod.BeforeClass && social.HasHistoryEvent(
                seat,
                32,
                null,
                2));
        Flag(
            flags,
            145,
            details.Weekday != DayOfWeek.Sunday &&
            period == CampusPeriod.BeforeClass && social.History(seat, 33).Any(
                entry => entry.Class == 3));
        Flag(flags, 150, social.Virtue(seat) == 0);
        Flag(flags, 151, social.Virtue(seat) == 1);
        Flag(
            flags,
            157,
            social.History(seat, 30).Any(
                entry =>
            entry.Value == 1 && entry.Seats.Length > 0 && (social.RelationshipLevel(seat, entry.Seats[0], 0) == 2 ||
                social.RelationshipLevel(seat, entry.Seats[0], 1) == 2)));
        int? clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member);
        Flag(flags, 172, room == 4 + member.Gender || room == clubRoom);
        Flag(flags, 190, social.HasHistoryEvent(
            seat,
            7,
            null,
            1));
        Flag(flags, 193, social.HasHistoryEvent(
            seat,
            56,
            null,
            1));
        Flag(
            flags,
            206,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 3) < 2));
        Flag(
            flags,
            207,
            roster.All(
                other => Affinity(seat, other, social) >= 2));
        Flag(flags, 234, period == CampusPeriod.BeforeClass && visited);
        Flag(flags, 242, period == CampusPeriod.BeforeClass && ready && !visited);
        Flag(flags, 243, period == CampusPeriod.Lunch && !ready && !ate && room == 19);
        Flag(flags, 244, period == CampusPeriod.BeforeClubs && ready && !rested);
        Flag(flags, 245, period == CampusPeriod.BeforeClubs && !ready && !rested);
        Flag(flags, 247, period == CampusPeriod.BeforeClubs && !ready && room is 28 or 29 or 32);
        Flag(flags, 248, period == CampusPeriod.Evening && !ready && room == clubRoom &&
            (uint)member.Club < details.Clubs.Count && details.Clubs[member.Club].Category < 5);
        if (action == 23)
        {
            Flag(flags, 129, social.HasHistoryEvent(
                seat,
                57,
                null,
                2,
                -1,
                seat));
            Flag(flags, 131, IsOwnChangingRoom(room, member.Gender));
        }
        if (action == 31)
        {
            Flag(
                flags,
                134,
                roster.Any(
                    other =>
                social.StoredConversation(
                    seat,
                    other,
                    31,
                    sent: true).Acceptances > 0 ||
                social.StoredConversation(
                    seat,
                    other,
                    32,
                    sent: false).Acceptances > 0));
            int virtue = social.Virtue(seat);
            if (virtue is >= 2 and <= 4)
            {
                Flag(flags, 150 + virtue, true);
            }

            bool lovesAnyone = roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0);
            Flag(flags, 204, lovesAnyone);
            Flag(
                flags,
                205,
                roster.Any(
                    other => social.RelationshipLevel(seat, other, 0) == 1));
            Flag(flags, 237, social.HasTrait(seat, 5) && !lovesAnyone);
            Flag(flags, 246, period == CampusPeriod.Evening && ready);
        }
        if (action == 41)
        {
            EmitConfessionActionFlags(
                flags,
                column,
                seat,
                roster,
                social);
        }

        if (CampusSocialState.IsEncounterConversation(action))
        {
            EmitEncounterActionFlags(
                flags,
                column,
                action,
                seat,
                room,
                mood,
                details,
                subjects,
                social);
        }

        EmitOrdinarySharedActionFlags(
            flags,
            column,
            action,
            seat,
            room,
            period,
            mood,
            details,
            subjects,
            social);
        Flag(flags, 256, mood == 4);

        return;
    }

    private void EmitRecipientFlags(
        SortedSet<int> flags,
        int action,
        int column,
        int seat,
        NpcCandidate target,
        int? recipientOfTopic,
        CampusPeriod period,
        int mood,
        ClassData details,
        CampusSocialState social)
    {
        int recipient = target.Seat;
        var actor = details.Roster[seat];
        var member = details.Roster[recipient];
        int love = social.RelationshipLevel(seat, recipient, 0);
        int like = social.RelationshipLevel(seat, recipient, 1);
        int dislike = social.RelationshipLevel(seat, recipient, 2);
        int hate = social.RelationshipLevel(seat, recipient, 3);
        int recipientMood = Mood(recipient, social);
        int basis = love == 0 ? 2 : like == 0 ? 3 : love == 1 ? 4 : like == 1 ? 5 : hate < 2 ? 6 : dislike <= 1 ? 7 : 8;
        flags.Add(0);
        flags.Add(basis);
        EmitOrdinarySharedRecipientFlags(
            flags,
            column,
            action,
            seat,
            target,
            recipientOfTopic,
            period,
            details,
            social);
        Flag(flags, 13, social.HasOpinionFlag(seat, recipient, 6));
        for (int row = 15; row <= 18; row++)
        {
            Flag(flags, row, social.HasOpinionFlag(seat, recipient, 0x3a + row - 15));
        }

        Flag(
            flags,
            19,
            love != 0 && social.History(seat, 66)
            .Any(
                entry => entry.Value > 0 && entry.Matches(recipient, seat, -1)));
        Flag(flags, 20, social.HasHistoryEvent(
            seat,
            65,
            1,
            2,
            -1,
            seat,
            recipient));
        Flag(flags, 21, recipientMood != 4);
        Flag(flags, 22, recipientMood != 3);
        Flag(flags, 23, actor.Club != member.Club);
        Flag(flags, 25, target.Room == 19);
        Flag(flags, 26, social.HasHistorySeat(
            seat,
            37,
            2,
            recipient));
        Flag(flags, 27, social.HasHistorySeat(
            seat,
            38,
            2,
            recipient));
        Flag(flags, 31, social.HasHistorySeat(
            seat,
            20,
            2,
            recipient));
        bool lover = social.HasLover(seat, recipient);
        Flag(flags, lover ? 32 : 33, true);
        Flag(
            flags,
            51,
            social.History(seat, 71)
            .Any(
                entry => entry.Class < 2 && entry.Value > 3 && entry.Matches(recipient, -1, -1)));

        var others = details.Roster.Keys.Where(
            other => other != seat && other != recipient);
        Flag(flags, 54, social.HasTrait(seat, 0) && social.HasHistoryEvent(
            seat,
            70,
            null,
            2,
            recipient));
        Flag(flags, 57 + member.Gender, social.HasTrait(seat, 2 + member.Gender) && love != 0 && like != 0);
        Flag(flags, 59, social.HasTrait(seat, 4) && social.RelationshipLevel(recipient, seat, 0) < 2);
        Flag(
            flags,
            60,
            social.HasTrait(seat, 4) &&
            social.RelationshipLevel(recipient, seat, 0) == 0 && others.Any(
                other => social.HasLover(recipient, other)));
        Flag(flags, 67, social.HasTrait(seat, 8) && like == 0 && social.RelationshipLevel(recipient, seat, 1) == 0);
        Flag(flags, 68, social.HasTrait(seat, 8) && love == 0 && social.RelationshipLevel(recipient, seat, 0) == 0);
        Flag(flags, 69, social.HasTrait(seat, 9) && mood == 0);
        Flag(flags, 70, social.HasTrait(seat, 10) && social.Sociability(recipient) > 2);
        Flag(
            flags,
            71,
            social.HasTrait(seat, 11) && others.Any(
                other =>
            social.RelationshipLevel(seat, other, 0) == 0 && social.RelationshipLevel(other, recipient, 0) < 2));
        Flag(flags, 72, social.HasTrait(seat, 26) && Affinity(recipient, seat, social) > 1);
        Flag(flags, 73, social.HasTrait(seat, 13) && recipientMood == 6 &&
            OrientationPair(seat, actor.Gender == member.Gender, social) >= 0);
        Flag(flags, 74, social.HasTrait(seat, 14) && !social.History(recipient, 45).Any());
        Flag(flags, 75, social.HasTrait(seat, 15) && recipientMood is 7 or 8);
        Flag(
            flags,
            77,
            social.HasTrait(seat, 11) && others.Any(
                other =>
            social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(other, recipient, 1) < 2));
        Flag(flags, 79, social.HasTrait(seat, 19));
        if (social.HasTrait(seat, 20))
        {
            Flag(
                flags,
                81,
                others.Any(
                    other =>
                social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(recipient, other, 1) > 1));
            Flag(
                flags,
                82,
                others.Any(
                    other =>
                social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(other, recipient, 0) == 0));
        }
        Flag(
            flags,
            83,
            Enumerable.Range(5, 5).Any(
                id => social.HasDailyReceived(recipient, id)));
        Flag(
            flags,
            84,
            social.HasTrait(seat, 21) && others.Any(
                other =>
            social.RelationshipLevel(recipient, other, 3) < 2 && social.RelationshipLevel(other, recipient, 3) < 2));
        Flag(flags, 86, social.HasTrait(seat, 23) &&
            period == CampusPeriod.Lunch && !social.HasGroupCompletion(recipient, 56));
        Flag(flags, 87, social.HasTrait(seat, 23) &&
            !social.HasGroupCompletion(recipient, 57));
        Flag(
            flags,
            89,
            social.HasTrait(seat, 24) && !details.Roster.Keys.Any(
                other => social.HasLover(recipient, other)));
        Flag(flags, 90, social.HasTrait(seat, 24) && love < 2 && social.HasOtherLover(recipient, seat));
        Flag(flags, 91, social.HasTrait(seat, 25) && lover);
        if (social.HasTrait(seat, 28))
        {
            Flag(flags, 98, social.HasTrait(recipient, 31));
            Flag(flags, 99, love == 0);
            Flag(
                flags,
                100,
                love == 0 && others.Any(
                    other =>
                social.RelationshipLevel(other, recipient, 0) < 2));
            Flag(
                flags,
                101,
                love == 0 && others.Any(
                    other =>
                social.RelationshipLevel(recipient, other, 0) == 0));
            Flag(flags, 102, hate < 2);
            Flag(
                flags,
                103,
                hate < 2 && others.Any(
                    other =>
                social.RelationshipLevel(other, recipient, 0) == 0));
            if (actor.Gender == 1 && member.Gender == 1 &&
                OrientationPair(seat, true, social) >= 0)
            {
                int partnerCount = StrongLoveCount(recipient);
                Flag(
                    flags,
                    104,
                    details.Roster.Keys.All(
                        other => StrongLoveCount(other) <= partnerCount));
            }
        }
        Flag(flags, 105, social.HasTrait(seat, 29) &&
            social.Grade(seat, 0) < social.Grade(recipient, 0) && social.Grade(seat, 1) < social.Grade(recipient, 1));
        Flag(flags, 106, social.HasTrait(seat, 28) && actor.Club == member.Club &&
            social.Grade(seat, 2) < social.Grade(recipient, 2));
        Flag(flags, 109, social.HasTrait(seat, 31) && social.HasTrait(recipient, 28));
        Flag(flags, 115, social.HasTrait(recipient, 38));
        int playerSeat = details.PlayerSeat;
        if (Factor(_targetFactors, 116, column) != 1 && actor.Gender == 0 &&
            details.Roster.TryGetValue(playerSeat, out var player) && player.Gender == 0 &&
            OrientationPair(seat, actor.Gender == member.Gender, social) >= 0 &&
            (social.HasTrait(seat, 4) || social.HasTrait(seat, 27) || social.HasTrait(seat, 28)))
        {
            var mostNoted = social.History(playerSeat, 1)
                .Where(
                    entry => entry.Value > 2 && entry.Seats.Length > 0)
                .MaxBy(
                    entry => entry.Value);
            Flag(flags, 116, mostNoted?.Seats[0] == recipient);
        }
        Flag(
            flags,
            121,
            action == 9 && seat == 24 &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => other != seat && social.HasStatusSeatFlag(recipient, other)));
        Flag(flags, 122, action == 8 && seat == 24 &&
            (social.HasDailyAcceptedSent(recipient, 34) || social.HasDailyAcceptedReceived(recipient, 34)));
        Flag(flags, 124, actor.Club == member.Club);
        bool needsAdvice = social.HasHistoryEvent(
            recipient,
            30,
            null,
            2) ||
            social.HasHistoryEvent(
                recipient,
                23,
                null,
                2) || social.HasHistoryEvent(
                    recipient,
                    25,
                    null,
                    2);
        Flag(
            flags,
            148,
            details.Roster.Keys.Any(
                other => social.RelationshipLevel(recipient, other, 3) < 2));
        Flag(
            flags,
            149,
            !new[]
            {
                29,
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    recipient,
                    type,
                    null,
                    2)));
        Flag(
            flags,
            150,
            !Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasStatusSeatFlag(recipient, other)) &&
            !Enumerable.Range(45, 3).Any(
                id => social.HasDailyAcceptedSent(recipient, id)));
        Flag(flags, 151, needsAdvice);
        Flag(flags, 152, needsAdvice);
        Flag(flags, 159, social.HasHistoryEvent(
            seat,
            62,
            null,
            null,
            -1,
            seat,
            recipient));
        for (int gradeKind = 0; gradeKind < 3; gradeKind++)
        {
            bool lower = social.Grade(recipient, gradeKind) < social.Grade(seat, gradeKind);
            Flag(flags, 117 + gradeKind, lower && seat == 24 && (gradeKind != 2 || actor.Club == member.Club));
            Flag(flags, 143 + gradeKind * 2, lower);
        }
        for (int kind = 0; kind < 3; kind++)
        {
            Flag(flags, 172 + kind, social.HasDailyReceived(seat, 5 + kind, recipient));
            Flag(flags, 175 + kind, HistoryClassThree(34 + kind));
            Flag(flags, 178 + kind, social.Grade(seat, kind) <= social.Grade(recipient, kind));
        }
        Flag(flags, 185, actor.Club == member.Club);
        for (int kind = 0; kind < 3; kind++)
        {
            Flag(flags, 187 + kind, HistoryClassThree(kind == 0 ? 32 : 36 + kind));
        }

        int recipientOutfit = schoolDay?.Outfit(recipient) ?? 0;
        Flag(flags, 196, recipientOutfit == 0);
        Flag(flags, 197, recipientOutfit == 1);
        Flag(flags, 198, schoolDay is not null && actor.Gender == member.Gender &&
            schoolDay.Outfit(seat) == recipientOutfit);
        Flag(flags, 199, social.HasHistorySeat(
            seat,
            18,
            2,
            recipient));
        Flag(flags, 261, social.HasHistoryEvent(
            seat,
            23,
            -1,
            2,
            -1,
            recipient) ||
            social.HasHistoryEvent(
                seat,
                25,
                -1,
                2,
                -1,
                recipient));
        if (recipientOfTopic is { } listener)
        {
            Flag(flags, 272, social.HasStatusSeatFlag(recipient, listener));
            Flag(flags, 275, social.HasLover(recipient, listener));
            Flag(flags, 276, Affinity(recipient, listener, social) < 2);
        }
        Flag(flags, 284, seat != recipient && social.HasStatusSeatFlag(seat, recipient));
        Flag(flags, 285, recipient == 24);
        if (action == 23)
        {
            EmitMassageRecipientFlags(
                flags,
                column,
                seat,
                target,
                details,
                social,
                love);
        }

        if (action == 31)
        {
            EmitHomeStudyRecipientFlags(
                flags,
                column,
                seat,
                target,
                details,
                social,
                love,
                lover);
        }

        if (action == 41)
        {
            EmitConfessionRecipientFlags(
                flags,
                column,
                seat,
                target,
                details,
                social,
                love,
                lover);
        }

        bool encounter = CampusSocialState.IsEncounterConversation(action);
        if (encounter)
        {
            EmitEncounterRecipientFlags(
                flags,
                column,
                action,
                seat,
                target,
                details,
                social,
                love,
                lover);
        }

        int refusals = social.RecentRefusals(seat, recipient, action);
        int attemptWeightCount = social.RecentAttempts(seat, recipient, action);
        Flag(flags, 292, refusals > 0);
        Flag(flags, 300, social.HasTrait(seat, 5) &&
            social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 3));
        Flag(flags, 304, period == CampusPeriod.BeforeClass &&
            UniformReady(recipient, period, details) && !HasVisitedClassroom(recipient, target.Room));
        Flag(
            flags,
            307,
            social.History(seat, 71).Any(
                entry =>
            entry.Class < 2 && entry.Value > 2 && entry.Matches(recipient, -1, -1)) ||
            social.History(seat, 25)
                .Concat(social.History(seat, 23))
                .Count(
                    entry =>
                entry.Class < 2 && entry.Value == -1 && entry.Matches(recipient, -1, -1)) > 2);
        Flag(flags, 311, target.Room == 17);
        Flag(flags, 337, social.Virtue(recipient) < 2);
        Flag(flags, 339, actor.Gender != member.Gender && social.HasTrait(recipient, 4));
        Flag(flags, 340, social.HasTrait(recipient, 13));
        Flag(flags, 341, social.HasTrait(recipient, 14) || social.HasTrait(recipient, 29) || social.HasTrait(recipient, 21));
        Flag(flags, 342, social.HasTrait(recipient, 23));
        Flag(
            flags,
            345,
            details.Roster.Keys.Any(
                other => social.HasOpinionFlag(other, recipient, 0x3e)));
        Flag(flags, 349, social.HasHistorySeat(
            seat,
            80,
            1,
            recipient));
        Flag(flags, 350, social.HasHistorySeat(
            recipient,
            69,
            1,
            seat));
        Flag(flags, 351, refusals >= 2);
        Flag(flags, 352, actor.Gender == member.Gender && social.HasTrait(recipient, 6));
        Flag(flags, 353, attemptWeightCount > 0);
        Flag(flags, 354, attemptWeightCount >= 2);

        return;

        bool HistoryClassThree(int type)
        {
            return social.History(seat, type)
            .Any(
                entry => entry.Class == 3 && entry.Seats.Contains((byte)recipient));
        }

        int StrongLoveCount(int owner)
        {
            return details.Roster.Keys.Count(
                other => other != owner &&
            social.RelationshipLevel(owner, other, 0) == 0);
        }
    }

    private void EmitMassageRecipientFlags(
        SortedSet<int> flags,
        int column,
        int seat,
        NpcCandidate target,
        ClassData details,
        CampusSocialState social,
        int love)
    {
        // 57E960 biases the selection toward recent massage partners and people in their activity room.
        int recipient = target.Seat;
        if (social.HasTrait(seat, 26) && love < 2)
        {
            var (highest, previous) = LoveRanks(
                seat,
                recipient,
                details,
                social);
            Flag(flags, 92, highest);
            Flag(flags, 93, previous);
        }
        Flag(flags, 181, social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            recipient));
        Flag(
            flags,
            182,
            social.History(seat, 57).Any(
                entry =>
            entry.Class == 3 && entry.Value > 1 && entry.Matches(seat)));
        Flag(flags, 186, IsOwnChangingRoom(target.Room, details.Roster[recipient].Gender) ||
            target.Room == CampusSchedule.ClubRoom(recipient, details));
        Flag(
            flags,
            218,
            social.History(seat, 12).Any(
                entry =>
            entry.Class < 3 && entry.Seats.Length >= 2 &&
            (entry.Seats[0] == recipient && social.RelationshipLevel(seat, entry.Seats[1], 0) == 0 ||
             entry.Seats[1] == recipient && social.RelationshipLevel(seat, entry.Seats[0], 0) == 0)));

        return;
    }

    private static bool IsOwnChangingRoom(int room, int gender)
    {
        return room == 4 + gender || room == 6 + gender;
    }

    private static (bool Highest, bool Previous) LoveRanks(
        int seat,
        int recipient,
        ClassData details,
        CampusSocialState social)
    {
        int maximum = -1;
        int previous = -1;
        foreach (int other in details.Roster.Keys.Where(
            other => other != seat).Order())
        {
            int count = social.RelationshipCount(seat, other, 0);
            if (count <= maximum)
            {
                continue;
            }

            previous = maximum;
            maximum = count;
        }
        int current = social.RelationshipCount(seat, recipient, 0);

        return (current == maximum, current == previous);
    }

    private void EmitHomeStudyRecipientFlags(
        SortedSet<int> flags,
        int column,
        int seat,
        NpcCandidate target,
        ClassData details,
        CampusSocialState social,
        int love,
        bool lover)
    {
        int recipient = target.Seat;
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(seat, sameGender, social);
        int virtue = social.Virtue(seat);
        bool singleMinded = social.HasTrait(seat, 25);
        var history = social.HomeStudyTargetState(seat, recipient);
        var others = details.Roster.Keys.Where(
            other => other != seat)
            .Order()
            .ToArray();
        var (highestLove, previousLove) = LoveRanks(
            seat,
            recipient,
            details,
            social);
        bool negativeDominates = false;
        if (virtue <= 1)
        {
            int[] counts = Enumerable.Range(0, 4)
                .Select(
                    axis => social.RelationshipCount(seat, recipient, axis))
                .ToArray();
            int maximum = counts.Max();
            negativeDominates = counts.Any(
                count => count > 0 && count < maximum) &&
                (counts[3] == maximum || virtue == 1 && counts[2] == maximum);
        }

        // These 57E960 predicates all set zero-weight gates in the shipped column for action 31.
        Flag(flags, 29, orientation < 0);
        Flag(flags, 34, orientation < 0 && OrientationPair(recipient, sameGender, social) < 0);
        var agreement = social.EncounterTargetState(seat, recipient);
        Flag(flags, 35, agreement.AgreementTo == 0);
        Flag(flags, 36, agreement.AgreementTo is > 0);
        Flag(flags, 37, agreement.AgreementFrom is not null);
        Flag(flags, 38, social.HasHistorySeat(
            seat,
            49,
            2,
            recipient));
        Flag(flags, 39 + virtue, virtue <= 1 && negativeDominates);
        Flag(flags, 41, virtue == 2 && love > 1);
        Flag(flags, 42, virtue == 3 && love != 0);
        Flag(flags, 43, virtue == 3 && !lover && love != 0);
        Flag(flags, 44, virtue == 4 && (love != 0 || !highestLove));
        Flag(flags, 45, virtue == 4 && (!lover || love != 0 || !highestLove));
        bool rivalLover = social.HasOtherLover(recipient, seat);
        Flag(
            flags,
            286,
            singleMinded && !lover && others.Any(
                other => social.HasLover(seat, other)));
        Flag(flags, 287, singleMinded && (love >= 2 || !highestLove));
        Flag(flags, 291, virtue > 2 && rivalLover);
        Flag(flags, 299, social.HasTrait(seat, 5) && love != 0);

        if (social.HasTrait(seat, 26) && love < 2)
        {
            Flag(flags, 92, highestLove);
            Flag(flags, 93, previousLove);
        }
        Flag(
            flags,
            194,
            social.History(seat, 42).Any(
                entry =>
            entry.Class == 3 && entry.Seats.Contains((byte)recipient)));
        if (virtue is >= 2 and <= 4 && history.DaysLovers < (virtue == 4 ? 5 : virtue - 1) && history.PairCount == 0)
        {
            Flag(flags, 219 + virtue, true);
        }

        Flag(flags, 224, history.Compatibility is >= 400 and < 700);
        Flag(flags, 225, history.Compatibility >= 700);
        Flag(flags, 290, virtue == 2 && rivalLover);
        Flag(flags, 312, social.StoredConversation(
            seat,
            recipient,
            31,
            sent: true).Refusals > 0);
        Flag(flags, 319, orientation == 0);

        return;
    }

    // 55E4C0 and 4EC590 mark the teacher, Sunday, and matching outfits ready.
    private bool UniformReady(int seat, CampusPeriod period, ClassData details)
    {
        return schoolDay?.Ready(seat) ?? (
        seat == 24 || details.Weekday == DayOfWeek.Sunday || period == CampusPeriod.Evening ||
        period == CampusPeriod.BeforeClass && (details.Weekday != DayOfWeek.Saturday || details.CycleDay != 42));
    }
}
