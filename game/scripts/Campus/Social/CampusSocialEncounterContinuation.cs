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
    private const int EncounterContinuationEventSeats = 2;
    private const int EncounterContinuationFilteredWeight = 2;
    private const int EncounterContinuationCrowdSize = 3;
    private float[][]? _encounterContinuationFactors;
    private bool _loadedEncounterContinuationFactors;

    internal int? SelectEncounterContinuationReaction(
        int seat,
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

        var actor = _actors[seat];
        var activity = AiActivity(seat);
        var rows = new bool[ReactionCoefficientRows];
        const int traitCount = 39;
        const int femaleTrait = 18;
        const int femaleGender = 1;
        const int moodFirstRow = 40;
        const int virtueFirstRow = 49;
        const int everyoneMood = 6;
        const int forcedFirstRow = 89;
        const int forcedSecondRow = 90;
        const int loverSecondRow = 95;
        const int noLoverSecondRow = 96;
        const int firstLovesBothRow = 97;
        const int firstLovesSecondRow = 98;
        const int firstLovesObserverRow = 99;
        const int firstLovesNeitherRow = 100;
        const int loveFirstRow = 101;
        const int likeFirstRow = 102;
        const int crowdRow = 107;
        for (int trait = 0; trait < traitCount; trait++)
        {
            rows[1 + trait] = actor.HasTrait(trait) && (trait != femaleTrait || actor.Gender == femaleGender);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? everyoneMood : actor.Mood.Mode;
        rows[moodFirstRow + mood] = true;
        rows[virtueFirstRow + actor.Virtue] = true;
        rows[forcedFirstRow] = activity.Flag2D;
        rows[forcedSecondRow] = activity.Flag2E;
        rows[crowdRow] = nearby.Count >= EncounterContinuationCrowdSize;
        // 591D/5922 reads history type25 (194 = 4 + 25*10h), value1, in stored order.
        var previous = actor.Events(EncounterContinuationEvent).FirstOrDefault(
            entry => entry.Value == EncounterContinuationEventValue);
        if (previous is { Seats.Length: >= EncounterContinuationEventSeats } &&
            _actors.TryGetValue(previous.Seats[0], out var first) && _actors.ContainsKey(previous.Seats[1]))
        {
            int second = previous.Seats[1];
            rows[actor.HasLover(second) ? loverSecondRow : noLoverSecondRow] = true;
            bool lovesSecond = first.HasLover(second);
            bool lovesObserver = first.HasLover(seat);
            int loverRow = lovesSecond ? lovesObserver ? firstLovesBothRow : firstLovesSecondRow
                : lovesObserver ? firstLovesObserverRow : firstLovesNeitherRow;
            rows[loverRow] = true;
            int love = RelationshipLevel(seat, first.Seat, 0);
            rows[loveFirstRow] = love == 0;
            rows[likeFirstRow] = love == 1;
        }

        var weights = new int[EncounterContinuationColumns];
        int total = 0;
        for (int column = 0; column < weights.Length; column++)
        {
            float value = _encounterContinuationFactors[0][column];
            for (int row = 1; row < rows.Length; row++)
            {
                if (rows[row])
                {
                    value *= _encounterContinuationFactors[row][column];
                }
            }

            weights[column] = CampusAiMath.RoundWeight(value);
            total = unchecked(total + weights[column]);
        }
        if (total == 0)
        {
            return null;
        }

        bool preventEscape = CampusSocialRules.AdditionalFlag("prevent_npc_escape");
        float filteredTotal = 0;
        int filteredCount = 0;
        for (int column = 0; column < weights.Length; column++)
        {
            // 593847 compares the weight against2, rather than the selected operation.
            if (preventEscape && weights[column] == EncounterContinuationFilteredWeight)
            {
                weights[column] = 0;
            }

            filteredTotal += weights[column];
            if (weights[column] != 0)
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
        float end = 0;
        for (int column = 0; column < weights.Length; column++)
        {
            if (weights[column] == 0)
            {
                continue;
            }

            float start = end;
            end += weights[column];
            if (start <= roll && roll <= end)
            {
                return (int)operations[column];
            }
        }

        return (int)EncounterContinuationOperation.None;
    }
}
