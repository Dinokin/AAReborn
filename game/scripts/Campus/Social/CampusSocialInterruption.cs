internal sealed partial class CampusSocialState
{
    private float[][]? _interruptionResponses;
    private float[][]? _contestWeights;
    private float[][]? _contestResponse;

    internal (int Selected, int Partner) InterruptionResponses(int player, int selected, int partner)
    {
        // 0x588840 indexes the two columns of jg2_01_00_16 by four directional love levels.
        _interruptionResponses ??= ReadInterruptionTable("jg2_01_00_16.lst", 16, 2);
        int row = (HasStrongLove(selected, partner) ? 0 : 8) + (HasStrongLove(partner, selected) ? 0 : 4) +
            (HasStrongLove(selected, player) ? 0 : 2) + (HasStrongLove(partner, player) ? 0 : 1);
        if (_interruptionResponses.Length == 0)
        {
            return (1, 1);
        }

        return ((int)_interruptionResponses[row][0] + (IsNeutral(selected, player) ? 1 : 0),
            (int)_interruptionResponses[row][1] + (IsNeutral(partner, player) ? 1 : 0));
    }

    internal IEnumerable<(int Seat, int Row)> InterruptionContest(int player, int selected, int partner)
    {
        // 0x4578D0 assigns the selected NPC to answer the challenge and the other NPC to decide.
        int response = ContestResponse(player, selected, partner);
        yield return (selected, response switch
        {
            1 => 340,
            2 => 443,
            _ => 341
        });
        if (response == 0)
        {
            yield break;
        }

        yield return (selected, 342);
        int result = ContestResult(player, selected, partner);
        yield return (partner, result switch
        {
            0 or 1 => 343,
            2 => 344,
            3 => 443,
            _ => 345
        });
        int reaction = result switch
        {
            0 => 347,
            1 => 346,
            2 => 348,
            3 => 529,
            _ => 349
        };
        yield return (selected, reaction);
    }

    private int ContestResponse(int player, int selected, int partner)
    {
        // 0x58F170 builds the challenge response score from jg2_01_00_15.
        var table = _contestResponse ??= ReadInterruptionTable(
            "jg2_01_00_15.lst",
            22,
            1,
            skipIndex: true);
        if (table.Length == 0)
        {
            return 0;
        }

        int towardPartner = RelationshipLevel(selected, partner, 0);
        int towardPlayer = RelationshipLevel(selected, player, 0);
        var card = _actors[selected].EncounterCardFields;
        int disposition = Math.Min(4, (int)card[0x6c4]);
        float score = Factor(Math.Clamp(towardPartner * 3 + towardPlayer, 0, 6)) * Factor(7 + disposition) *
            Factor(HasLover(selected, partner) ? 12 : 13) *
            (HasLover(selected, player) ? Factor(14) : 1) *
            Factor(HasLover(partner, player) ? 15 : 16) *
            (selected == 24 ? Factor(17) : 1) *
            (card[0x6d6] != 0 ? Factor(18) : 1) *
            (card[0x6e5] != 0 ? Factor(19) : 1) *
            (card[0x6dc] != 0 ? Factor(20) : 1) *
            (card[0x6e6] != 0 ? Factor(21) : 1);
        int roll = Draw() % 101;
        if (score <= 0 || Math.Max(1, MathF.Floor(score + 0.5f)) < roll)
        {
            return 0;
        }

        if (score < 100 && card[0x6ed] != 0 && GetRules()?.Ignores(52, Draw()) == true)
        {
            return 2;
        }

        return 1;

        float Factor(int row)
        {
            return table[row][0];
        }
    }

    private int ContestResult(int player, int selected, int partner)
    {
        // 0x588410 and 0x58F3A0 evaluate the five possible outcomes against jg2_01_00_14.
        var weights = _contestWeights ??= ReadInterruptionTable("jg2_01_00_14.lst", 14, 5);
        if (weights.Length == 0)
        {
            return 2;
        }

        bool playerLover = HasLover(partner, player);
        bool selectedLover = HasLover(partner, selected);
        int loveDifference = RelationshipCount(partner, player, 0) - RelationshipCount(partner, selected, 0);
        var card = _actors[partner].EncounterCardFields;
        float[] scores = new float[5];
        for (int index = 0; index < scores.Length; index++)
        {
            if (IsNeutral(partner, player) && IsNeutral(partner, selected))
            {
                scores[index] = weights[0][index];
                continue;
            }
            int relation = (playerLover, selectedLover) switch
            {
                (true, true) => Math.Abs(loveDifference) > 7 ? 6 : 5,
                (false, false) => Math.Abs(loveDifference) > 3 ? 8 : 7,
                _ => (playerLover ? loveDifference : -loveDifference) switch { >= 2 => 9, < -5 => 10, _ => 11 },
            };
            scores[index] = weights[relation][index] +
                (card[0x6e5] != 0 ? weights[1][index] : 0) +
                (card[0x6d1] != 0 ? weights[2][index] : 0) +
                (card[0x6ed] != 0 ? weights[IsNeutral(player, selected) || IsNeutral(selected, player) ? 4 : 3][index] : 0) +
                (playerLover != selectedLover && card[0x6e4] != 0 ? weights[12][index] : 0);
        }

        float top = scores.Max();
        if (top == 0)
        {
            return 2;
        }

        if (scores[4] == top)
        {
            return 4;
        }

        var leaders = Enumerable.Range(0, 4)
            .Where(
                index => scores[index] == top)
            .ToArray();
        if (leaders.Length != 1)
        {
            return 2;
        }

        return leaders[0] switch
        {
            0 => loveDifference == 0 ? Draw() % 2 : loveDifference > 0 ? 0 : 1,
            1 => playerLover ? 0 : 1,
            2 => playerLover ? 1 : 0,
            _ => card[0x6ed] != 0 ? 3 : 2,
        };
    }

    private bool HasStrongLove(int owner, int target)
    {
        return RelationshipLevel(owner, target, 0) == 0;
    }

    private bool IsNeutral(int owner, int target)
    {
        return RelationshipLevel(owner, target, 0) == 2 && RelationshipLevel(owner, target, 1) == 2;
    }

    private float[][] ReadInterruptionTable(
        string name,
        int rows,
        int columns,
        bool skipIndex = false)
    {
        try
        {
            return CampusSocialRules.ReadTable(
                _read,
                name,
                rows,
                columns,
                skipIndex);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            Godot.GD.PushWarning($"Could not load the original interruption table. {error.Message}");

            return [];
        }
    }
}
