using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusConversationLines
{
    private const int ConversationInterventionOpeningRow = 350;
    internal const int ConversationInterventionResponseRow = 351;
    private const int FightInterventionOpeningRow = 354;
    private const int FightInterventionResponseRow = 355;
    private const int PublicSlapReplyRow = 422;
    internal const int NpcJoinOpeningRow = 371;
    internal const int NpcJoinReplyRow = 372;
    internal const int PlayerJoinReplyRow = 373;
    internal const int PlayerJoinOtherRow = 374;
    internal const int AdditionalOutroRow = 451;
    internal const int PartnerOutroRow = 498;
    internal const int EncounterStopOpeningRow = 367;
    private const int EncounterStopNeutralRow = 368;
    private const int EncounterStopLoveRow = 369;
    private const int EncounterStopReluctantRow = 370;
    internal const int EncounterContestOpeningRow = 356;
    private const int EncounterContestTargetRow = 357;
    private const int EncounterContestReluctantTargetRow = 358;
    internal const int EncounterContestChallengeRow = 359;
    private const int EncounterContestChosenRow = 360;
    private const int EncounterContestNeitherRow = 361;
    private const int EncounterContestLossRow = 362;
    private const int EncounterContestReluctantLossRow = 363;
    private const int EncounterContestWinRow = 364;
    private const int EncounterContestReluctantWinRow = 365;
    private const int EncounterContestNeitherResultRow = 366;
    private const int EncounterContestPardonRow = 443;
    private const int EncounterContestPardonResultRow = 529;
    private const int EncounterLoveAxis = 0;
    private const int EncounterLikeAxis = 1;
    private const int StrongestEncounterRelationshipLevel = 0;
    internal const int ManualContestOpeningRow = 339;
    private const int ManualContestAcceptedRow = 340;
    private const int ManualContestRefusedRow = 341;
    internal const int ManualContestChallengeRow = 342;
    private const int ManualContestChosenRow = 343;
    private const int ManualContestNeitherRow = 344;
    private const int ManualContestUnresolvedRow = 345;

    internal EncounterPhaseScript ReadEncounterPhaseScript(int personality, int rowIndex)
    {
        byte[]? table = Assets.Instance.ReadPersonalityResource(personality, PersonalityResourceKind.Conversation);

        return ReadEncounterPhaseScript(table, rowIndex, details);
    }

    internal static int ChallengeReplyRow(CampusResponse response)
    {
        return response switch
        {
            CampusResponse.Accepted => ManualContestAcceptedRow,
            CampusResponse.Refused => ManualContestRefusedRow,
            CampusResponse.Pardon => EncounterContestPardonRow,
            _ => throw new ArgumentOutOfRangeException(nameof(response))
        };
    }

    internal static int ContestDecisionRow(CampusConversationContestResult result)
    {
        return result switch
        {
            CampusConversationContestResult.Observer or CampusConversationContestResult.ApproachedParticipant => ManualContestChosenRow,
            CampusConversationContestResult.Neither => ManualContestNeitherRow,
            CampusConversationContestResult.Pardon => EncounterContestPardonRow,
            CampusConversationContestResult.Unresolved => ManualContestUnresolvedRow,
            CampusConversationContestResult.ChallengeAvoided => throw new InvalidOperationException(),
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };
    }

    internal int StopReplyRow(int speaker, int observer, CampusEncounterRequest? original)
    {
        if (IsReluctant(speaker, original))
            return EncounterStopReluctantRow;

        bool strongRelationship = social.RelationshipLevel(speaker, observer, EncounterLoveAxis) == StrongestEncounterRelationshipLevel || social.RelationshipLevel(speaker, observer, EncounterLikeAxis) == StrongestEncounterRelationshipLevel;

        return strongRelationship ? EncounterStopLoveRow : EncounterStopNeutralRow;
    }

    internal int TargetReplyRow(int speaker, CampusEncounterRequest? original) => ReluctantWithoutLove(speaker, original) ? EncounterContestReluctantTargetRow : EncounterContestTargetRow;

    internal static int PartnerChoiceRow(EncounterPartnerSelection choice)
    {
        return choice switch
        {
            EncounterPartnerSelection.ApproachedParticipant or EncounterPartnerSelection.Observer => EncounterContestChosenRow,
            EncounterPartnerSelection.Neither => EncounterContestNeitherRow,
            EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => EncounterContestPardonRow,
            _ => EncounterContestPardonRow
        };
    }

    internal int ReactionRow(int speakerSeat, CampusEncounterDecision decision, CampusEncounterRequest? original)
    {
        return decision.Choice switch
        {
            EncounterPartnerSelection.ApproachedParticipant or EncounterPartnerSelection.Observer when speakerSeat == decision.Winner => ReluctantWithoutLove(speakerSeat, original) ? EncounterContestReluctantWinRow : EncounterContestWinRow,
            EncounterPartnerSelection.ApproachedParticipant or EncounterPartnerSelection.Observer => ReluctantWithoutLove(speakerSeat, original) ? EncounterContestReluctantLossRow : EncounterContestLossRow,
            EncounterPartnerSelection.Neither => EncounterContestNeitherResultRow,
            EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => EncounterContestPardonResultRow,
            _ => EncounterContestPardonResultRow
        };
    }

    private bool IsReluctant(int participantSeat, CampusEncounterRequest? original)
    {
        if (original is null)
            return false;

        CampusEncounterForcedParticipants forcedParticipants = original.GetForcedParticipants(details.PlayerSeat);

        return (participantSeat == original.InitiatorSeat && forcedParticipants.Initiator) || (participantSeat == original.RecipientSeat && forcedParticipants.Recipient);
    }

    private bool ReluctantWithoutLove(int participantSeat, CampusEncounterRequest? original)
    {
        if (original is null || !IsReluctant(participantSeat, original))
            return false;

        int partner = participantSeat == original.InitiatorSeat ? original.RecipientSeat : original.InitiatorSeat;

        return social.RelationshipLevel(participantSeat, partner, EncounterLoveAxis) != StrongestEncounterRelationshipLevel;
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
}