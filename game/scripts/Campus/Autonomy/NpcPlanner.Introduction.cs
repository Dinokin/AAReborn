internal sealed partial class NpcPlanner
{
    private float IntroductionActionWeight(
        float actionWeight,
        int actionFactorColumn,
        int actorSeat,
        int currentRoomId,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        const int minimumIntroductionPopulation = 3;
        const int popularityThreshold = 3;
        // 57B1E0 writes these active filters; row96 is unit-valued in the shipped introduction column.
        float weightBeforePopulationFactor = actionWeight;
        float[][] populationFactors = _actionFactors;
        int populationFactorColumn = actionFactorColumn;
        bool hasTooFewOtherRoomCandidates = subjects.Count(
            candidate => candidate.Seat != actorSeat && candidate.Room == currentRoomId) < minimumIntroductionPopulation;
        actionWeight = Apply(
            weightBeforePopulationFactor,
            populationFactors,
            6,
            populationFactorColumn,
            hasTooFewOtherRoomCandidates);
        float weightBeforeShyFactor = actionWeight;
        float[][] shyFactors = _actionFactors;
        int shyFactorColumn = actionFactorColumn;
        bool hasShyTrait = social.HasTrait(actorSeat, 10);
        actionWeight = Apply(
            weightBeforeShyFactor,
            shyFactors,
            52,
            shyFactorColumn,
            hasShyTrait);
        float weightBeforeMeddlesomeFactor = actionWeight;
        float[][] meddlesomeFactors = _actionFactors;
        int meddlesomeFactorColumn = actionFactorColumn;
        bool hasMeddlesomeTrait = social.HasTrait(actorSeat, 20);
        actionWeight = Apply(
            weightBeforeMeddlesomeFactor,
            meddlesomeFactors,
            63,
            meddlesomeFactorColumn,
            hasMeddlesomeTrait);
        float weightBeforeRainbowFactor = actionWeight;
        float[][] rainbowFactors = _actionFactors;
        int rainbowFactorColumn = actionFactorColumn;
        bool hasRainbowTrait = social.HasTrait(actorSeat, 38);
        actionWeight = Apply(
            weightBeforeRainbowFactor,
            rainbowFactors,
            96,
            rainbowFactorColumn,
            hasRainbowTrait);

        float weightBeforePopularityFactor = actionWeight;
        float[][] popularityFactors = _actionFactors;
        int popularityFactorColumn = actionFactorColumn;
        bool hasHighPopularityTier = social.IntroductionPopularityTier(actorSeat) >= popularityThreshold;

        return Apply(
            weightBeforePopularityFactor,
            popularityFactors,
            173,
            popularityFactorColumn,
            hasHighPopularityTier);
    }

    private float IntroductionTargetWeight(
        float targetWeight,
        int targetFactorColumn,
        int actorSeat,
        NpcCandidate evaluatedCandidate,
        int? listener,
        ClassData details,
        CampusSocialState social,
        int love,
        int like,
        int dislike,
        int hate)
    {
        const int grievanceOpinionOffset = 6;
        const int commandOutcomeHistoryType = 66;
        const int ignoreRequestHistoryType = 65;
        const int completedPromisedDateHistoryType = 20;
        const int pardonHistoryType = 71;
        const int conversationContestOtherParticipantHistoryType = 24;
        const int encounterContestOtherParticipantHistoryType = 26;
        const int wantToGetAlongHistoryType = 61;
        const int getAlongSuggestionHistoryType = 62;
        const int fallbackAboutHistoryType = 63;
        const int historyMaximumClassExclusive = 3;
        const int comparisonHistoryMaximumClassExclusive = 2;
        const int historyValueThreshold = 3;
        const int twoSeatHistoryMinimum = 2;
        const int lowPopularityThreshold = 2;
        const int lowSociabilityThreshold = 2;
        const int genderTraitStart = 2;
        int candidate = evaluatedCandidate.Seat;
        // 57E960 applies these to both columns (64 for the listener and 13 for the introduced classmate).
        bool hasGrievanceAgainstCandidate = social.HasOpinionFlag(actorSeat, candidate, grievanceOpinionOffset);

        Apply(13, hasGrievanceAgainstCandidate);
        bool hasAcceptedCommandFromCandidateWithoutStrongLove = love != 0 && social.History(actorSeat, commandOutcomeHistoryType).Any(
            commandHistoryEvent => commandHistoryEvent.Payload > 0 && commandHistoryEvent.Matches(candidate, actorSeat));

        Apply(19, hasAcceptedCommandFromCandidateWithoutStrongLove);
        bool hasRecentAcceptedIgnoreRequestAboutCandidate = social.HasHistoryEvent(
            actorSeat,
            ignoreRequestHistoryType,
            1,
            2,
            -1,
            actorSeat,
            candidate);

        Apply(20, hasRecentAcceptedIgnoreRequestAboutCandidate);
        bool hasRecentPromisedDateHistoryWithCandidate = social.HasHistorySeat(
            actorSeat,
            completedPromisedDateHistoryType,
            2,
            candidate);

        Apply(31, hasRecentPromisedDateHistoryWithCandidate);
        bool hasPardonedCandidateMoreThanThreeTimesRecently = social.History(actorSeat, pardonHistoryType).Any(
            pardonHistoryEvent => pardonHistoryEvent.Class < comparisonHistoryMaximumClassExclusive && pardonHistoryEvent.Payload > historyValueThreshold && pardonHistoryEvent.Matches(candidate));

        Apply(51, hasPardonedCandidateMoreThanThreeTimesRecently);
        bool candidateIsInInfirmary = evaluatedCandidate.Room == (int)CampusRoom.Infirmary;

        Apply(311, candidateIsInInfirmary);
        if (listener is null || targetWeight <= 0)
        {
            // The listener uses this native flag too; its stock column64 coefficient happens to be1.
            bool earlyReturnCandidateHasRainbowTrait = social.HasTrait(candidate, 38);

            Apply(115, earlyReturnCandidateHasRainbowTrait);

            return targetWeight;
        }

        var actorMember = details.Roster[actorSeat];
        var member = details.Roster[candidate];
        var others = details.Roster.Keys.Where(
            otherSeat => otherSeat != actorSeat && otherSeat != candidate).ToArray();
        bool sameGender = actorMember.Gender == member.Gender;
        int candidateTier = social.IntroductionPopularityTier(candidate);
        int coefficientRow = 57 + member.Gender;
        int genderAversionTraitIndex = genderTraitStart + member.Gender;
        bool coefficientApplies = social.HasTrait(actorSeat, genderAversionTraitIndex) && love != 0 && like != 0;

        Apply(coefficientRow, coefficientApplies);
        bool obedientWithMutualStrongLikeCandidate = social.HasTrait(actorSeat, 8) && like == 0 && Level(candidate, actorSeat, 1) == 0;

        Apply(67, obedientWithMutualStrongLikeCandidate);
        bool obedientWithMutualStrongLoveCandidate = social.HasTrait(actorSeat, 8) && love == 0 && Level(candidate, actorSeat, 0) == 0;

        Apply(68, obedientWithMutualStrongLoveCandidate);
        bool jealousWithLovedPeerWhoLovesCandidate = social.HasTrait(actorSeat, 11) && others.Any(
            lovedPeerSeat => Level(actorSeat, lovedPeerSeat, 0) == 0 && Level(lovedPeerSeat, candidate, 0) < 2);

        Apply(71, jealousWithLovedPeerWhoLovesCandidate);
        if (social.HasTrait(actorSeat, 20))
        {
            bool meddlesomeWithLikedLowPopularityCandidate = like < 2 && candidateTier < lowPopularityThreshold;

            Apply(80, meddlesomeWithLikedLowPopularityCandidate);
            bool meddlesomeWithLikedPeerNotLikedByCandidate = others.Any(
                likedPeerSeat => Level(actorSeat, likedPeerSeat, 1) < 2 && Level(candidate, likedPeerSeat, 1) >= 2);

            Apply(81, meddlesomeWithLikedPeerNotLikedByCandidate);
            bool meddlesomeLikesSomeoneWhoStronglyLovesCandidate = others.Any(
                likedPeerSeat => Level(actorSeat, likedPeerSeat, 1) < 2 && Level(likedPeerSeat, candidate, 0) == 0);

            Apply(82, meddlesomeLikesSomeoneWhoStronglyLovesCandidate);
            if (hate == 2 && dislike == 2)
            {
                bool meddlesomeCandidateSharesClub = actorMember.Club == member.Club;

                Apply(331, meddlesomeCandidateSharesClub);
                bool meddlesomeCandidateIsBottomThreePopularity = social.IsIntroductionBottomThree(candidate);

                Apply(332, meddlesomeCandidateIsBottomThreePopularity);
                bool meddlesomeCandidateHasLowSociability = social.Sociability(candidate) < lowSociabilityThreshold;

                Apply(333, meddlesomeCandidateHasLowSociability);
                bool meddlesomeListenerStronglyLovesCandidate = Level(listener.Value, candidate, 0) == 0;

                Apply(334, meddlesomeListenerStronglyLovesCandidate);
            }
        }
        bool classPresidentWithCandidateInMutualHatePair = social.HasTrait(actorSeat, 21) && others.Any(
            peerSeat => Level(candidate, peerSeat, 3) < 2 && Level(peerSeat, candidate, 3) < 2);

        Apply(84, classPresidentWithCandidateInMutualHatePair);
        if (social.HasTrait(actorSeat, 26))
        {
            if (love < 2)
            {
                int highest = -1;
                int previousMaximumLoveCount = -1;
                foreach (int rankedSeat in details.Roster.Keys.Where(
                    rankScanCandidateSeat => rankScanCandidateSeat != actorSeat).Order())
                {
                    int loveCount = social.RelationshipCount(actorSeat, rankedSeat, 0);
                    if (loveCount <= highest)
                    {
                        continue;
                    }

                    previousMaximumLoveCount = highest;
                    highest = loveCount;
                }
                int candidateLove = social.RelationshipCount(actorSeat, candidate, 0);
                bool candidateMatchesHighestLoveCount = candidateLove == highest;

                Apply(92, candidateMatchesHighestLoveCount);
                bool candidateMatchesPreviousLoveRecord = candidateLove == previousMaximumLoveCount;

                Apply(93, candidateMatchesPreviousLoveRecord);
            }
            var conversationContestHistory = social.History(actorSeat, conversationContestOtherParticipantHistoryType);
            var encounterContestHistory = social.History(actorSeat, encounterContestOtherParticipantHistoryType);
            bool indecisiveWithContestBetweenStronglyLovedCandidateAndAnother = conversationContestHistory
                    .Concat(encounterContestHistory)
                    .Any(
                        contestHistoryEvent =>
                contestHistoryEvent.Class < historyMaximumClassExclusive && contestHistoryEvent.Seats.Length >= twoSeatHistoryMinimum && (contestHistoryEvent.Seats[0] == candidate || contestHistoryEvent.Seats[1] == candidate) &&
                Level(actorSeat, contestHistoryEvent.Seats[0], 0) == 0 && Level(actorSeat, contestHistoryEvent.Seats[1], 0) == 0);

            Apply(94, indecisiveWithContestBetweenStronglyLovedCandidateAndAnother);
        }
        if (social.HasTrait(actorSeat, 28))
        {
            bool schemingWithLovedCandidateWhoHasAnotherAdmirer = love == 0 && others.Any(
                admirerSeat => Level(admirerSeat, candidate, 0) < 2);

            Apply(100, schemingWithLovedCandidateWhoHasAnotherAdmirer);
            bool schemingWithLovedCandidateWhoStronglyLovesAnother = love == 0 && others.Any(
                candidateLoveTargetSeat => Level(candidate, candidateLoveTargetSeat, 0) == 0);

            Apply(101, schemingWithLovedCandidateWhoStronglyLovesAnother);
            bool schemingWithHatedCandidate = hate < 2;

            Apply(102, schemingWithHatedCandidate);
            if (actorMember.Gender == 1 && member.Gender == 1 && OrientationPair(actorSeat, true, social) >= 0)
            {
                int loveCount = StrongLoveCount(candidate);
                bool candidateHasMostStrongLoveTargets = details.Roster.Keys.All(
                    comparisonSeat => StrongLoveCount(comparisonSeat) <= loveCount);

                Apply(104, candidateHasMostStrongLoveTargets);
            }
        }
        bool candidateHasRainbowTrait = social.HasTrait(candidate, 38);

        Apply(115, candidateHasRainbowTrait);
        bool teacherActorWithLowestPopularityCandidate = actorSeat == ClassSaves.TeacherSeat && details.Roster.Keys.All(
            comparisonSeat => social.IntroductionPopularityTier(comparisonSeat) >= candidateTier);

        Apply(120, teacherActorWithLowestPopularityCandidate);
        bool candidateHasRecentFightOrContestHistory = new[]
            {
                30,
                23,
                25
            }.Any(
                fightOrContestHistoryType => social.HasHistoryEvent(
                    candidate,
                    fightOrContestHistoryType,
                    null,
                    2));

        Apply(152, candidateHasRecentFightOrContestHistory);
        bool hasHeardCandidateWantToGetAlong = social.HasHistoryEvent(
            actorSeat,
            wantToGetAlongHistoryType,
            1,
            null,
            candidate,
            actorSeat);

        Apply(154, hasHeardCandidateWantToGetAlong);
        bool hasHeardGetAlongSuggestionAboutCandidate = social.HasHistoryEvent(
            actorSeat,
            getAlongSuggestionHistoryType,
            null,
            null,
            -1,
            actorSeat,
            candidate);

        Apply(159, hasHeardGetAlongSuggestionAboutCandidate);
        bool hasAcceptedFallbackAboutHistoryWithCandidateListener = social.HasHistoryEvent(
            actorSeat,
            fallbackAboutHistoryType,
            1,
            null,
            actorSeat,
            candidate);

        Apply(166, hasAcceptedFallbackAboutHistoryWithCandidateListener);
        bool oppositeGenderCandidateHasCharmingTrait = !sameGender && social.HasTrait(candidate, 4);

        Apply(339, oppositeGenderCandidateHasCharmingTrait);
        bool sameGenderCandidateHasChivalrousTrait = sameGender && social.HasTrait(candidate, 6);

        Apply(352, sameGenderCandidateHasChivalrousTrait);

        return targetWeight;

        void Apply(int coefficientRow, bool condition)
        {
            if (condition)
            {
                targetWeight *= Factor(_targetFactors, coefficientRow, targetFactorColumn);
            }
        }

        int Level(int from, int to, int relationshipAxisIndex)
        {
            return social.RelationshipLevel(from, to, relationshipAxisIndex);
        }

        int StrongLoveCount(int from)
        {
            return details.Roster.Keys.Count(
                to => to != from && Level(from, to, 0) == 0);
        }
    }
}
