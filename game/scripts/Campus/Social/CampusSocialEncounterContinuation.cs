internal sealed partial class CampusSocialState
{
    private enum EncounterContinuationOperation
    {
        None = 0,
        Escape = 2,
        Watch = 8,
        React = 9,
        Ignore = 18,
    }

    private const int EncounterContinuationColumns = 3;
    private const int EncounterContinuationEvent = 25;
    private const int EncounterContinuationEventValue = 1;
    private const int EncounterContinuationParticipantSeatCount = 2;
    private const int EncounterContinuationFilteredWeight = 2;
    private const int EncounterContinuationCrowdSize = 3;
    private float[][]? _encounterContinuationFactors;
    private bool _loadedEncounterContinuationFactors;

    internal int? SelectEncounterContinuationOperation(
        int observerSeat,
        IReadOnlyList<int> nearby,
        Func<int> draw)
    {
        if (!_loadedEncounterContinuationFactors)
        {
            _loadedEncounterContinuationFactors = true;
            _encounterContinuationFactors = ReadActivityTable("jg2_01_06_02.lst", ReactionCoefficientRows, EncounterContinuationColumns);
        }
        if (_encounterContinuationFactors is null)
        {
            return null;
        }

        var actor = _actors[observerSeat];
        var activity = AiActivity(observerSeat);
        var rows = new bool[ReactionCoefficientRows];
        const int traitCount = 39;
        const int femaleOnlyViolentTrait = 18;
        const int femaleGender = 1;
        const int moodFirstRow = 40;
        const int virtueFirstRow = 49;
        const int arousedMood = 6;
        const int forcedFirstRow = 89;
        const int forcedSecondRow = 90;
        const int loverSecondRow = 95;
        const int noLoverSecondRow = 96;
        const int firstLovesBothRow = 97;
        const int firstLovesSecondRow = 98;
        const int firstLovesObserverRow = 99;
        const int firstLovesNeitherRow = 100;
        const int loveFirstRow = 101;
        const int moderateLoveFirstRow = 102;
        const int crowdRow = 107;
        for (int traitId = 0; traitId < traitCount; traitId++)
        {
            rows[1 + traitId] = actor.HasTrait(traitId) && (traitId != femaleOnlyViolentTrait || actor.Gender == femaleGender);
        }

        int observerMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? arousedMood : actor.Mood.Mode;
        rows[moodFirstRow + observerMood] = true;
        rows[virtueFirstRow + actor.Virtue] = true;
        rows[forcedFirstRow] = activity.ForcedEncounterAggressor;
        rows[forcedSecondRow] = activity.ForcedEncounterRecipient;
        rows[crowdRow] = nearby.Count >= EncounterContinuationCrowdSize;
        // 591D/5922 reads history type25 (194 = 4 + 25*10h), value1, in stored order.
        var winningEncounterContestEvent = actor.Events(EncounterContinuationEvent).FirstOrDefault(
            contestEvent => contestEvent.Payload == EncounterContinuationEventValue);
        if (winningEncounterContestEvent is { Seats.Length: >= EncounterContinuationParticipantSeatCount } &&
            _actors.TryGetValue(winningEncounterContestEvent.Seats[0], out var contestedActor) && _actors.ContainsKey(winningEncounterContestEvent.Seats[1]))
        {
            int winningActorSeat = winningEncounterContestEvent.Seats[1];
            rows[actor.HasLover(winningActorSeat) ? loverSecondRow : noLoverSecondRow] = true;
            bool lovesSecond = contestedActor.HasLover(winningActorSeat);
            bool lovesObserver = contestedActor.HasLover(observerSeat);
            int loverRow = lovesSecond ? lovesObserver ? firstLovesBothRow : firstLovesSecondRow
                : lovesObserver ? firstLovesObserverRow : firstLovesNeitherRow;
            rows[loverRow] = true;
            int love = RelationshipLevel(observerSeat, contestedActor.Seat, 0);
            rows[loveFirstRow] = love == 0;
            rows[moderateLoveFirstRow] = love == 1;
        }

        var weights = new int[EncounterContinuationColumns];
        int total = 0;
        for (int operationColumn = 0; operationColumn < weights.Length; operationColumn++)
        {
            float operationWeight = _encounterContinuationFactors[0][operationColumn];
            for (int coefficientRow = 1; coefficientRow < rows.Length; coefficientRow++)
            {
                if (rows[coefficientRow])
                {
                    operationWeight *= _encounterContinuationFactors[coefficientRow][operationColumn];
                }
            }

            weights[operationColumn] = CampusAiMath.RoundWeight(operationWeight);
            total = unchecked(total + weights[operationColumn]);
        }
        if (total == 0)
        {
            return null;
        }

        bool preventEscape = CampusSocialRules.AdditionalFlag("prevent_npc_escape");
        float filteredTotal = 0;
        int filteredCount = 0;
        for (int filteredColumn = 0; filteredColumn < weights.Length; filteredColumn++)
        {
            // 593847 compares the weight against2, rather than the selected operation.
            if (preventEscape && weights[filteredColumn] == EncounterContinuationFilteredWeight)
            {
                weights[filteredColumn] = 0;
            }

            filteredTotal += weights[filteredColumn];
            if (weights[filteredColumn] != 0)
            {
                filteredCount++;
            }
        }

        const int nativeRandomUnitBits = 0x38000100;
        bool fallback = filteredCount == 0;
        float randomTotal = fallback ? 1 : filteredTotal;
        float randomUnit = BitConverter.Int32BitsToSingle(nativeRandomUnitBits);
        float roll = draw() * randomUnit * randomTotal;
        if (fallback)
        {
            return (int)EncounterContinuationOperation.Ignore;
        }

        EncounterContinuationOperation[] operations =
        [EncounterContinuationOperation.Watch, EncounterContinuationOperation.React, EncounterContinuationOperation.Escape];
        float intervalEnd = 0;
        for (int operationColumn = 0; operationColumn < weights.Length; operationColumn++)
        {
            if (weights[operationColumn] == 0)
            {
                continue;
            }

            float intervalStart = intervalEnd;
            intervalEnd += weights[operationColumn];
            if (intervalStart <= roll && roll <= intervalEnd)
            {
                return (int)operations[operationColumn];
            }
        }

        return (int)EncounterContinuationOperation.None;
    }
}
