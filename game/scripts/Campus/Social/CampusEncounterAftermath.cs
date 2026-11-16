internal sealed partial class CampusSocialState
{
    private const int EncounterAftermathRows = 64;
    private const int EncounterAftermathMoodColumns = 18;
    private const int EncounterAftermathRelationshipColumns = 8;
    private const int EncounterAftermathMoodBlock = 9;
    private const int EncounterAftermathRelationshipBlock = 4;
    private const int MaleEncounterResultOffset = 49;
    private const int EncounterHighCountOffset = 0x26c;
    private const int EncounterHighCountThreshold = 3;
    private const int EncounterStyleSlotsOffset = 0x6c9;
    private const int EncounterStyleSlots = 16;
    private const int NoEncounterTicketPriority = -1;
    private float[][]? _encounterMoods;
    private float[][]? _encounterRelationships;
    private bool _encounterAftermathLoaded;
    private sealed record EncounterResultTicket(int Result, int Count);

    private void ApplyEncounterAftermath(
        Actor initiator,
        Actor recipient,
        CampusEncounterSession session,
        Func<int> draw)
    {
        if (!_encounterAftermathLoaded)
        {
            _encounterAftermathLoaded = true;
            _encounterMoods = ReadActivityTable("jg2_01_01_05.lst", EncounterAftermathRows, EncounterAftermathMoodColumns);
            _encounterRelationships = ReadActivityTable("jg2_01_02_06.lst", EncounterAftermathRows, EncounterAftermathRelationshipColumns);
        }
        if (_encounterMoods is null || _encounterRelationships is null || GetRules() is not { } rules)
        {
            return;
        }

        var first = session.InitiatorIsFirst ? initiator : recipient;
        var second = session.InitiatorIsFirst ? recipient : initiator;
        var firstState = session.InitiatorIsFirst ? session.Initiator : session.Recipient;
        var secondState = session.InitiatorIsFirst ? session.Recipient : session.Initiator;
        int row;
        int moodBlock;
        Actor effectFirst;
        Actor effectSecond;
        if (session.Simulated)
        {
            // 0x441630 draws both directions, then 0x441440 consumes the second selection.
            firstState.Result = SelectEncounterResult(
                first,
                second,
                firstState,
                secondState,
                session,
                draw);
            int selected = SelectEncounterResult(
                second,
                first,
                secondState,
                firstState,
                session,
                draw);
            secondState.Result = selected;
            bool maleRecipient = recipient.Gender == 0;
            row = selected + (maleRecipient ? MaleEncounterResultOffset : 0);
            effectFirst = second;
            effectSecond = first;
            moodBlock = (second == initiator) != (selected == 1) ? 1 : 0;
        }
        else
        {
            // 0x4839D0 evaluates the PC's partner. 0x43B7B0 chooses the matching table half.
            int selected = SelectEncounterResult(
                second,
                first,
                secondState,
                firstState,
                session,
                draw);
            secondState.Result = selected;
            row = selected + (second.Gender == 0 ? MaleEncounterResultOffset : 0);
            effectFirst = first;
            effectSecond = second;
            moodBlock = 1;
        }
        if ((uint)row >= _encounterMoods.Length || (uint)row >= _encounterRelationships.Length)
        {
            return;
        }

        ApplyMood(effectFirst, effectSecond, moodBlock);
        global::CampusSocialState.Actor computedOwner = effectSecond;
        global::CampusSocialState.Actor computedOther = effectFirst;
        int computedBlock = 1 - moodBlock;
        ApplyMood(computedOwner, computedOther, computedBlock);
        // 4415D7/4415F0 pass the opposite mood blocks to 543690.
        int relationshipBlock = session.Simulated ? 1 - moodBlock : moodBlock;
        ApplyRelationship(effectFirst, effectSecond, relationshipBlock);
        global::CampusSocialState.Actor computedOwner2 = effectSecond;
        global::CampusSocialState.Actor computedOther2 = effectFirst;
        int computedBlock2 = 1 - relationshipBlock;
        ApplyRelationship(computedOwner2, computedOther2, computedBlock2);
        if (!session.Simulated)
        {
            RefreshEncounterOpinions(first, second);
        }

        void ApplyMood(Actor owner, Actor other, int block)
        {
            int moodOffset = block * EncounterAftermathMoodBlock;
            if (rules.ApplyMood(
                _encounterMoods[row],
                moodOffset,
                owner,
                draw,
                other) && row == 5)
            {
                owner.RecordEvent(4, 0, other.Seat);
            }
        }

        void ApplyRelationship(Actor owner, Actor other, int block)
        {
            var key = (owner.Seat, other.Seat);
            if (_relationships.TryGetValue(key, out var relationship))
            {
                int relationshipOffset = block * EncounterAftermathRelationshipBlock;
                var points = _encounterRelationships[row].AsSpan(relationshipOffset, EncounterAftermathRelationshipBlock);
                if (points[0] + points[1] + points[2] + points[3] == 0)
                {
                    return;
                }

                int[] integerPoints = [(int)points[0], (int)points[1], (int)points[2], (int)points[3]];
                rules.ApplyRelationshipValues(
                    integerPoints,
                    owner,
                    other,
                    relationship,
                    draw,
                    requireTransformedSum: false);
            }
        }
    }

    private int SelectEncounterResult(
        Actor owner,
        Actor other,
        CampusEncounterSession.Participant self,
        CampusEncounterSession.Participant partner,
        CampusEncounterSession session,
        Func<int> draw)
    {
        var tickets = new List<EncounterResultTicket>();
        int priority = NoEncounterTicketPriority;
        int flags = session.RouteFlags;
        int selfClimaxes = self.Climaxes + self.SharedClimaxes;
        int partnerClimaxes = partner.Climaxes + partner.SharedClimaxes;
        bool experiencedFirst = self.FirstExperience;
        bool selfTeacher = owner.Seat == ClassSaves.TeacherSeat, otherTeacher = other.Seat == ClassSaves.TeacherSeat;
        int encounterCountOffset = EncounterHighCountOffset + other.Seat * sizeof(int);
        bool highCount = (uint)owner.Status.EncounterWord(encounterCountOffset) > EncounterHighCountThreshold;

        if (owner.Gender == 0)
        {
            // 0x486C40 uses a separate 15-entry ID space for the male snapshot.
            bool computedMatches = (flags & 4) != 0;
            Offer(
                0,
                8,
                6,
                computedMatches);
            bool computedMatches2 = (flags & 0x18) != 0;
            Offer(
                1,
                8,
                6,
                computedMatches2);
            Offer(
                2,
                6,
                6,
                experiencedFirst);
            bool computedMatches3 = (flags & 0x10000) != 0;
            Offer(
                3,
                2,
                4,
                computedMatches3);
            bool computedMatches4 = (flags & 0x20000) != 0;
            Offer(
                4,
                2,
                4,
                computedMatches4);
            Offer(
                5,
                8,
                6,
                self.StoppedInPublic);
            Offer(
                6,
                1,
                4,
                self.ContinuedInPublic);
            bool computedMatches5 = (flags & 0x4000) != 0;
            Offer(
                7,
                2,
                4,
                computedMatches5);
            bool computedMatches6 = partnerClimaxes > 0;
            Offer(
                9,
                2,
                2,
                computedMatches6);
            bool computedMatches7 = selfClimaxes > 0;
            Offer(
                10,
                2,
                2,
                computedMatches7);
            Offer(
                11,
                2,
                2,
                self.ClimaxOnSecondStyle);
            Offer(
                13,
                2,
                2,
                otherTeacher);
            Offer(
                14,
                2,
                2,
                selfTeacher);
            Offer(
                8,
                2,
                2,
                highCount);
            Offer(
                12,
                0,
                2,
                true);

            return DrawResult();
        }

        // 0x484CD0 draws names from prior partners before scoring. Those payloads do not affect the table row.
        bool ownPrior = PriorPartners(owner, other);
        bool otherPrior = PriorPartners(other, owner);
        bool lover = owner.HasLover(other.Seat);
        bool evil = owner.HasTrait(33);
        bool malePartner = other.Gender == 0;
        bool internalContact = (session.ContactFlags & 1) != 0;
        Offer(
            3,
            8,
            6,
            self.FirstContactRefused);
        bool computedMatches8 = (flags & 4) != 0;
        Offer(
            0,
            8,
            6,
            computedMatches8);
        bool computedMatches9 = (flags & 0x18) != 0;
        Offer(
            1,
            8,
            6,
            computedMatches9);
        bool computedMatches10 = malePartner && partner.FirstExperience;
        Offer(
            9,
            7,
            6,
            computedMatches10);
        Offer(
            8,
            7,
            6,
            experiencedFirst);
        bool computedMatches11 = self.FirstAnalExperience && !owner.HasEncounterExperience && !experiencedFirst;
        Offer(
            6,
            7,
            6,
            computedMatches11);
        bool computedMatches12 = self.FirstAnalExperience && (owner.HasEncounterExperience || experiencedFirst);
        Offer(
            7,
            7,
            6,
            computedMatches12);
        bool computedMatches13 = experiencedFirst && other.EncounterName == owner.Status.EncounterPartner(1) ||
            self.FirstAnalExperience && other.EncounterName == owner.Status.EncounterPartner(0);
        Offer(
            4,
            7,
            6,
            computedMatches13);
        bool computedMatches14 = !owner.Status.Events(4).Any(
            entry =>
            {
                byte seat = (byte)other.Seat;

                return entry.Seats.Contains(seat);
            });
        Offer(
            5,
            7,
            6,
            computedMatches14);
        bool computedMatches15 = partnerClimaxes > 0;
        Offer(
            34,
            2,
            2,
            computedMatches15);
        bool computedMatches16 = selfClimaxes > 0;
        Offer(
            35,
            2,
            2,
            computedMatches16);
        bool computedMatches17 = malePartner && partnerClimaxes > 2;
        Offer(
            31,
            4,
            4,
            computedMatches17);
        bool computedMatches18 = selfClimaxes > 2;
        Offer(
            32,
            4,
            4,
            computedMatches18);
        bool computedMatches19 = malePartner && partner.ClimaxOnSecondStyle;
        Offer(
            29,
            3,
            2,
            computedMatches19);
        Offer(
            30,
            3,
            2,
            self.ClimaxOnSecondStyle);
        bool computedMatches20 = self.SharedClimaxes > 0;
        Offer(
            33,
            4,
            4,
            computedMatches20);
        bool computedMatches21 = self.Anal > 0;
        Offer(
            27,
            3,
            4,
            computedMatches21);
        bool computedMatches22 = !self.Kissed && owner.EncounterCardFields.Slice(EncounterStyleSlotsOffset, EncounterStyleSlots).Contains((byte)8);
        Offer(
            28,
            4,
            4,
            computedMatches22);
        bool computedMatches23 = malePartner && self.Internal > 0 && !lover;
        Offer(
            11,
            3,
            4,
            computedMatches23);
        bool computedMatches24 = malePartner && self.Internal > 0 && lover;
        Offer(
            10,
            3,
            4,
            computedMatches24);
        bool computedMatches25 = malePartner && session.CycleRisk == 1 && !session.Condom && self.Internal == 0 && internalContact;
        Offer(
            12,
            3,
            6,
            computedMatches25);
        bool computedMatches26 = malePartner && session.CycleRisk == 2 && (flags & 0x100) == 0 && self.Internal > 0;
        Offer(
            13,
            6,
            2,
            computedMatches26);
        bool computedMatches27 = malePartner && (flags & 0x100) != 0 && self.Internal > 0;
        Offer(
            15,
            6,
            2,
            computedMatches27);
        bool computedMatches28 = malePartner && session.CycleRisk != 2 && !session.Condom && internalContact;
        Offer(
            14,
            3,
            2,
            computedMatches28);
        bool computedMatches29 = selfClimaxes == 0;
        Offer(
            36,
            2,
            2,
            computedMatches29);
        bool repeatedPrimaryOral = self.PrimaryOralStyles >= 3;
        Offer(
            39,
            4,
            4,
            repeatedPrimaryOral);
        Offer(
            40,
            4,
            4,
            self.LiquidCovered);
        bool computedMatches30 = self.Oral > 2;
        Offer(
            41,
            4,
            4,
            computedMatches30);
        bool computedMatches31 = partnerClimaxes == 0;
        Offer(
            37,
            2,
            2,
            computedMatches31);
        bool kissedFirstAnalPartner = self.Kissed && other.EncounterName == owner.Status.EncounterPartner(1) && !owner.HasEncounterExperience && !experiencedFirst;
        Offer(
            26,
            4,
            6,
            kissedFirstAnalPartner);
        Offer(
            38,
            4,
            6,
            self.UsedClimaxCarry);
        bool computedMatches32 = (flags & 0x10000) != 0;
        Offer(
            17,
            5,
            2,
            computedMatches32);
        bool computedMatches33 = (flags & 0x20000) != 0;
        Offer(
            18,
            5,
            2,
            computedMatches33);
        Offer(
            19,
            8,
            6,
            self.StoppedInPublic);
        Offer(
            20,
            1,
            2,
            self.ContinuedInPublic);
        Offer(
            44,
            3,
            4,
            otherTeacher);
        Offer(
            45,
            3,
            4,
            selfTeacher);
        Offer(
            23,
            2,
            2,
            highCount);
        bool computedMatches34 = evil && lover;
        Offer(
            48,
            3,
            4,
            computedMatches34);
        bool computedMatches35 = session.ContactFlags == 0 && malePartner;
        Offer(
            42,
            2,
            2,
            computedMatches35);
        var relationshipKey = (owner.Seat, other.Seat);
        if (_relationships.TryGetValue(relationshipKey, out var relationship))
        {
            int most = relationship.Counts.Max();
            int second = relationship.Counts.Where(
                value => value < most)
                .DefaultIfEmpty(0)
                .Max();
            bool computedMatches36 = !lover && second > 0 && relationship.Counts[1] == most && relationship.Counts[0] == second;
            Offer(
                46,
                3,
                2,
                computedMatches36);
            bool computedMatches37 = lover && relationship.Levels[0] == 0;
            Offer(
                47,
                3,
                2,
                computedMatches37);
        }
        bool computedMatches38 = self.Protected > 0;
        Offer(
            16,
            3,
            2,
            computedMatches38);
        Offer(
            24,
            2,
            2,
            ownPrior);
        bool computedMatches39 = otherPrior && evil;
        Offer(
            25,
            2,
            2,
            computedMatches39);
        bool computedMatches40 = (flags & 0x4000) != 0;
        Offer(
            21,
            5,
            2,
            computedMatches40);
        bool computedMatches41 = (flags & 0x8000) != 0;
        Offer(
            22,
            7,
            6,
            computedMatches41);
        bool computedMatches42 = !session.HasStyle || tickets.Count == 0;
        Offer(
            43,
            0,
            2,
            computedMatches42);

        return DrawResult();

        int DrawResult()
        {
            int ticket = draw() % tickets.Sum(entry => entry.Count);
            foreach (var entry in tickets.OrderBy(entry => entry.Count))
            {
                if (ticket < entry.Count)
                {
                    return entry.Result;
                }

                ticket -= entry.Count;
            }

            throw new InvalidOperationException();
        }

        void Offer(
            int id,
            int rank,
            int count,
            bool matches)
        {
            if (!matches || rank < priority)
            {
                return;
            }

            if (rank > priority)
            {
                priority = rank;
                tickets.Clear();
            }
            tickets.Add(new(id, count));
        }

        bool PriorPartners(Actor actor, Actor exclude)
        {
            int count = _actors.Keys.Count(
                seat => seat != exclude.Seat && actor.Status.PairContactCount(seat) > 0);
            if (count == 0)
            {
                return false;
            }

            _ = draw() % count;

            return true;
        }
    }
}
