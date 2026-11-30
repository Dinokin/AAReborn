using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Content.Original;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusInterruptionResponses(int Selected, int Partner);

internal readonly record struct CampusInterruptionReply(int SpeakerSeat, int DialogueRow, int? WinnerSeat = null);

internal sealed partial class CampusSocialState
{
    private const int InterruptionResponseRows = 16;
    private const int InterruptionResponseColumns = 2;
    private const int ContestResponseRows = 22;
    private const int ContestResponseColumns = 1;
    private const int ContestWeightRows = 14;
    private const int ContestOutcomeCount = 5;
    private const int ContestOrdinaryOutcomeCount = 4;
    private const int ContestFallbackResult = 2;
    private const int ContestPriorityScoreColumn = 4;
    private const int ContestResponseRelationStride = 3;
    private const int ContestResponseMaximumRelationRow = 6;
    private const int ContestDispositionFirstRow = 7;
    private const int ContestMaximumDisposition = 4;
    private const int ContestSelectedLoverRow = 12;
    private const int ContestSelectedNonLoverRow = 13;
    private const int ContestPlayerLoverRow = 14;
    private const int ContestPartnerPlayerLoverRow = 15;
    private const int ContestPartnerPlayerNonLoverRow = 16;
    private const int ContestTeacherRow = 17;
    private const int ContestBothLoversDifferenceThreshold = 7;
    private const int ContestNeitherLoversDifferenceThreshold = 3;
    private const int ContestPreferredDifferenceMinimum = 2;
    private const int ContestOtherDifferenceMaximumExclusive = -5;
    private const int ContestWinnerCount = 2;
    private const float MinimumContestScore = 1;
    private const float ContestScoreRoundingOffset = 0.5f;
    private const int ContestJealousTrait = 11;
    private const int ContestIndecisiveTrait = 26;
    private const int ContestAbsentmindedTrait = 17;
    private const int ContestCompetitiveTrait = 27;
    private const int ContestChivalrousTrait = 6;
    private const int ContestSinglemindedTrait = 25;

    private float[][]? _interruptionResponses;
    private float[][]? _contestWeights;
    private float[][]? _contestResponse;

    internal CampusInterruptionResponses InterruptionResponses(int player, int selected, int partner)
    {
        // 0x588840 indexes the two columns of jg2_01_00_16 by four directional love levels.
        _interruptionResponses ??= ReadInterruptionTable("jg2_01_00_16.lst", InterruptionResponseRows, InterruptionResponseColumns);
        int interventionResponseRow = (HasStrongLove(selected, partner) ? 0 : 8) + (HasStrongLove(partner, selected) ? 0 : 4) +
            (HasStrongLove(selected, player) ? 0 : 2) + (HasStrongLove(partner, player) ? 0 : 1);
        if (_interruptionResponses.Length == 0)
        {
            return new(1, 1);
        }

        int selectedResponse = (int)_interruptionResponses[interventionResponseRow][0] + (IsNeutral(selected, player) ? 1 : 0);
        int partnerResponse = (int)_interruptionResponses[interventionResponseRow][1] + (IsNeutral(partner, player) ? 1 : 0);

        return new(selectedResponse, partnerResponse);
    }

    internal IEnumerable<CampusInterruptionReply> InterruptionContest(int player, int selected, int partner)
    {
        // 0x4578D0 assigns the selected NPC to answer the challenge and the other NPC to decide.
        int challengeResponse = ContestResponse(player, selected, partner);
        int replyDialogueRow = challengeResponse switch
        {
            (int)CampusResponse.Refused => 341,
            (int)CampusResponse.Accepted => 340,
            (int)CampusResponse.Pardon => 443,
            _ => 341
        };
        yield return new(selected, replyDialogueRow);
        if (challengeResponse == (int)CampusResponse.Refused)
        {
            yield break;
        }

        yield return new(selected, 342);
        int contestResultCode = ContestResult(player, selected, partner);
        int resultRow = contestResultCode switch
        {
            0 or 1 => 343,
            2 => 344,
            3 => 443,
            _ => 345
        };
        int? winner = contestResultCode switch
        {
            0 => player,
            1 => selected,
            _ => null
        };
        yield return new(partner, resultRow, winner);
        int selectedReactionDialogueRow = contestResultCode switch
        {
            0 => 347,
            1 => 346,
            2 => 348,
            3 => 529,
            _ => 349
        };
        yield return new(selected, selectedReactionDialogueRow);
    }

