using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterAftermathRows = 64;
    private const int EncounterAftermathMoodColumns = 18;
    private const int EncounterAftermathRelationshipColumns = 8;
    private const int EncounterAftermathMoodBlock = 9;
    private const int EncounterAftermathRelationshipBlock = 4;
    private const int MaleEncounterResultOffset = 49;
    private const int EncounterPartnerActivityWordOffset = 0x26c;
    private const int EncounterPartnerActivityWordThreshold = 3;
    private const int EncounterStyleSlotsOffset = 0x6c9;
    private const int EncounterStyleSlots = 16;
    private const int NoEncounterTicketPriority = -1;
    private float[][]? _encounterMoods;
    private float[][]? _encounterRelationships;
    private bool _encounterAftermathLoaded;
    private sealed record EncounterResultTicket(int ResultId, int Weight);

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

        var originalFirstActor = session.InitiatorIsFirst ? initiator : recipient;
        var originalSecondActor = session.InitiatorIsFirst ? recipient : initiator;
        var firstState = session.InitiatorIsFirst ? session.Initiator : session.Recipient;
        var secondState = session.InitiatorIsFirst ? session.Recipient : session.Initiator;
        int aftermathEffectRow;
        int moodBlock;
        Actor effectFirst;
        Actor effectSecond;
        if (session.Simulated)
        {
            // 0x441630 draws both directions, then 0x441440 consumes the second selection.
            firstState.EndingResultCode = SelectEncounterResult(
                originalFirstActor,
                originalSecondActor,
                firstState,
                secondState,
                session,
                draw);
            int selected = SelectEncounterResult(
                originalSecondActor,
                originalFirstActor,
                secondState,
                firstState,
                session,
                draw);
            secondState.EndingResultCode = selected;
            bool maleRecipient = recipient.Gender == 0;
            aftermathEffectRow = selected + (maleRecipient ? MaleEncounterResultOffset : 0);
            effectFirst = originalSecondActor;
            effectSecond = originalFirstActor;
            moodBlock = (originalSecondActor == initiator) != (selected == 1) ? 1 : 0;
        }
        else
        {
            // 0x4839D0 evaluates the PC's partner. 0x43B7B0 chooses the matching table half.
            int selected = SelectEncounterResult(
                originalSecondActor,
                originalFirstActor,
                secondState,
                firstState,
                session,
                draw);
            secondState.EndingResultCode = selected;
            aftermathEffectRow = selected + (originalSecondActor.Gender == 0 ? MaleEncounterResultOffset : 0);
            effectFirst = originalFirstActor;
            effectSecond = originalSecondActor;
            moodBlock = 1;
        }
        if ((uint)aftermathEffectRow >= _encounterMoods.Length || (uint)aftermathEffectRow >= _encounterRelationships.Length)
        {
            return;
        }

        ApplyMood(effectFirst, effectSecond, moodBlock);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor secondMoodOwner = effectSecond;
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor secondMoodSource = effectFirst;
        int secondMoodBlock = 1 - moodBlock;
        ApplyMood(secondMoodOwner, secondMoodSource, secondMoodBlock);
        // 4415D7/4415F0 pass the opposite mood blocks to 543690.
        int relationshipBlock = session.Simulated ? 1 - moodBlock : moodBlock;
        ApplyRelationship(effectFirst, effectSecond, relationshipBlock);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor reverseRelationshipOwner = effectSecond;
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor reverseRelationshipTarget = effectFirst;
        int reverseRelationshipBlock = 1 - relationshipBlock;
        ApplyRelationship(reverseRelationshipOwner, reverseRelationshipTarget, reverseRelationshipBlock);
        if (!session.Simulated)
        {
            RefreshEncounterOpinions(originalFirstActor, originalSecondActor);
        }

        void ApplyMood(Actor moodOwner, Actor moodSource, int block)
        {
            int moodOffset = block * EncounterAftermathMoodBlock;
            if (rules.ApplyMood(
                _encounterMoods[aftermathEffectRow],
                moodOffset,
                moodOwner,
                draw,
                moodSource) && aftermathEffectRow == 5)
            {
                moodOwner.RecordEvent(4, 0, moodSource.Seat);
            }
        }

        void ApplyRelationship(Actor relationshipOwner, Actor relationshipTarget, int block)
        {
            var relationshipKey = (relationshipOwner.Seat, relationshipTarget.Seat);
            if (_relationships.TryGetValue(relationshipKey, out var relationship))
            {
                int relationshipOffset = block * EncounterAftermathRelationshipBlock;
                var points = _encounterRelationships[aftermathEffectRow].AsSpan(relationshipOffset, EncounterAftermathRelationshipBlock);
                if (points[0] + points[1] + points[2] + points[3] == 0)
                {
                    return;
                }

                int[] integerPoints = [(int)points[0], (int)points[1], (int)points[2], (int)points[3]];
                rules.ApplyRelationshipValues(
                    integerPoints,
                    relationshipOwner,
                    relationshipTarget,
                    relationship,
                    draw,
                    requireTransformedSum: false);
            }
        }
    }

    private int SelectEncounterResult(
        Actor resultOwner,
        Actor partnerActor,
        CampusEncounterSession.Participant self,
        CampusEncounterSession.Participant partner,
        CampusEncounterSession session,
        Func<int> draw)
    {
        var tickets = new List<EncounterResultTicket>();
        int priority = NoEncounterTicketPriority;
        int routeFlags = session.RouteFlags;
        int selfClimaxes = self.Climaxes + self.SharedClimaxes;
        int partnerClimaxes = partner.Climaxes + partner.SharedClimaxes;
        bool experiencedFirst = self.FirstExperience;
        bool selfTeacher = resultOwner.Seat == GameSession.TeacherSeat, otherTeacher = partnerActor.Seat == GameSession.TeacherSeat;
        int encounterCountOffset = EncounterPartnerActivityWordOffset + partnerActor.Seat * sizeof(int);
        bool partnerActivityWordAboveThree = (uint)resultOwner.Status.EncounterWord(encounterCountOffset) > EncounterPartnerActivityWordThreshold;

        if (resultOwner.Gender == 0)
        {
            // 0x486C40 uses a separate 15-entry ID space for the male snapshot.
            bool maleForcedRoute = (routeFlags & 4) != 0;
            Offer(
                0,
                8,
                6,
                maleForcedRoute);
            bool maleRouteMask18Set = (routeFlags & 0x18) != 0;
            Offer(
                1,
                8,
                6,
                maleRouteMask18Set);
            Offer(
                2,
                6,
                6,
                experiencedFirst);
            bool malePartnerInvitedHomeRoute = (routeFlags & 0x10000) != 0;
            Offer(
                3,
                2,
                4,
                malePartnerInvitedHomeRoute);
            bool malePlayerInvitedHomeRoute = (routeFlags & 0x20000) != 0;
            Offer(
                4,
                2,
                4,
                malePlayerInvitedHomeRoute);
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
            bool maleSkipClassRoute = (routeFlags & 0x4000) != 0;
            Offer(
                7,
                2,
                4,
                maleSkipClassRoute);
            bool malePartnerClimaxed = partnerClimaxes > 0;
            Offer(
                9,
                2,
                2,
                malePartnerClimaxed);
            bool maleOwnerClimaxed = selfClimaxes > 0;
            Offer(
                10,
                2,
                2,
                maleOwnerClimaxed);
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
                partnerActivityWordAboveThree);
            Offer(
                12,
                0,
                2,
                true);

            return DrawAftermathResult();
        }

        // 0x484CD0 draws names from prior partners before scoring. Those payloads do not affect the table row.
        bool ownPrior = PriorPartners(resultOwner, partnerActor);
        bool otherPrior = PriorPartners(partnerActor, resultOwner);
        bool lover = resultOwner.HasLover(partnerActor.Seat);
        bool evil = resultOwner.HasTrait(33);
        bool malePartner = partnerActor.Gender == 0;
        bool internalContact = (session.ContactPartMask & 1) != 0;
        Offer(
            3,
            8,
            6,
            self.FirstContactRefused);
        bool forcedRoute = (routeFlags & 4) != 0;
        Offer(
            0,
            8,
            6,
            forcedRoute);
        bool routeMask18Set = (routeFlags & 0x18) != 0;
        Offer(
            1,
            8,
            6,
            routeMask18Set);
        bool malePartnerFirstExperience = malePartner && partner.FirstExperience;
        Offer(
            9,
            7,
            6,
            malePartnerFirstExperience);
        Offer(
            8,
            7,
            6,
            experiencedFirst);
        bool firstAnalWithoutPriorEncounterExperience = self.FirstAnalExperience && !resultOwner.HasEncounterExperience && !experiencedFirst;
        Offer(
            6,
            7,
            6,
            firstAnalWithoutPriorEncounterExperience);
        bool firstAnalWithEncounterExperience = self.FirstAnalExperience && (resultOwner.HasEncounterExperience || experiencedFirst);
        Offer(
            7,
            7,
            6,
            firstAnalWithEncounterExperience);
        bool firstExperienceWithRecordedOtherFirstPartner = experiencedFirst && partnerActor.EncounterName == resultOwner.Status.EncounterPartner(1) ||
            self.FirstAnalExperience && partnerActor.EncounterName == resultOwner.Status.EncounterPartner(0);
        Offer(
            4,
            7,
            6,
            firstExperienceWithRecordedOtherFirstPartner);
        bool noKissHistoryWithPartner = !resultOwner.Status.Events(4).Any(
            kissEvent =>
            {
                byte partnerSeatByte = (byte)partnerActor.Seat;

                return kissEvent.Seats.Contains(partnerSeatByte);
            });
        Offer(
            5,
            7,
            6,
            noKissHistoryWithPartner);
        bool partnerClimaxed = partnerClimaxes > 0;
        Offer(
            34,
            2,
            2,
            partnerClimaxed);
        bool ownerClimaxed = selfClimaxes > 0;
        Offer(
            35,
            2,
            2,
            ownerClimaxed);
        bool malePartnerClimaxedMoreThanTwice = malePartner && partnerClimaxes > 2;
        Offer(
            31,
            4,
            4,
            malePartnerClimaxedMoreThanTwice);
        bool ownerClimaxedMoreThanTwice = selfClimaxes > 2;
        Offer(
            32,
            4,
            4,
            ownerClimaxedMoreThanTwice);
        bool malePartnerClimaxedOnSecondStyle = malePartner && partner.ClimaxOnSecondStyle;
        Offer(
            29,
            3,
            2,
            malePartnerClimaxedOnSecondStyle);
        Offer(
            30,
            3,
            2,
            self.ClimaxOnSecondStyle);
        bool ownerHadSharedClimax = self.SharedClimaxes > 0;
        Offer(
            33,
            4,
            4,
            ownerHadSharedClimax);
        bool ownerHadAnalFinish = self.Anal > 0;
        Offer(
            27,
            3,
            4,
            ownerHadAnalFinish);
        bool noKissWithStyleSlotEight = !self.Kissed && resultOwner.EncounterCardFields.Slice(EncounterStyleSlotsOffset, EncounterStyleSlots).Contains((byte)8);
        Offer(
            28,
            4,
            4,
            noKissWithStyleSlotEight);
        bool malePartnerInternalFinishWithoutLover = malePartner && self.Internal > 0 && !lover;
        Offer(
            11,
            3,
            4,
            malePartnerInternalFinishWithoutLover);
        bool malePartnerInternalFinishWithLover = malePartner && self.Internal > 0 && lover;
        Offer(
            10,
            3,
            4,
            malePartnerInternalFinishWithLover);
        bool riskOneUnprotectedContactWithoutInternalFinish = malePartner && session.CycleRisk == 1 && !session.Condom && self.Internal == 0 && internalContact;
        Offer(
            12,
            3,
            6,
            riskOneUnprotectedContactWithoutInternalFinish);
        bool riskTwoInternalFinishWithoutWithdrawalRequest = malePartner && session.CycleRisk == 2 && (routeFlags & 0x100) == 0 && self.Internal > 0;
        Offer(
            13,
            6,
            2,
            riskTwoInternalFinishWithoutWithdrawalRequest);
        bool internalFinishWithWithdrawalRequest = malePartner && (routeFlags & 0x100) != 0 && self.Internal > 0;
        Offer(
            15,
            6,
            2,
            internalFinishWithWithdrawalRequest);
        bool nonRiskTwoUnprotectedContact = malePartner && session.CycleRisk != 2 && !session.Condom && internalContact;
        Offer(
            14,
            3,
            2,
            nonRiskTwoUnprotectedContact);
        bool ownerHadNoClimax = selfClimaxes == 0;
        Offer(
            36,
            2,
            2,
            ownerHadNoClimax);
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
        bool moreThanTwoOralFinishes = self.Oral > 2;
        Offer(
            41,
            4,
            4,
            moreThanTwoOralFinishes);
        bool partnerHadNoClimax = partnerClimaxes == 0;
        Offer(
            37,
            2,
            2,
            partnerHadNoClimax);
        bool kissedFirstAnalPartner = self.Kissed && partnerActor.EncounterName == resultOwner.Status.EncounterPartner(1) && !resultOwner.HasEncounterExperience && !experiencedFirst;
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
        bool partnerInvitedHomeRoute = (routeFlags & 0x10000) != 0;
        Offer(
            17,
            5,
            2,
            partnerInvitedHomeRoute);
        bool playerInvitedHomeRoute = (routeFlags & 0x20000) != 0;
        Offer(
            18,
            5,
            2,
            playerInvitedHomeRoute);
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
            partnerActivityWordAboveThree);
        bool evilWithFormalLover = evil && lover;
        Offer(
            48,
            3,
            4,
            evilWithFormalLover);
        bool malePartnerWithoutContact = session.ContactPartMask == 0 && malePartner;
        Offer(
            42,
            2,
            2,
            malePartnerWithoutContact);
        var relationshipKey = (resultOwner.Seat, partnerActor.Seat);
        if (_relationships.TryGetValue(relationshipKey, out var relationship))
        {
            int most = relationship.Counts.Max();
            int secondDistinctRelationshipCount = relationship.Counts.Where(
                relationshipCount => relationshipCount < most)
                .DefaultIfEmpty(0)
                .Max();
            bool likeDominantLoveSecondWithoutLover = !lover && secondDistinctRelationshipCount > 0 && relationship.Counts[1] == most && relationship.Counts[0] == secondDistinctRelationshipCount;
            Offer(
                46,
                3,
                2,
                likeDominantLoveSecondWithoutLover);
            bool formalLoverWithStrongLove = lover && relationship.Levels[0] == 0;
            Offer(
                47,
                3,
                2,
                formalLoverWithStrongLove);
        }
        bool ownerHadProtectedFinish = self.Protected > 0;
        Offer(
            16,
            3,
            2,
            ownerHadProtectedFinish);
        Offer(
            24,
            2,
            2,
            ownPrior);
        bool evilWithPartnerPriorContact = otherPrior && evil;
        Offer(
            25,
            2,
            2,
            evilWithPartnerPriorContact);
        bool skipClassRoute = (routeFlags & 0x4000) != 0;
        Offer(
            21,
            5,
            2,
            skipClassRoute);
        bool skipClassSurpriseRoute = (routeFlags & 0x8000) != 0;
        Offer(
            22,
            7,
            6,
            skipClassSurpriseRoute);
        bool noStyleOrEligibleTicket = !session.HasStyle || tickets.Count == 0;
        Offer(
            43,
            0,
            2,
            noStyleOrEligibleTicket);

        return DrawAftermathResult();

        int DrawAftermathResult()
        {
            int ticket = draw() % tickets.Sum(resultTicket => resultTicket.Weight);
            foreach (var resultTicket in tickets.OrderBy(resultTicket => resultTicket.Weight))
            {
                if (ticket < resultTicket.Weight)
                {
                    return resultTicket.ResultId;
                }

                ticket -= resultTicket.Weight;
            }

            throw new InvalidOperationException();
        }

        void Offer(
            int resultId,
            int candidatePriority,
            int ticketWeight,
            bool matches)
        {
            if (!matches || candidatePriority < priority)
            {
                return;
            }

            if (candidatePriority > priority)
            {
                priority = candidatePriority;
                tickets.Clear();
            }
            tickets.Add(new(resultId, ticketWeight));
        }

        bool PriorPartners(Actor actor, Actor exclude)
        {
            int priorPartnerCount = _actors.Keys.Count(
                seat => seat != exclude.Seat && actor.Status.PairContactCount(seat) > 0);
            if (priorPartnerCount == 0)
            {
                return false;
            }

            _ = draw() % priorPartnerCount;

            return true;
        }
    }
}
