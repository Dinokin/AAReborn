using System.Numerics;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusInterruptionResponses(int Selected, int Partner);

internal readonly record struct CampusInterruptionReply(int SpeakerSeat, int DialogueRow, int? WinnerSeat = null)
{
    private const int ContestLossRow = 346;
    private const int ContestWinRow = 347;
    private const int ContestNeitherRow = 348;
    private const int ContestUnresolvedRow = 349;
    private const int ContestPardonRow = 529;

    internal static int ContestReactionRow(CampusConversationContestResult result, int speaker, int? winner)
    {
        return result switch
        {
            CampusConversationContestResult.ApproachedParticipant or CampusConversationContestResult.Observer => speaker == winner ? ContestWinRow : ContestLossRow,
            CampusConversationContestResult.Neither => ContestNeitherRow,
            CampusConversationContestResult.Pardon => ContestPardonRow,
            CampusConversationContestResult.Unresolved => ContestUnresolvedRow,
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };
    }
}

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
    private float[][]? _contestResponse;
    private float[][]? _contestWeights;

    private float[][]? _interruptionResponses;

    internal CampusInterruptionResponses InterruptionResponses(int player, int selected, int partner)
    {
        // 0x588840 indexes the two columns of jg2_01_00_16 by four directional love levels.
        _interruptionResponses ??= ReadInterruptionTable("jg2_01_00_16.lst", InterruptionResponseRows, InterruptionResponseColumns);
        int interventionResponseRow = (HasStrongLove(selected, partner) ? 0 : 8) + (HasStrongLove(partner, selected) ? 0 : 4) + (HasStrongLove(selected, player) ? 0 : 2) + (HasStrongLove(partner, player) ? 0 : 1);

        if (_interruptionResponses.Length == 0)
            return new CampusInterruptionResponses(1, 1);

        int selectedResponse = (int)_interruptionResponses[interventionResponseRow][0] + (IsNeutral(selected, player) ? 1 : 0);
        int partnerResponse = (int)_interruptionResponses[interventionResponseRow][1] + (IsNeutral(partner, player) ? 1 : 0);

        return new CampusInterruptionResponses(selectedResponse, partnerResponse);
    }

    internal IEnumerable<CampusInterruptionReply> InterruptionContest(int player, int selected, int partner)
    {
        // 0x4578D0 assigns the selected NPC to answer the challenge and the other NPC to decide.
        int challengeResponse = ContestResponse(player, selected, partner);

        int replyDialogueRow = CampusConversationLines.ChallengeReplyRow(challengeResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon ? (CampusResponse)challengeResponse : CampusResponse.Refused);

        yield return new CampusInterruptionReply(selected, replyDialogueRow);

        if (challengeResponse == (int)CampusResponse.Refused)
            yield break;

        yield return new CampusInterruptionReply(selected, CampusConversationLines.ManualContestChallengeRow);

        int contestResultCode = ContestResult(player, selected, partner);

        int resultRow = CampusConversationLines.ContestDecisionRow(contestResultCode is >= 0 and <= (int)CampusConversationContestResult.Pardon ? (CampusConversationContestResult)contestResultCode : CampusConversationContestResult.Unresolved);

        int? winner = contestResultCode switch
        {
            0 => player,
            1 => selected,
            _ => null
        };

        yield return new CampusInterruptionReply(partner, resultRow, winner);

        int selectedReactionDialogueRow = CampusInterruptionReply.ContestReactionRow((CampusConversationContestResult)contestResultCode, selected, winner);

        yield return new CampusInterruptionReply(selected, selectedReactionDialogueRow);
    }

    private int ContestResponse(int player, int selected, int partner)
    {
        // 0x58F170 builds the challenge response score from jg2_01_00_15.
        float[][] table = _contestResponse ??= ReadInterruptionTable("jg2_01_00_15.lst", ContestResponseRows, ContestResponseColumns, true);

        if (table.Length == 0)
            return 0;

        int towardPartner = RelationshipLevel(selected, partner, 0);
        int towardPlayer = RelationshipLevel(selected, player, 0);
        Actor actor = _actors[selected];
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
            return (int)CampusResponse.Refused;

        float roundingInput = score + ContestScoreRoundingOffset;
        float roundedScore = MathF.Floor(roundingInput);
        float minimumResponseThreshold = Math.Max(MinimumContestScore, roundedScore);

        if (minimumResponseThreshold < roll)
            return (int)CampusResponse.Refused;

        if (score < GuaranteedResponseChance && actor.HasTrait(PardonTraitIndex))
        {
            CampusSocialRules? rules = GetRules();

            if (rules is not null)
            {
                int ignoreDraw = CampusRandom.Draw();

                if (rules.Ignores((int)CampusAction.NeverMind, ignoreDraw))
                    return (int)CampusResponse.Pardon;
            }
        }

        return (int)CampusResponse.Accepted;

        float ChallengeResponseFactor(int responseRow) => table[responseRow][0];
    }

    // 44D210 uses the same 588410 / jg2_01_00_14 evaluator as ordinary three-way contests.
    // Its first role is the NPC intervenor, not always PC.
    internal int ContestResult(int intervenorSeat, int selected, int partner)
    {
        // 0x588410 and 0x58F3A0 evaluate the five possible outcomes against jg2_01_00_14.
        float[][] weights = _contestWeights ??= ReadInterruptionTable("jg2_01_00_14.lst", ContestWeightRows, ContestOutcomeCount);

        if (weights.Length == 0)
            return ContestFallbackResult;

        bool playerLover = HasLover(partner, intervenorSeat);
        bool selectedLover = HasLover(partner, selected);
        int loveDifference = RelationshipCount(partner, intervenorSeat, 0) - RelationshipCount(partner, selected, 0);
        Actor actor = _actors[partner];
        var scores = new float[ContestOutcomeCount];

        if (IsNeutral(partner, intervenorSeat) && IsNeutral(partner, selected))
        {
            Array.Copy(weights[0], scores, scores.Length);
        }
        else
        {
            int relationRow = ContestPreferenceRow(playerLover, selectedLover, loveDifference);
            bool indecisive = actor.HasTrait(ContestIndecisiveTrait);
            bool chivalrous = actor.HasTrait(ContestChivalrousTrait);
            int pardonRow = actor.HasTrait(PardonTraitIndex) ? IsNeutral(intervenorSeat, selected) || IsNeutral(selected, intervenorSeat) ? 4 : 3 : -1;
            bool singleminded = playerLover != selectedLover && actor.HasTrait(ContestSinglemindedTrait);

            for (var column = 0; column < scores.Length; column++)
                scores[column] = weights[relationRow][column] + (indecisive ? weights[1][column] : 0) + (chivalrous ? weights[2][column] : 0) + (pardonRow >= 0 ? weights[pardonRow][column] : 0) + (singleminded ? weights[12][column] : 0);
        }

        float top = scores.Max();

        if (top == 0)
            return ContestFallbackResult;

        if (scores[ContestPriorityScoreColumn] == top)
            return ContestPriorityScoreColumn;

        int leader = UniqueContestLeader(scores, top);

        if (leader < 0)
            return ContestFallbackResult;

        return leader switch
        {
            0 => loveDifference == 0 ? CampusRandom.Draw() % ContestWinnerCount : loveDifference > 0 ? 0 : 1,
            1 => playerLover ? 0 : 1,
            2 => playerLover ? 1 : 0,
            _ => actor.HasTrait(PardonTraitIndex) ? 3 : 2
        };
    }

    private static int UniqueContestLeader<T>(ReadOnlySpan<T> scores, T top) where T : IEqualityOperators<T, T, bool>
    {
        int leader = -1;

        for (var column = 0; column < ContestOrdinaryOutcomeCount; column++)
        {
            if (scores[column] != top)
                continue;

            if (leader >= 0)
                return -1;

            leader = column;
        }

        return leader;
    }

    private static int ContestPreferenceRow(bool firstLover, bool secondLover, int difference)
    {
        return (firstLover, secondLover) switch
        {
            (true, true) => Math.Abs(difference) > ContestBothLoversDifferenceThreshold ? 6 : 5,
            (false, false) => Math.Abs(difference) > ContestNeitherLoversDifferenceThreshold ? 8 : 7,
            _ => (firstLover ? difference : -difference) switch
            {
                >= ContestPreferredDifferenceMinimum => 9,
                < ContestOtherDifferenceMaximumExclusive => 10,
                _ => 11
            }
        };
    }

    internal bool HasStrongLove(int ownerSeat, int targetSeat) => RelationshipLevel(ownerSeat, targetSeat, 0) == 0;

    private bool IsNeutral(int ownerSeat, int targetSeat) => RelationshipLevel(ownerSeat, targetSeat, 0) == 2 && RelationshipLevel(ownerSeat, targetSeat, 1) == 2;

    private float[][] ReadInterruptionTable(string name, int rows, int columns, bool skipIndex = false)
    {
        try
        {
            return OriginalSocialTables.Read(_read, new OriginalCoefficientTableLayout(name, rows, columns, skipIndex));
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var loadWarningMessage = $"Could not load the original interruption table. {error.Message}";
            Assets.Log?.Warn(loadWarningMessage);

            return [];
        }
    }
}