    private int ContestResponse(int player, int selected, int partner)
    {
        // 0x58F170 builds the challenge response score from jg2_01_00_15.
        var table = _contestResponse ??= ReadInterruptionTable(
            "jg2_01_00_15.lst",
            ContestResponseRows,
            ContestResponseColumns,
            skipIndex: true);
        if (table.Length == 0)
        {
            return 0;
        }

        int towardPartner = RelationshipLevel(selected, partner, 0);
        int towardPlayer = RelationshipLevel(selected, player, 0);
        var actor = _actors[selected];
        int selectedSociability = actor.Sociability;
        int disposition = Math.Min(ContestMaximumDisposition, selectedSociability);
        int relationIndex = towardPartner * ContestResponseRelationStride + towardPlayer;
        int relationRow = Math.Clamp(relationIndex, 0, ContestResponseMaximumRelationRow);
        float score = ChallengeResponseFactor(relationRow);
        int dispositionRow = ContestDispositionFirstRow + disposition;
        score *= ChallengeResponseFactor(dispositionRow);
        int selectedLoverRow = HasLover(selected, partner) ? ContestSelectedLoverRow : ContestSelectedNonLoverRow;
        score *= ChallengeResponseFactor(selectedLoverRow);
        score *= HasLover(selected, player) ? ChallengeResponseFactor(ContestPlayerLoverRow) : 1;
        int partnerLoverRow = HasLover(partner, player) ? ContestPartnerPlayerLoverRow : ContestPartnerPlayerNonLoverRow;
        score *= ChallengeResponseFactor(partnerLoverRow);
        score *= selected == GameSession.TeacherSeat ? ChallengeResponseFactor(ContestTeacherRow) : 1;
        score *= actor.HasTrait(ContestJealousTrait) ? ChallengeResponseFactor(18) : 1;
        score *= actor.HasTrait(ContestIndecisiveTrait) ? ChallengeResponseFactor(19) : 1;
        score *= actor.HasTrait(ContestAbsentmindedTrait) ? ChallengeResponseFactor(20) : 1;
        score *= actor.HasTrait(ContestCompetitiveTrait) ? ChallengeResponseFactor(21) : 1;
        int roll = CampusRandom.Draw() % ResponseLotterySize;
        if (score <= 0)
        {
            return (int)CampusResponse.Refused;
        }

        float roundingInput = score + ContestScoreRoundingOffset;
        float roundedScore = MathF.Floor(roundingInput);
        float minimumResponseThreshold = Math.Max(MinimumContestScore, roundedScore);
        if (minimumResponseThreshold < roll)
        {
            return (int)CampusResponse.Refused;
        }

        if (score < GuaranteedResponseChance && actor.HasTrait(PardonTraitIndex))
        {
            var rules = GetRules();
            if (rules is not null)
            {
                int ignoreDraw = CampusRandom.Draw();
                if (rules.Ignores((int)CampusAction.NeverMind, ignoreDraw))
                {
                    return (int)CampusResponse.Pardon;
                }
            }
        }

        return (int)CampusResponse.Accepted;

        float ChallengeResponseFactor(int responseRow)
        {
            return table[responseRow][0];
        }
    }

    private int ContestResult(int intervenorSeat, int selected, int partner)
    {
        // 0x588410 and 0x58F3A0 evaluate the five possible outcomes against jg2_01_00_14.
        var weights = _contestWeights ??= ReadInterruptionTable("jg2_01_00_14.lst", ContestWeightRows, ContestOutcomeCount);
        if (weights.Length == 0)
        {
            return ContestFallbackResult;
        }

        bool playerLover = HasLover(partner, intervenorSeat);
        bool selectedLover = HasLover(partner, selected);
        int loveDifference = RelationshipCount(partner, intervenorSeat, 0) - RelationshipCount(partner, selected, 0);
        var actor = _actors[partner];
        float[] scores = new float[ContestOutcomeCount];
        for (int scoreColumn = 0; scoreColumn < scores.Length; scoreColumn++)
        {
            if (IsNeutral(partner, intervenorSeat) && IsNeutral(partner, selected))
            {
                scores[scoreColumn] = weights[0][scoreColumn];
                continue;
            }
            int relation = (playerLover, selectedLover) switch
            {
                (true, true) => Math.Abs(loveDifference) > ContestBothLoversDifferenceThreshold ? 6 : 5,
                (false, false) => Math.Abs(loveDifference) > ContestNeitherLoversDifferenceThreshold ? 8 : 7,
                _ => (playerLover ? loveDifference : -loveDifference) switch { >= ContestPreferredDifferenceMinimum => 9, < ContestOtherDifferenceMaximumExclusive => 10, _ => 11 },
            };
            scores[scoreColumn] = weights[relation][scoreColumn] +
                (actor.HasTrait(ContestIndecisiveTrait) ? weights[1][scoreColumn] : 0) +
                (actor.HasTrait(ContestChivalrousTrait) ? weights[2][scoreColumn] : 0) +
                (actor.HasTrait(PardonTraitIndex) ? weights[IsNeutral(intervenorSeat, selected) || IsNeutral(selected, intervenorSeat) ? 4 : 3][scoreColumn] : 0) +
                (playerLover != selectedLover && actor.HasTrait(ContestSinglemindedTrait) ? weights[12][scoreColumn] : 0);
        }

        float top = scores.Max();
        if (top == 0)
        {
            return ContestFallbackResult;
        }

        if (scores[ContestPriorityScoreColumn] == top)
        {
            return ContestPriorityScoreColumn;
        }

        var leaders = Enumerable.Range(0, ContestOrdinaryOutcomeCount)
            .Where(
                candidateColumn => scores[candidateColumn] == top)
            .ToArray();
        if (leaders.Length != 1)
        {
            return ContestFallbackResult;
        }

        return leaders[0] switch
        {
            0 => loveDifference == 0 ? CampusRandom.Draw() % ContestWinnerCount : loveDifference > 0 ? 0 : 1,
            1 => playerLover ? 0 : 1,
            2 => playerLover ? 1 : 0,
            _ => actor.HasTrait(PardonTraitIndex) ? 3 : 2,
        };
    }

    internal bool HasStrongLove(int ownerSeat, int targetSeat)
    {
        return RelationshipLevel(ownerSeat, targetSeat, 0) == 0;
    }

    private bool IsNeutral(int ownerSeat, int targetSeat)
    {
        return RelationshipLevel(ownerSeat, targetSeat, 0) == 2 && RelationshipLevel(ownerSeat, targetSeat, 1) == 2;
    }

    private float[][] ReadInterruptionTable(
        string name,
        int rows,
        int columns,
        bool skipIndex = false)
    {
        try
        {
            return OriginalSocialTables.Read(_read, new(name, rows, columns, skipIndex));
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string loadWarningMessage = $"Could not load the original interruption table. {error.Message}";
            Godot.GD.PushWarning(loadWarningMessage);

            return [];
        }
    }
}
