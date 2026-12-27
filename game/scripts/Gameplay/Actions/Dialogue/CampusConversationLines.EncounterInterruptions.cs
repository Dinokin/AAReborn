using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed partial class CampusConversationLines
{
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
    private const int EncounterLoveAxis = 0;
    private const int EncounterLikeAxis = 1;
    private const int StrongestEncounterRelationshipLevel = 0;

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
            EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => PardonReplyRow,
            _ => PardonReplyRow
        };
    }

    internal int ReactionRow(int speakerSeat, CampusEncounterDecision decision, CampusEncounterRequest? original)
    {
        return decision.Choice switch
        {
            EncounterPartnerSelection.ApproachedParticipant or EncounterPartnerSelection.Observer when speakerSeat == decision.Winner => ReluctantWithoutLove(speakerSeat, original) ? EncounterContestReluctantWinRow : EncounterContestWinRow,
            EncounterPartnerSelection.ApproachedParticipant or EncounterPartnerSelection.Observer => ReluctantWithoutLove(speakerSeat, original) ? EncounterContestReluctantLossRow : EncounterContestLossRow,
            EncounterPartnerSelection.Neither => EncounterContestNeitherResultRow,
            EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => PardonResultRow,
            _ => PardonResultRow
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
}