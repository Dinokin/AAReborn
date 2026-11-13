internal sealed partial class CampusSocialState
{
    private float[][]? _encounterMoods;
    private float[][]? _encounterRelationships;
    private bool _encounterAftermathLoaded;

    private void ApplyEncounterAftermath(
        Actor initiator,
        Actor recipient,
        CampusEncounterSession session,
        Func<int> draw)
    {
        if (!_encounterAftermathLoaded)
        {
            _encounterAftermathLoaded = true;
            _encounterMoods = ReadActivityTable("jg2_01_01_05.lst", 64, 18);
            _encounterRelationships = ReadActivityTable("jg2_01_02_06.lst", 64, 8);
        }
        if (_encounterMoods is null || _encounterRelationships is null || GetRules() is not { } rules)
        {
            return;
        }

        int row, initiatorBlock;
        if (session.Simulated)
        {
            // 0x441630 draws both directions, then 0x441440 consumes the second selection.
            SelectEncounterResult(
                initiator,
                recipient,
                session.Initiator,
                session.Recipient,
                session,
                draw);
            int selected = SelectEncounterResult(
                recipient,
                initiator,
                session.Recipient,
                session.Initiator,
                session,
                draw);
            bool maleNonPlayer = initiator.Gender == 0 && !initiator.IsPlayer || recipient.Gender == 0 && !recipient.IsPlayer;
            row = selected + (maleNonPlayer ? 49 : 0);
            initiatorBlock = initiator.IsPlayer != (selected == 1) ? 1 : 0;
        }
        else
        {
            // 0x4839D0 evaluates the PC's partner. 0x43B7B0 chooses the matching table half.
            var other = initiator.IsPlayer ? recipient : initiator;
            var player = initiator.IsPlayer ? initiator : recipient;
            var otherState = initiator.IsPlayer ? session.Recipient : session.Initiator;
            var playerState = initiator.IsPlayer ? session.Initiator : session.Recipient;
            row = SelectEncounterResult(
                other,
                player,
                otherState,
                playerState,
                session,
                draw) + (other.Gender == 0 ? 49 : 0);
            initiatorBlock = initiator.IsPlayer ? 1 : 0;
        }
        if ((uint)row >= _encounterMoods.Length || (uint)row >= _encounterRelationships.Length)
        {
            return;
        }

        ApplyMood(initiator, recipient, initiatorBlock);
        ApplyMood(recipient, initiator, 1 - initiatorBlock);
        ApplyRelationship(initiator, recipient, initiatorBlock);
        ApplyRelationship(recipient, initiator, 1 - initiatorBlock);

        void ApplyMood(Actor owner, Actor other, int block)
        {
            if (rules.ApplyMood(
                _encounterMoods[row],
                block * 9,
                owner,
                draw) && row == 5)
            {
                owner.RecordEvent(4, 0, other.Seat);
            }
        }

        void ApplyRelationship(Actor owner, Actor other, int block)
        {
            if (_relationships.TryGetValue((owner.Seat, other.Seat), out var relationship))
            {
                var points = _encounterRelationships[row].AsSpan(block * 4, 4);
                rules.ApplyRelationshipValues(
                    [(int)points[0], (int)points[1], (int)points[2], (int)points[3]],
                    owner,
                    other,
                    relationship,
                    draw);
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
        var tickets = new List<int>();
        int priority = -1;
        int flags = session.RouteFlags;
        int selfClimaxes = self.Climaxes + self.SharedClimaxes;
        int partnerClimaxes = partner.Climaxes + partner.SharedClimaxes;
        bool experiencedFirst = self.FirstExperience;
        bool selfTeacher = owner.Seat == 24, otherTeacher = other.Seat == 24;
        bool highCount = (uint)owner.Status.EncounterWord(0x26c + other.Seat * sizeof(int)) > 3;

        if (owner.Gender == 0)
        {
            // 0x486C40 uses a separate 15-entry ID space for the male snapshot.
            Offer(
                0,
                8,
                6,
                (flags & 4) != 0);
            Offer(
                1,
                8,
                6,
                (flags & 0x18) != 0);
            Offer(
                2,
                6,
                6,
                experiencedFirst);
            Offer(
                3,
                2,
                4,
                (flags & 0x10000) != 0);
            Offer(
                4,
                2,
                4,
                (flags & 0x20000) != 0);
            Offer(
                7,
                2,
                4,
                (flags & 0x4000) != 0);
            Offer(
                9,
                2,
                2,
                partnerClimaxes > 0);
            Offer(
                10,
                2,
                2,
                selfClimaxes > 0);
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

            return tickets[draw() % tickets.Count];
        }

        // 0x484CD0 draws names from prior partners before scoring. Those payloads do not affect the table row.
        bool ownPrior = PriorPartners(owner, other);
        bool otherPrior = PriorPartners(other, owner);
        bool lover = owner.HasLover(other.Seat);
        bool evil = owner.HasTrait(33);
        bool malePartner = other.Gender == 0;
        bool internalContact = (session.ContactFlags & 1) != 0;
        Offer(
            0,
            8,
            6,
            (flags & 4) != 0);
        Offer(
            1,
            8,
            6,
            (flags & 0x18) != 0);
        Offer(
            9,
            7,
            6,
            malePartner && partner.FirstExperience);
        Offer(
            8,
            7,
            6,
            experiencedFirst);
        Offer(
            6,
            7,
            6,
            self.FirstAnalExperience && !owner.HasEncounterExperience && !experiencedFirst);
        Offer(
            7,
            7,
            6,
            self.FirstAnalExperience && (owner.HasEncounterExperience || experiencedFirst));
        Offer(
            4,
            7,
            6,
            experiencedFirst && other.EncounterName == owner.Status.EncounterPartner(1) ||
            self.FirstAnalExperience && other.EncounterName == owner.Status.EncounterPartner(0));
        Offer(
            5,
            7,
            6,
            !owner.Status.Events(4).Any(
                entry => entry.Seats.Contains((byte)other.Seat)));
        Offer(
            34,
            2,
            2,
            partnerClimaxes > 0);
        Offer(
            35,
            2,
            2,
            selfClimaxes > 0);
        Offer(
            31,
            4,
            4,
            malePartner && partnerClimaxes > 2);
        Offer(
            32,
            4,
            4,
            selfClimaxes > 2);
        Offer(
            29,
            3,
            2,
            malePartner && partner.ClimaxOnSecondStyle);
        Offer(
            30,
            3,
            2,
            self.ClimaxOnSecondStyle);
        Offer(
            33,
            4,
            4,
            self.SharedClimaxes > 0);
        Offer(
            27,
            3,
            4,
            self.Anal > 0);
        Offer(
            28,
            4,
            4,
            !session.HasStyle && owner.EncounterCardFields.Slice(0x6c9, 16).Contains((byte)8));
        Offer(
            11,
            3,
            4,
            malePartner && self.Internal > 0 && !lover);
        Offer(
            10,
            3,
            4,
            malePartner && self.Internal > 0 && lover);
        Offer(
            12,
            3,
            6,
            malePartner && session.CycleRisk == 1 && !session.Condom && self.Internal == 0 && internalContact);
        Offer(
            13,
            6,
            2,
            malePartner && session.CycleRisk == 2 && (flags & 0x100) == 0 && self.Internal > 0);
        Offer(
            15,
            6,
            2,
            malePartner && (flags & 0x100) != 0 && self.Internal > 0);
        Offer(
            14,
            3,
            6,
            malePartner && session.CycleRisk != 2 && !session.Condom && internalContact);
        Offer(
            36,
            2,
            2,
            selfClimaxes == 0);
        Offer(
            41,
            4,
            4,
            self.Oral > 2);
        Offer(
            37,
            2,
            2,
            partnerClimaxes == 0);
        Offer(
            17,
            5,
            2,
            (flags & 0x10000) != 0);
        Offer(
            18,
            5,
            2,
            (flags & 0x20000) != 0);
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
        Offer(
            48,
            3,
            4,
            evil && lover);
        Offer(
            42,
            2,
            2,
            session.ContactFlags == 0 && malePartner);
        if (_relationships.TryGetValue((owner.Seat, other.Seat), out var relationship))
        {
            int most = relationship.Counts.Max();
            int second = relationship.Counts.Where(
                value => value < most)
                .DefaultIfEmpty(0)
                .Max();
            Offer(
                46,
                3,
                2,
                !lover && second > 0 && relationship.Counts[1] == most && relationship.Counts[0] == second);
            Offer(
                47,
                3,
                2,
                lover && relationship.Levels[0] == 0);
        }
        Offer(
            16,
            3,
            2,
            self.Protected > 0);
        Offer(
            24,
            2,
            2,
            ownPrior);
        Offer(
            25,
            2,
            2,
            otherPrior && evil);
        Offer(
            21,
            5,
            2,
            (flags & 0x4000) != 0);
        Offer(
            22,
            7,
            6,
            (flags & 0x8000) != 0);
        Offer(
            43,
            0,
            2,
            !session.HasStyle || tickets.Count == 0);

        return tickets[draw() % tickets.Count];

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
            tickets.AddRange(Enumerable.Repeat(id, count));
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
