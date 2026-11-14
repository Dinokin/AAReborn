internal sealed partial class NpcPlanner
{
    private const int PlannerPredicateMaximumOrdinal = 4;
    private const int PlannerPredicateTraitCount = 39;
    private const int PlannerPredicateAbilityCount = 3;
    private const int PlannerPredicateAdviceCount = 5;
    private const int PlannerPredicateMinimumGroupPeers = 3;
    private const int PlannerPredicateHighGrade = 6;
    private const int PlannerPredicateLowGrade = 3;
    private const int PlannerPredicateWeekLength = 7;
    private const int PlannerPredicateMaximumOutfit = 3;
    private const int PlannerPredicateRepeatCount = 2;
    private const int PlannerPredicateCampusClubLimit = 5;
    private const int PlannerPredicateHomeStudyReceivedAction = 32;
    private const int PlannerPredicateUniformExceptionDay = 42;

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
        int computedValue = social.Virtue(seat);
        int virtue = Math.Clamp(computedValue, 0, PlannerPredicateMaximumOrdinal);
        var flags = new SortedSet<int>
        {
            0,
            1 + sociability,
            6 + mood,
            15 + virtue
        };
        for (int trait = 0; trait < PlannerPredicateTraitCount; trait++)
        {
            if (social.HasTrait(seat, trait))
            {
                global::System.Collections.Generic.SortedSet<int> receiverFlags = flags;
                int computedItem = 21 + trait;
                receiverFlags.Add(computedItem);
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

        bool row60Applies = social.HasNpcRoomReservation(seat, room);

        Flag(flags, 60, row60Applies);
        if (room == (int)CampusRoom.Station && details.Weekday == DayOfWeek.Sunday &&
            period is >= CampusPeriod.BeforeClass and <= CampusPeriod.BeforeClubs &&
            related.Any(
                other => social.HasDatePromise(seat, other)))
        {
            flags.Add(61);
        }

        for (int kind = 0; kind < PlannerPredicateAdviceCount; kind++)
        {
            int coefficientRow = 66 + kind;
            global::CampusSocialState receiverSocial = social;
            int computedOwner = seat;
            int computedAction = (int)CampusAction.EncourageStudy + kind;
            bool coefficientApplies = receiverSocial.HasDailyAcceptedReceived(computedOwner, computedAction);

            Flag(flags, coefficientRow, coefficientApplies);
        }

        if (seat == ClassSaves.TeacherSeat)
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
        bool ate = social.HasGroupCompletion(seat, (int)CampusAction.GroupHaveLunch);
        bool rested = social.HasGroupCompletion(seat, (int)CampusAction.GroupTakeRest);
        bool row5Applies = period != CampusPeriod.BeforeClass;

        Flag(flags, 5, row5Applies);
        bool row6Applies = subjects.Count(
            target => target.Seat != seat && target.Room == room) < PlannerPredicateMinimumGroupPeers;

        Flag(flags, 6, row6Applies);
        bool row8Applies = seat == ClassSaves.TeacherSeat;

        Flag(flags, 8, row8Applies);
        bool row9Applies = roster.All(
            other => details.Roster[other].Club != member.Club);

        Flag(flags, 9, row9Applies);
        bool row10Applies = period != CampusPeriod.Lunch;

        Flag(flags, 10, row10Applies);
        bool row11Applies = period != CampusPeriod.BeforeClubs;

        Flag(flags, 11, row11Applies);
        bool row13Applies = !ready;

        Flag(flags, 13, row13Applies);
        bool row19Applies = details.Weekday == DayOfWeek.Sunday;

        Flag(flags, 19, row19Applies);
        bool row47Applies = social.HasTrait(seat, 5);

        Flag(flags, 47, row47Applies);
        bool row49Applies = social.HasTrait(seat, 7);

        Flag(flags, 49, row49Applies);
        bool row50Applies = social.HasTrait(seat, 8);

        Flag(flags, 50, row50Applies);
        bool row51Applies = social.HasTrait(seat, 9);

        Flag(flags, 51, row51Applies);
        bool row52Applies = social.HasTrait(seat, 10);

        Flag(flags, 52, row52Applies);
        bool row54Applies = social.HasTrait(seat, 12);

        Flag(flags, 54, row54Applies);
        bool row55Applies = social.HasTrait(seat, 13);

        Flag(flags, 55, row55Applies);
        bool row57Applies = social.HasTrait(seat, 14);

        Flag(flags, 57, row57Applies);
        bool row58Applies = social.HasTrait(seat, 15);

        Flag(flags, 58, row58Applies);
        bool row62Applies = social.HasTrait(seat, 19);

        Flag(flags, 62, row62Applies);
        bool row63Applies = social.HasTrait(seat, 20);

        Flag(flags, 63, row63Applies);
        bool row65Applies = social.HasTrait(seat, 21);

        Flag(flags, 65, row65Applies);
        bool row66Applies = social.HasTrait(seat, 22);

        Flag(flags, 66, row66Applies);
        bool row67Applies = social.HasTrait(seat, 23);

        Flag(flags, 67, row67Applies);
        bool row68Applies = !social.HasTrait(seat, 23) && ate;

        Flag(flags, 68, row68Applies);
        bool row69Applies = !social.HasTrait(seat, 23) && rested;

        Flag(flags, 69, row69Applies);
        bool row71Applies = social.HasTrait(seat, 24);

        Flag(flags, 71, row71Applies);
        bool row76Applies = social.HasTrait(seat, 27) && roster.Any(
            other =>
            social.Grade(other, 0) > social.Grade(seat, 0) && social.Grade(other, 1) > social.Grade(seat, 1));

        Flag(flags, 76, row76Applies);
        if (social.HasTrait(seat, 28))
        {
            var loves = roster.Where(
                other => social.RelationshipLevel(seat, other, 0) == 0).ToArray();
            var hates = roster.Where(
                other => social.RelationshipLevel(seat, other, 3) < 2).ToArray();
            bool row78Applies = loves.Length > 0;

            Flag(flags, 78, row78Applies);
            bool row79Applies = loves.Any(
                other => roster.Any(
                    third =>
                third != other && social.RelationshipLevel(other, third, 0) < 2));

            Flag(flags, 79, row79Applies);
            bool row80Applies = loves.Any(
                other => roster.Any(
                    third =>
                third != other && social.RelationshipLevel(third, other, 0) < 2));

            Flag(flags, 80, row80Applies);
            bool row81Applies = hates.Length > 0;

            Flag(flags, 81, row81Applies);
            bool row82Applies = hates.Any(
                other => roster.Any(
                    third =>
                third != other && social.RelationshipLevel(other, third, 0) == 0));

            Flag(flags, 82, row82Applies);
        }
        bool row83Applies = social.HasTrait(seat, 29);

        Flag(flags, 83, row83Applies);
        bool row88Applies = social.HasTrait(seat, 32);

        Flag(flags, 88, row88Applies);
        // 57B1E0 emits the actor's Rainbow flag at row96, independently of recipient row115.
        bool row96Applies = social.HasTrait(seat, 38);

        Flag(flags, 96, row96Applies);
        for (int positive = 0; positive < 2; positive++)
        {
            int favoredMood = positive == 0 ? 4 : 3;
            int firstRow = positive == 0 ? 97 : 99;
            bool coefficientApplies2 = subjects.Any(
                target => target.Seat != seat && Mood(target.Seat, social) == favoredMood && Affinity(seat, target.Seat, social) == 0);

            Flag(flags, firstRow, coefficientApplies2);
            int coefficientRow2 = firstRow + 1;
            bool coefficientApplies3 = subjects.Any(
                target => target.Seat != seat && Mood(target.Seat, social) == favoredMood && Affinity(seat, target.Seat, social) < 2);

            Flag(flags, coefficientRow2, coefficientApplies3);
        }
        for (int kind = 0; kind < PlannerPredicateAbilityCount; kind++)
        {
            int grade = social.Grade(seat, kind);
            int coefficientRow3 = 106 + kind * 2;
            bool coefficientApplies4 = grade >= PlannerPredicateHighGrade;

            Flag(flags, coefficientRow3, coefficientApplies4);
            int coefficientRow4 = 107 + kind * 2;
            bool coefficientApplies5 = grade < PlannerPredicateLowGrade;

            Flag(flags, coefficientRow4, coefficientApplies5);
        }
        bool row112Applies = social.HasHistoryEvent(
            seat,
            13,
            null,
            2);

        Flag(flags, 112, row112Applies);
        bool row113Applies = social.HasHistoryEvent(
            seat,
            15,
            null,
            2);

        Flag(flags, 113, row113Applies);
        bool row114Applies = social.HasHistoryEvent(
            seat,
            16,
            null,
            2);

        Flag(flags, 114, row114Applies);
        bool row115Applies = social.HasHistoryEvent(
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
                    2);

        Flag(flags, 115, row115Applies);
        bool row116Applies = social.HasHistoryEvent(
            seat,
            7,
            null,
            2);

        Flag(flags, 116, row116Applies);
        bool row118Applies = social.HasHistoryEvent(
            seat,
            59,
            1,
            null,
            -1,
            seat);

        Flag(flags, 118, row118Applies);
        bool row119Applies = social.HasHistoryEvent(
            seat,
            59,
            1,
            null,
            seat);

        Flag(flags, 119, row119Applies);
        bool row120Applies = social.HasHistoryEvent(
            seat,
            60,
            1,
            null,
            -1,
            seat);

        Flag(flags, 120, row120Applies);
        bool row121Applies = social.HasHistoryEvent(
            seat,
            60,
            1,
            null,
            seat);

        Flag(flags, 121, row121Applies);
        bool row122Applies = social.HasHistoryEvent(
            seat,
            62,
            1,
            null,
            -1,
            seat);

        Flag(flags, 122, row122Applies);
        bool row123Applies = social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            seat);

        Flag(flags, 123, row123Applies);
        bool row124Applies = social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            -1,
            seat);

        Flag(flags, 124, row124Applies);
        bool row125Applies = social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat);

        Flag(flags, 125, row125Applies);
        int zeroBasedDay = details.CycleDay - 1;
        int week = Math.Max(zeroBasedDay, 0) / PlannerPredicateWeekLength;
        if (week is 1 or 3 or 5)
        {
            int coefficientRow13 = 126 + (week - 1) / 2;

            Flag(flags, coefficientRow13, true);
        }

        for (int kind = 0; kind < PlannerPredicateAbilityCount; kind++)
        {
            int coefficientRow5 = 135 + kind;
            global::CampusSocialState receiverSocial2 = social;
            int computedOwner2 = seat;
            int computedAction2 = (int)CampusAction.EncourageStudy + kind;
            bool coefficientApplies6 = receiverSocial2.HasDailyReceived(computedOwner2, computedAction2, acceptedOnly: true);

            Flag(flags, coefficientRow5, coefficientApplies6);
        }
        // 57B1E0 emits four distinct outfit flags (modes 0..3).
        int outfit = schoolDay?.Outfit(seat) ?? 0;
        int coefficientRow14 = 138 + Math.Clamp(outfit, 0, PlannerPredicateMaximumOutfit);

        Flag(flags, coefficientRow14, true);
        bool row143Applies = period == CampusPeriod.Evening &&
            social.History(seat, 33).Any(
                entry => entry.Class == OrdinaryHistoryDayClass);

        Flag(flags, 143, row143Applies);
        bool row144Applies = details.Weekday != DayOfWeek.Sunday &&
            period == CampusPeriod.BeforeClass && social.HasHistoryEvent(
                seat,
                32,
                null,
                2);

        Flag(flags, 144, row144Applies);
        bool row145Applies = details.Weekday != DayOfWeek.Sunday &&
            period == CampusPeriod.BeforeClass && social.History(seat, 33).Any(
                entry => entry.Class == OrdinaryHistoryDayClass);

        Flag(flags, 145, row145Applies);
        bool row150Applies = social.Virtue(seat) == 0;

        Flag(flags, 150, row150Applies);
        bool row151Applies = social.Virtue(seat) == 1;

        Flag(flags, 151, row151Applies);
        bool row157Applies = social.History(seat, 30).Any(
            entry =>
            entry.Value == 1 && entry.Seats.Length > 0 && (social.RelationshipLevel(seat, entry.Seats[0], 0) == 2 ||
                social.RelationshipLevel(seat, entry.Seats[0], 1) == 2));

        Flag(flags, 157, row157Applies);
        int? clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member);
        bool row172Applies = room == (int)CampusRoom.MaleLockerRoom + member.Gender || room == clubRoom;

        Flag(flags, 172, row172Applies);
        bool row190Applies = social.HasHistoryEvent(
            seat,
            7,
            null,
            1);

        Flag(flags, 190, row190Applies);
        bool row193Applies = social.HasHistoryEvent(
            seat,
            56,
            null,
            1);

        Flag(flags, 193, row193Applies);
        bool row206Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 3) < 2);

        Flag(flags, 206, row206Applies);
        bool row207Applies = roster.All(
            other => Affinity(seat, other, social) >= 2);

        Flag(flags, 207, row207Applies);
        bool row234Applies = period == CampusPeriod.BeforeClass && visited;

        Flag(flags, 234, row234Applies);
        bool row242Applies = period == CampusPeriod.BeforeClass && ready && !visited;

        Flag(flags, 242, row242Applies);
        bool row243Applies = period == CampusPeriod.Lunch && !ready && !ate && room == (int)CampusRoom.Classroom;

        Flag(flags, 243, row243Applies);
        bool row244Applies = period == CampusPeriod.BeforeClubs && ready && !rested;

        Flag(flags, 244, row244Applies);
        bool row245Applies = period == CampusPeriod.BeforeClubs && !ready && !rested;

        Flag(flags, 245, row245Applies);
        bool row247Applies = period == CampusPeriod.BeforeClubs && !ready && room is (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.Gymnasium;

        Flag(flags, 247, row247Applies);
        bool row248Applies = period == CampusPeriod.Evening && !ready && room == clubRoom &&
            (uint)member.Club < details.Clubs.Count && details.Clubs[member.Club].Category < PlannerPredicateCampusClubLimit;

        Flag(flags, 248, row248Applies);
        EmitFamilyActionFlags();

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
        bool row256Applies = mood == 4;

        Flag(flags, 256, row256Applies);

        return;

        void EmitFamilyActionFlags()
        {
            switch (action)
            {
                case (int)CampusAction.Massage:
                    EmitMassageActionPredicates();

                    return;
                case (int)CampusAction.StudyAtHome:
                    EmitHomeStudyActionPredicates();

                    return;
                case (int)CampusAction.Confess:
                    EmitConfessionActionFlags(
                        flags,
                        column,
                        seat,
                        roster,
                        social);

                    return;
                default:
                    return;
            }
        }

        void EmitMassageActionPredicates()
        {
            bool row129Applies = social.HasHistoryEvent(
                seat,
                57,
                null,
                2,
                -1,
                seat);

            Flag(flags, 129, row129Applies);
            bool row131Applies = IsOwnChangingRoom(room, member.Gender);

            Flag(flags, 131, row131Applies);
        }

        void EmitHomeStudyActionPredicates()
        {
            bool row134Applies = roster.Any(
                other =>
                social.StoredConversation(
                    seat,
                    other,
                    (int)CampusAction.StudyAtHome,
                    sent: true).Acceptances > 0 ||
                social.StoredConversation(
                    seat,
                    other,
                    PlannerPredicateHomeStudyReceivedAction,
                    sent: false).Acceptances > 0);

            Flag(flags, 134, row134Applies);
            int virtue = social.Virtue(seat);
            if (virtue is >= 2 and <= 4)
            {
                int coefficientRow15 = 150 + virtue;

                Flag(flags, coefficientRow15, true);
            }

            bool lovesAnyone = roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0);
            Flag(flags, 204, lovesAnyone);
            bool row205Applies = roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 1);

            Flag(flags, 205, row205Applies);
            bool row237Applies = social.HasTrait(seat, 5) && !lovesAnyone;

            Flag(flags, 237, row237Applies);
            bool row246Applies = period == CampusPeriod.Evening && ready;

            Flag(flags, 246, row246Applies);
        }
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
        bool row13Applies2 = social.HasOpinionFlag(seat, recipient, 6);

        Flag(flags, 13, row13Applies2);
        for (int row = 15; row <= 18; row++)
        {
            global::CampusSocialState receiverSocial3 = social;
            int computedOwnerSeat = seat;
            int computedOtherSeat = recipient;
            int computedNativeByteOffset = 0x3a + row - 15;
            bool coefficientApplies7 = receiverSocial3.HasOpinionFlag(computedOwnerSeat, computedOtherSeat, computedNativeByteOffset);

            Flag(flags, row, coefficientApplies7);
        }

        bool row19Applies2 = love != 0 && social.History(seat, 66)
            .Any(
                entry => entry.Value > 0 && entry.Matches(recipient, seat, -1));

        Flag(flags, 19, row19Applies2);
        bool row20Applies = social.HasHistoryEvent(
            seat,
            65,
            1,
            2,
            -1,
            seat,
            recipient);

        Flag(flags, 20, row20Applies);
        bool row21Applies = recipientMood != 4;

        Flag(flags, 21, row21Applies);
        bool row22Applies = recipientMood != 3;

        Flag(flags, 22, row22Applies);
        bool row23Applies = actor.Club != member.Club;

        Flag(flags, 23, row23Applies);
        bool row25Applies = target.Room == (int)CampusRoom.Classroom;

        Flag(flags, 25, row25Applies);
        bool row26Applies = social.HasHistorySeat(
            seat,
            37,
            2,
            recipient);

        Flag(flags, 26, row26Applies);
        bool row27Applies = social.HasHistorySeat(
            seat,
            38,
            2,
            recipient);

        Flag(flags, 27, row27Applies);
        bool row31Applies = social.HasHistorySeat(
            seat,
            20,
            2,
            recipient);

        Flag(flags, 31, row31Applies);
        bool lover = social.HasLover(seat, recipient);
        int coefficientRow16 = lover ? 32 : 33;

        Flag(flags, coefficientRow16, true);
        bool row51Applies2 = social.History(seat, 71)
            .Any(
                entry => entry.Class < 2 && entry.Value > 3 && entry.Matches(recipient, -1, -1));

        Flag(flags, 51, row51Applies2);

        var others = details.Roster.Keys.Where(
            other => other != seat && other != recipient);
        bool row54Applies2 = social.HasTrait(seat, 0) && social.HasHistoryEvent(
            seat,
            70,
            null,
            2,
            recipient);

        Flag(flags, 54, row54Applies2);
        int coefficientRow6 = 57 + member.Gender;
        int oppositeGenderTrait = 2 + member.Gender;
        bool coefficientApplies8 = social.HasTrait(seat, oppositeGenderTrait) && love != 0 && like != 0;

        Flag(flags, coefficientRow6, coefficientApplies8);
        bool row59Applies = social.HasTrait(seat, 4) && social.RelationshipLevel(recipient, seat, 0) < 2;

        Flag(flags, 59, row59Applies);
        bool row60Applies2 = social.HasTrait(seat, 4) &&
            social.RelationshipLevel(recipient, seat, 0) == 0 && others.Any(
                other => social.HasLover(recipient, other));

        Flag(flags, 60, row60Applies2);
        bool row67Applies2 = social.HasTrait(seat, 8) && like == 0 && social.RelationshipLevel(recipient, seat, 1) == 0;

        Flag(flags, 67, row67Applies2);
        bool row68Applies2 = social.HasTrait(seat, 8) && love == 0 && social.RelationshipLevel(recipient, seat, 0) == 0;

        Flag(flags, 68, row68Applies2);
        bool row69Applies2 = social.HasTrait(seat, 9) && mood == 0;

        Flag(flags, 69, row69Applies2);
        bool row70Applies = social.HasTrait(seat, 10) && social.Sociability(recipient) > 2;

        Flag(flags, 70, row70Applies);
        bool row71Applies2 = social.HasTrait(seat, 11) && others.Any(
            other =>
            social.RelationshipLevel(seat, other, 0) == 0 && social.RelationshipLevel(other, recipient, 0) < 2);

        Flag(flags, 71, row71Applies2);
        bool row72Applies = social.HasTrait(seat, 26) && Affinity(recipient, seat, social) > 1;

        Flag(flags, 72, row72Applies);
        bool row73Applies = social.HasTrait(seat, 13) && recipientMood == 6 &&
            RecipientOrientation() >= 0;

        Flag(flags, 73, row73Applies);
        bool row74Applies = social.HasTrait(seat, 14) && !social.History(recipient, 45).Any();

        Flag(flags, 74, row74Applies);
        bool row75Applies = social.HasTrait(seat, 15) && recipientMood is 7 or 8;

        Flag(flags, 75, row75Applies);
        bool row77Applies = social.HasTrait(seat, 11) && others.Any(
            other =>
            social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(other, recipient, 1) < 2);

        Flag(flags, 77, row77Applies);
        bool row79Applies2 = social.HasTrait(seat, 19);

        Flag(flags, 79, row79Applies2);
        if (social.HasTrait(seat, 20))
        {
            bool row81Applies2 = others.Any(
                other =>
                social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(recipient, other, 1) > 1);

            Flag(flags, 81, row81Applies2);
            bool row82Applies2 = others.Any(
                other =>
                social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(other, recipient, 0) == 0);

            Flag(flags, 82, row82Applies2);
        }
        bool row83Applies2 = Enumerable.Range((int)CampusAction.EncourageStudy, PlannerPredicateAdviceCount).Any(
            id => social.HasDailyReceived(recipient, id));

        Flag(flags, 83, row83Applies2);
        bool row84Applies = social.HasTrait(seat, 21) && others.Any(
            other =>
            social.RelationshipLevel(recipient, other, 3) < 2 && social.RelationshipLevel(other, recipient, 3) < 2);

        Flag(flags, 84, row84Applies);
        bool row86Applies = social.HasTrait(seat, 23) &&
            period == CampusPeriod.Lunch && !social.HasGroupCompletion(recipient, (int)CampusAction.GroupHaveLunch);

        Flag(flags, 86, row86Applies);
        bool row87Applies = social.HasTrait(seat, 23) &&
            !social.HasGroupCompletion(recipient, (int)CampusAction.GroupTakeRest);

        Flag(flags, 87, row87Applies);
        bool row89Applies = social.HasTrait(seat, 24) && !details.Roster.Keys.Any(
            other => social.HasLover(recipient, other));

        Flag(flags, 89, row89Applies);
        bool row90Applies = social.HasTrait(seat, 24) && love < 2 && social.HasOtherLover(recipient, seat);

        Flag(flags, 90, row90Applies);
        bool row91Applies = social.HasTrait(seat, 25) && lover;

        Flag(flags, 91, row91Applies);
        if (social.HasTrait(seat, 28))
        {
            bool row98Applies = social.HasTrait(recipient, 31);

            Flag(flags, 98, row98Applies);
            bool row99Applies = love == 0;

            Flag(flags, 99, row99Applies);
            bool row100Applies = love == 0 && others.Any(
                other =>
                social.RelationshipLevel(other, recipient, 0) < 2);

            Flag(flags, 100, row100Applies);
            bool row101Applies = love == 0 && others.Any(
                other =>
                social.RelationshipLevel(recipient, other, 0) == 0);

            Flag(flags, 101, row101Applies);
            bool row102Applies = hate < 2;

            Flag(flags, 102, row102Applies);
            bool row103Applies = hate < 2 && others.Any(
                other =>
                social.RelationshipLevel(other, recipient, 0) == 0);

            Flag(flags, 103, row103Applies);
            if (actor.Gender == 1 && member.Gender == 1 &&
                OrientationPair(seat, true, social) >= 0)
            {
                int partnerCount = StrongLoveCount(recipient);
                bool row104Applies = details.Roster.Keys.All(
                    other => StrongLoveCount(other) <= partnerCount);

                Flag(flags, 104, row104Applies);
            }
        }
        bool row105Applies = social.HasTrait(seat, 29) &&
            social.Grade(seat, 0) < social.Grade(recipient, 0) && social.Grade(seat, 1) < social.Grade(recipient, 1);

        Flag(flags, 105, row105Applies);
        bool row106Applies = social.HasTrait(seat, 28) && actor.Club == member.Club &&
            social.Grade(seat, 2) < social.Grade(recipient, 2);

        Flag(flags, 106, row106Applies);
        bool row109Applies = social.HasTrait(seat, 31) && social.HasTrait(recipient, 28);

        Flag(flags, 109, row109Applies);
        bool row115Applies2 = social.HasTrait(recipient, 38);

        Flag(flags, 115, row115Applies2);
        int playerSeat = details.PlayerSeat;
        if (Factor(_targetFactors, 116, column) != 1 && actor.Gender == 0 &&
            details.Roster.TryGetValue(playerSeat, out var player) && player.Gender == 0 &&
            RecipientOrientation() >= 0 &&
            (social.HasTrait(seat, 4) || social.HasTrait(seat, 27) || social.HasTrait(seat, 28)))
        {
            var mostNoted = social.History(playerSeat, 1)
                .Where(
                    entry => entry.Value > 2 && entry.Seats.Length > 0)
                .MaxBy(
                    entry => entry.Value);
            bool row116Applies2 = mostNoted?.Seats[0] == recipient;

            Flag(flags, 116, row116Applies2);
        }
        bool row121Applies2 = action == (int)CampusAction.Reprimand && seat == ClassSaves.TeacherSeat &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => other != seat && social.HasStatusSeatFlag(recipient, other));

        Flag(flags, 121, row121Applies2);
        bool row122Applies2 = action == (int)CampusAction.EncourageFriendliness && seat == ClassSaves.TeacherSeat &&
            (social.HasDailyAcceptedSent(recipient, (int)CampusAction.Fight) || social.HasDailyAcceptedReceived(recipient, (int)CampusAction.Fight));

        Flag(flags, 122, row122Applies2);
        bool row124Applies2 = actor.Club == member.Club;

        Flag(flags, 124, row124Applies2);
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
        bool row148Applies = details.Roster.Keys.Any(
            other => social.RelationshipLevel(recipient, other, 3) < 2);

        Flag(flags, 148, row148Applies);
        bool row149Applies = !new[]
            {
                29,
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    recipient,
                    type,
                    null,
                    2));

        Flag(flags, 149, row149Applies);
        bool row150Applies2 = !Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.HasStatusSeatFlag(recipient, other)) &&
            !Enumerable.Range((int)CampusAction.Hug, PlannerPredicateAbilityCount).Any(
                id => social.HasDailyAcceptedSent(recipient, id));

        Flag(flags, 150, row150Applies2);
        Flag(flags, 151, needsAdvice);
        Flag(flags, 152, needsAdvice);
        bool row159Applies = social.HasHistoryEvent(
            seat,
            62,
            null,
            null,
            -1,
            seat,
            recipient);

        Flag(flags, 159, row159Applies);
        for (int gradeKind = 0; gradeKind < PlannerPredicateAbilityCount; gradeKind++)
        {
            bool lower = social.Grade(recipient, gradeKind) < social.Grade(seat, gradeKind);
            int coefficientRow7 = 117 + gradeKind;
            bool coefficientApplies9 = lower && seat == ClassSaves.TeacherSeat && (gradeKind != 2 || actor.Club == member.Club);

            Flag(flags, coefficientRow7, coefficientApplies9);
            int coefficientRow17 = 143 + gradeKind * 2;

            Flag(flags, coefficientRow17, lower);
        }
        for (int kind = 0; kind < PlannerPredicateAbilityCount; kind++)
        {
            int coefficientRow8 = 172 + kind;
            global::CampusSocialState receiverSocial4 = social;
            int computedOwner3 = seat;
            int computedAction3 = (int)CampusAction.EncourageStudy + kind;
            bool coefficientApplies10 = receiverSocial4.HasDailyReceived(computedOwner3, computedAction3, recipient);

            Flag(flags, coefficientRow8, coefficientApplies10);
            int coefficientRow9 = 175 + kind;
            int computedType = 34 + kind;
            bool coefficientApplies11 = HistoryClassThree(computedType);

            Flag(flags, coefficientRow9, coefficientApplies11);
            int coefficientRow10 = 178 + kind;
            bool coefficientApplies12 = social.Grade(seat, kind) <= social.Grade(recipient, kind);

            Flag(flags, coefficientRow10, coefficientApplies12);
        }
        bool row185Applies = actor.Club == member.Club;

        Flag(flags, 185, row185Applies);
        for (int kind = 0; kind < PlannerPredicateAbilityCount; kind++)
        {
            int coefficientRow11 = 187 + kind;
            int computedType2 = kind == 0 ? 32 : 36 + kind;
            bool coefficientApplies13 = HistoryClassThree(computedType2);

            Flag(flags, coefficientRow11, coefficientApplies13);
        }

        int recipientOutfit = schoolDay?.Outfit(recipient) ?? 0;
        bool row196Applies = recipientOutfit == 0;

        Flag(flags, 196, row196Applies);
        bool row197Applies = recipientOutfit == 1;

        Flag(flags, 197, row197Applies);
        bool row198Applies = schoolDay is not null && actor.Gender == member.Gender &&
            schoolDay.Outfit(seat) == recipientOutfit;

        Flag(flags, 198, row198Applies);
        bool row199Applies = social.HasHistorySeat(
            seat,
            18,
            2,
            recipient);

        Flag(flags, 199, row199Applies);
        bool row261Applies = social.HasHistoryEvent(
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
                recipient);

        Flag(flags, 261, row261Applies);
        if (recipientOfTopic is { } listener)
        {
            bool row272Applies = social.HasStatusSeatFlag(recipient, listener);

            Flag(flags, 272, row272Applies);
            bool row275Applies = social.HasLover(recipient, listener);

            Flag(flags, 275, row275Applies);
            bool row276Applies = Affinity(recipient, listener, social) < 2;

            Flag(flags, 276, row276Applies);
        }
        bool row284Applies = seat != recipient && social.HasStatusSeatFlag(seat, recipient);

        Flag(flags, 284, row284Applies);
        bool row285Applies = recipient == ClassSaves.TeacherSeat;

        Flag(flags, 285, row285Applies);
        EmitFamilyRecipientFlags();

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
        bool row292Applies = refusals > 0;

        Flag(flags, 292, row292Applies);
        bool row300Applies = social.HasTrait(seat, 5) &&
            social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 3);

        Flag(flags, 300, row300Applies);
        bool row304Applies = period == CampusPeriod.BeforeClass &&
            UniformReady(recipient, period, details) && !HasVisitedClassroom(recipient, target.Room);

        Flag(flags, 304, row304Applies);
        bool row307Applies = social.History(seat, 71).Any(
            entry =>
            entry.Class < 2 && entry.Value > 2 && entry.Matches(recipient, -1, -1)) ||
            HadRepeatedAssaults();

        Flag(flags, 307, row307Applies);
        bool row311Applies = target.Room == (int)CampusRoom.Infirmary;

        Flag(flags, 311, row311Applies);
        bool row337Applies = social.Virtue(recipient) < 2;

        Flag(flags, 337, row337Applies);
        bool row339Applies = actor.Gender != member.Gender && social.HasTrait(recipient, 4);

        Flag(flags, 339, row339Applies);
        bool row340Applies = social.HasTrait(recipient, 13);

        Flag(flags, 340, row340Applies);
        bool row341Applies = social.HasTrait(recipient, 14) || social.HasTrait(recipient, 29) || social.HasTrait(recipient, 21);

        Flag(flags, 341, row341Applies);
        bool row342Applies = social.HasTrait(recipient, 23);

        Flag(flags, 342, row342Applies);
        bool row345Applies = details.Roster.Keys.Any(
            other => social.HasOpinionFlag(other, recipient, 0x3e));

        Flag(flags, 345, row345Applies);
        bool row349Applies = social.HasHistorySeat(
            seat,
            80,
            1,
            recipient);

        Flag(flags, 349, row349Applies);
        bool row350Applies = social.HasHistorySeat(
            recipient,
            69,
            1,
            seat);

        Flag(flags, 350, row350Applies);
        bool row351Applies = refusals >= PlannerPredicateRepeatCount;

        Flag(flags, 351, row351Applies);
        bool row352Applies = actor.Gender == member.Gender && social.HasTrait(recipient, 6);

        Flag(flags, 352, row352Applies);
        bool row353Applies = attemptWeightCount > 0;

        Flag(flags, 353, row353Applies);
        bool row354Applies = attemptWeightCount >= PlannerPredicateRepeatCount;

        Flag(flags, 354, row354Applies);

        return;

        void EmitFamilyRecipientFlags()
        {
            switch (action)
            {
                case (int)CampusAction.Massage:
                    EmitMassageRecipientFlags(
                        flags,
                        column,
                        seat,
                        target,
                        details,
                        social,
                        love);

                    return;
                case (int)CampusAction.StudyAtHome:
                    EmitHomeStudyRecipientFlags(
                        flags,
                        column,
                        seat,
                        target,
                        details,
                        social,
                        love,
                        lover);

                    return;
                case (int)CampusAction.Confess:
                    EmitConfessionRecipientFlags(
                        flags,
                        column,
                        seat,
                        target,
                        details,
                        social,
                        love,
                        lover);

                    return;
                default:
                    return;
            }
        }

        int RecipientOrientation()
        {
            bool sameGender = actor.Gender == member.Gender;

            return OrientationPair(seat, sameGender, social);
        }

        bool HadRepeatedAssaults()
        {
            var firstHistory = social.History(seat, 25);
            var secondHistory = social.History(seat, 23);

            return firstHistory.Concat(secondHistory).Count(
                entry => entry.Class < 2 && entry.Value == -1 && entry.Matches(recipient, -1, -1)) > PlannerPredicateRepeatCount;
        }

        bool HistoryClassThree(int type)
        {
            return social.History(seat, type)
            .Any(
                entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));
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
        bool row181Applies = social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            recipient);

        Flag(flags, 181, row181Applies);
        bool row182Applies = social.History(seat, 57).Any(
            entry =>
            entry.Class == OrdinaryHistoryDayClass && entry.Value > 1 && entry.Matches(seat));

        Flag(flags, 182, row182Applies);
        bool row186Applies = IsOwnChangingRoom(target.Room, details.Roster[recipient].Gender) ||
            target.Room == CampusSchedule.ClubRoom(recipient, details);

        Flag(flags, 186, row186Applies);
        bool row218Applies = social.History(seat, 12).Any(
            entry =>
            entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
            (entry.Seats[0] == recipient && social.RelationshipLevel(seat, entry.Seats[1], 0) == 0 ||
             entry.Seats[1] == recipient && social.RelationshipLevel(seat, entry.Seats[0], 0) == 0));

        Flag(flags, 218, row218Applies);

        return;
    }

    private static bool IsOwnChangingRoom(int room, int gender)
    {
        return room == (int)CampusRoom.MaleLockerRoom + gender || room == (int)CampusRoom.MaleShower + gender;
    }

    private static CampusLoveRanks LoveRanks(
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

        bool computedHighest = current == maximum;
        bool computedPrevious = current == previous;

        return new(computedHighest, computedPrevious);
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
            int[] counts = Enumerable.Range(0, OrdinaryHistoryAxisCount)
                .Select(
                    axis => social.RelationshipCount(seat, recipient, axis))
                .ToArray();
            int maximum = counts.Max();
            negativeDominates = counts.Any(
                count => count > 0 && count < maximum) &&
                (counts[3] == maximum || virtue == 1 && counts[2] == maximum);
        }

        // These 57E960 predicates all set zero-weight gates in the shipped column for action 31.
        bool row29Applies = orientation < 0;

        Flag(flags, 29, row29Applies);
        bool row34Applies = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

        Flag(flags, 34, row34Applies);
        var agreement = social.EncounterTargetState(seat, recipient);
        bool row35Applies = agreement.AgreementTo == 0;

        Flag(flags, 35, row35Applies);
        bool row36Applies = agreement.AgreementTo is > 0;

        Flag(flags, 36, row36Applies);
        bool row37Applies = agreement.AgreementFrom is not null;

        Flag(flags, 37, row37Applies);
        bool row38Applies = social.HasHistorySeat(
            seat,
            49,
            2,
            recipient);

        Flag(flags, 38, row38Applies);
        int coefficientRow12 = 39 + virtue;
        bool coefficientApplies14 = virtue <= 1 && negativeDominates;

        Flag(flags, coefficientRow12, coefficientApplies14);
        bool row41Applies = virtue == 2 && love > 1;

        Flag(flags, 41, row41Applies);
        bool row42Applies = virtue == 3 && love != 0;

        Flag(flags, 42, row42Applies);
        bool row43Applies = virtue == 3 && !lover && love != 0;

        Flag(flags, 43, row43Applies);
        bool row44Applies = virtue == 4 && (love != 0 || !highestLove);

        Flag(flags, 44, row44Applies);
        bool row45Applies = virtue == 4 && (!lover || love != 0 || !highestLove);

        Flag(flags, 45, row45Applies);
        bool rivalLover = social.HasOtherLover(recipient, seat);
        bool row286Applies = singleMinded && !lover && others.Any(
            other => social.HasLover(seat, other));

        Flag(flags, 286, row286Applies);
        bool row287Applies = singleMinded && (love >= 2 || !highestLove);

        Flag(flags, 287, row287Applies);
        bool row291Applies = virtue > 2 && rivalLover;

        Flag(flags, 291, row291Applies);
        bool row299Applies = social.HasTrait(seat, 5) && love != 0;

        Flag(flags, 299, row299Applies);

        if (social.HasTrait(seat, 26) && love < 2)
        {
            Flag(flags, 92, highestLove);
            Flag(flags, 93, previousLove);
        }
        bool row194Applies = social.History(seat, 42).Any(
            entry =>
            entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

        Flag(flags, 194, row194Applies);
        if (virtue is >= 2 and <= 4 && history.DaysLovers < (virtue == 4 ? OrdinaryHistoryLongLoverDelay : virtue - 1) && history.PairCount == 0)
        {
            int coefficientRow18 = 219 + virtue;

            Flag(flags, coefficientRow18, true);
        }

        bool row224Applies = history.Compatibility is >= OrdinaryHistoryMediumCompatibility and < OrdinaryHistoryHighCompatibility;

        Flag(flags, 224, row224Applies);
        bool row225Applies = history.Compatibility >= OrdinaryHistoryHighCompatibility;

        Flag(flags, 225, row225Applies);
        bool row290Applies = virtue == 2 && rivalLover;

        Flag(flags, 290, row290Applies);
        bool row312Applies = social.StoredConversation(
            seat,
            recipient,
            (int)CampusAction.StudyAtHome,
            sent: true).Refusals > 0;

        Flag(flags, 312, row312Applies);
        bool row319Applies = orientation == 0;

        Flag(flags, 319, row319Applies);

        return;
    }

    // 55E4C0 and 4EC590 mark the teacher, Sunday, and matching outfits ready.
    private bool UniformReady(int seat, CampusPeriod period, ClassData details)
    {
        return schoolDay?.Ready(seat) ?? (
        seat == ClassSaves.TeacherSeat || details.Weekday == DayOfWeek.Sunday || period == CampusPeriod.Evening ||
        period == CampusPeriod.BeforeClass && (details.Weekday != DayOfWeek.Saturday || details.CycleDay != PlannerPredicateUniformExceptionDay));
    }
}
