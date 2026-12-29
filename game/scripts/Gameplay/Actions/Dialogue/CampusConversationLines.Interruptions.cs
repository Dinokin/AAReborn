using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal readonly record struct CampusInterruptionReply(int SpeakerSeat, int DialogueRow, int? WinnerSeat = null)
{
    private const int ContestLossRow = 346;
    private const int ContestWinRow = 347;
    private const int ContestNeitherRow = 348;
    private const int ContestUnresolvedRow = 349;

    internal static int ContestReactionRow(CampusConversationContestResult result, int speaker, int? winner)
    {
        return result switch
        {
            CampusConversationContestResult.ApproachedParticipant or CampusConversationContestResult.Observer => speaker == winner ? ContestWinRow : ContestLossRow,
            CampusConversationContestResult.Neither => ContestNeitherRow,
            CampusConversationContestResult.Pardon => CampusConversationLines.PardonResultRow,
            CampusConversationContestResult.Unresolved => ContestUnresolvedRow,
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };
    }
}

internal sealed partial class CampusConversationLines
{
    private const int ConversationInterventionOpeningRow = 350;
    internal const int ConversationInterventionResponseRow = 351;
    private const int FightInterventionOpeningRow = 354;
    private const int FightInterventionResponseRow = 355;
    private const int PublicSlapReplyRow = 422;

    internal const int ManualContestOpeningRow = 339;
    private const int ManualContestAcceptedRow = 340;
    private const int ManualContestRefusedRow = 341;
    internal const int ManualContestChallengeRow = 342;
    private const int ManualContestChosenRow = 343;
    private const int ManualContestNeitherRow = 344;
    private const int ManualContestUnresolvedRow = 345;

    internal static int ChallengeReplyRow(CampusResponse response)
    {
        return response switch
        {
            CampusResponse.Accepted => ManualContestAcceptedRow,
            CampusResponse.Refused => ManualContestRefusedRow,
            CampusResponse.Pardon => PardonReplyRow,
            _ => throw new ArgumentOutOfRangeException(nameof(response))
        };
    }

    internal static int ContestDecisionRow(CampusConversationContestResult result)
    {
        return result switch
        {
            CampusConversationContestResult.Observer or CampusConversationContestResult.ApproachedParticipant => ManualContestChosenRow,
            CampusConversationContestResult.Neither => ManualContestNeitherRow,
            CampusConversationContestResult.Pardon => PardonReplyRow,
            CampusConversationContestResult.Unresolved => ManualContestUnresolvedRow,
            CampusConversationContestResult.ChallengeAvoided => throw new InvalidOperationException(),
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };
    }

    internal CampusConversationLine[] ManualIntervention(CampusManualIntervention task, int speaker)
    {
        bool opening = speaker == task.Observer;

        int row = (CampusAction)task.ActionId switch
        {
            CampusAction.ConversationIntervention when opening => ConversationInterventionOpeningRow,
            CampusAction.ConversationIntervention => ConversationInterventionResponseRow + (speaker == task.Selected ? task.SelectedResponse : task.OtherResponse),
            CampusAction.FightIntervention => opening ? FightInterventionOpeningRow : FightInterventionResponseRow,
            _ => throw new InvalidOperationException()
        };

        return Interruption(speaker, row);
    }

    internal CampusConversationLine[] PublicSlap(int speaker) =>
        // 460CF0 selects the original one-shot row without a menu.
        Interruption(speaker, PublicSlapReplyRow);

    internal int PublicSlapClip(int personality, byte[]? playerCard)
    {
        if (ReadPersonality(personality).ReadRow(PublicSlapReplyRow) is not { Lines.Length: > 0 } row)
            return default(CampusConversationLine).Clip;

        return ResolveHeightClip(row.Lines[0].Clip, () => playerCard);
    }

    internal static IEnumerable<CampusInterruptionReply> InterruptionContest(CampusSocialState social, int player, int selected, int partner)
    {
        // 0x4578D0 assigns the selected NPC to answer the challenge and the other NPC to decide.
        int challengeResponse = social.ContestResponse(player, selected, partner);

        int replyDialogueRow = ChallengeReplyRow(challengeResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon ? (CampusResponse)challengeResponse : CampusResponse.Refused);

        yield return new CampusInterruptionReply(selected, replyDialogueRow);

        if (challengeResponse == (int)CampusResponse.Refused)
            yield break;

        yield return new CampusInterruptionReply(selected, ManualContestChallengeRow);

        int contestResultCode = social.ContestResult(player, selected, partner);

        int resultRow = ContestDecisionRow(contestResultCode is >= 0 and <= (int)CampusConversationContestResult.Pardon ? (CampusConversationContestResult)contestResultCode : CampusConversationContestResult.Unresolved);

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
}