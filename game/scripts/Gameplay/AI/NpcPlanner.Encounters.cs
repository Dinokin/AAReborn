using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    // 0x583EF0 applies these options when building the autonomous action list.
    private bool IsEncounterEnabled(int action)
    {
        return action switch
        {
            (int)CampusAction.AskToShow => !Setting("disable_commands"),
            (int)CampusAction.ForceEncounter => !Setting("disable_commands") && !Setting("disable_sexual_acts_outside_scenes"),
            (int)CampusAction.Touch => !Setting("disable_close_contact"),
            (int)CampusAction.InviteToEncounter => !Setting("disable_intimate_actions"),
            _ => false
        };
    }

    private void EmitEncounterActionFlags(CoefficientRows coefficientRows, int action, TargetedAttempt attempt, PlanningInputs inputs)
    {
        int actorSeat = inputs.Actor.Seat;
        CampusSocialState social = inputs.Social;
        const int recentAliasCount = 3;
        const int soloEncounterWitnessHistoryType = 8;
        // The remaining stock 05_02 factors for these four actions are emitted by 0x57B1E0.
        int[] roster = attempt.Roster!;
        int virtue = social.Virtue(actorSeat);
        bool actorIsExploitable = social.HasTrait(actorSeat, 35);

        AddCoefficientRowIf(coefficientRows, 93, actorIsExploitable);

        if (virtue is 3 or 4)
        {
            int coefficientRow = 150 + virtue;

            AddCoefficientRowIf(coefficientRows, coefficientRow, true);
        }

        bool actorReceivedAcceptedReprimandToday = social.HasDailyReceived(actorSeat, (int)CampusAction.Reprimand, acceptedOnly: true);

        AddCoefficientRowIf(coefficientRows, 212, actorReceivedAcceptedReprimandToday);

        if (action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter)
        {
            bool scheming = social.HasTrait(actorSeat, 28);
            bool actorIsNotScheming = !scheming;

            AddCoefficientRowIf(coefficientRows, 208, actorIsNotScheming);
            bool schemingActorHasExploitablePeer = scheming && roster.Any(other => social.HasTrait(other, 35));

            AddCoefficientRowIf(coefficientRows, 233, schemingActorHasExploitablePeer);

            return;
        }

        int[] lovers = roster.Where(other => social.HasLover(actorSeat, other)).ToArray();
        bool strongLove = HasLoveLevel(actorSeat, social, 0);
        bool hasPeriodAcceptedTouchWithPeer = roster.Any(other => AcceptedRecently(other, (int)CampusAction.Touch));

        AddCoefficientRowIf(coefficientRows, 168, hasPeriodAcceptedTouchWithPeer);
        AddCoefficientRowIf(coefficientRows, 170, attempt.RoomPeers == 1);
        AddCoefficientRowIf(coefficientRows, 204, strongLove);
        bool matrixHasModerateLove = HasLoveLevel(actorSeat, social, 1);

        AddCoefficientRowIf(coefficientRows, 205, matrixHasModerateLove);

        if (action == (int)CampusAction.Touch)
        {
            bool hasPeriodAcceptedKissWithPeer = roster.Any(other => AcceptedRecently(other, (int)CampusAction.Kiss));

            AddCoefficientRowIf(coefficientRows, 167, hasPeriodAcceptedKissWithPeer);
            bool loverHasNoAcceptedTouchToday = lovers.Any(other => social.DailyConversation(actorSeat, other, (int)CampusAction.Touch).Acceptances == 0 && social.DailyConversation(other, actorSeat, (int)CampusAction.Touch).Acceptances == 0);

            AddCoefficientRowIf(coefficientRows, 227, loverHasNoAcceptedTouchToday);

            bool loverHasNoAcceptedPeriodAffectionOrKissAlias = lovers.Any(other =>
                !AcceptedRecently(other, (int)CampusAction.Hug) && !AcceptedRecently(other, (int)CampusAction.Kiss) && !AcceptedRecently(other, (int)CampusAction.Touch) && !AcceptedRecently(other, (int)CampusAction.RequestKiss) && !Enumerable.Range((int)CampusAction.GoodMorningKiss, recentAliasCount).Any(kissAliasActionId => social.HasRecentAction(actorSeat, other, kissAliasActionId) || social.HasRecentAction(other, actorSeat, kissAliasActionId)));

            AddCoefficientRowIf(coefficientRows, 229, loverHasNoAcceptedPeriodAffectionOrKissAlias);

            return;
        }

        bool stronglyLovedPeerRecentlyWitnessedActorSoloEncounter = roster.Any(other => social.RelationshipLevel(actorSeat, other, 0) == 0 && social.HasHistoryEvent(other, soloEncounterWitnessHistoryType, null, 1, actorSeat));

        AddCoefficientRowIf(coefficientRows, 177, stronglyLovedPeerRecentlyWitnessedActorSoloEncounter);
        bool actorSentCheatingAnnouncementToday = roster.Any(other => social.DailyConversation(actorSeat, other, (int)CampusAction.AnnounceCheating).Total != 0);

        AddCoefficientRowIf(coefficientRows, 180, actorSentCheatingAnnouncementToday);
        bool teacherHasAboveLowVirtue = actorSeat == GameSession.TeacherSeat && virtue > 1;

        AddCoefficientRowIf(coefficientRows, 210, teacherHasAboveLowVirtue);
        bool loverHasNoPairEncounterCount = lovers.Any(other => social.EncounterTargetState(actorSeat, other).PairCount == 0);

        AddCoefficientRowIf(coefficientRows, 224, loverHasNoPairEncounterCount);
        bool loverHasNoContactCount = lovers.Any(other => social.EncounterTargetState(actorSeat, other).ContactCount == 0);

        AddCoefficientRowIf(coefficientRows, 228, loverHasNoContactCount);
        bool actorIsNotAroused = attempt.MoodAxis != PlannerArousedMoodAxis;

        AddCoefficientRowIf(coefficientRows, 255, actorIsNotAroused);

        bool AcceptedRecently(int counterpartSeat, int actionId) => social.RecentAcceptances(actorSeat, counterpartSeat, actionId) != 0 || social.RecentAcceptances(counterpartSeat, actorSeat, actionId) != 0;
    }

    private static void EmitEncounterRecipientFlags(CoefficientRows coefficientRows, RecipientEvaluation evaluation, PlanningInputs inputs, int love)
    {
        const int ignoreShowWearOrForceResultHistoryType = 66;
        const int contactPartnerThreshold = 2;
        int actorSeat = inputs.Actor.Seat;
        int recipient = evaluation.Target.Seat;
        CampusSocialState social = inputs.Social;
        AddCoefficientRowIf(coefficientRows, 1, recipient == inputs.Details.PlayerSeat);
        AddCoefficientRowIf(coefficientRows, 28, !social.HasTrait(recipient, 35));

        if (evaluation.Action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter)
            foreach (CampusSocialEvent entry in social.History(actorSeat, ignoreShowWearOrForceResultHistoryType))
            {
                if (entry.Payload <= 0 || !entry.Matches(actorSeat, recipient))
                    continue;

                coefficientRows.Add(203);

                break;
            }

        if (evaluation.Action == (int)CampusAction.AskToShow)
            return;

        AddCoefficientRowIf(coefficientRows, 279, social.DailyConversation(recipient, actorSeat, (int)CampusAction.Reprimand).Acceptances != 0);

        if (evaluation.Action == (int)CampusAction.ForceEncounter)
            return;

        AddCoefficientRowIf(coefficientRows, 41, social.Virtue(actorSeat) == 2 && love > 1);

        if (evaluation.Action == (int)CampusAction.InviteToEncounter && love < 2 && social.Virtue(recipient) == 0)
        {
            var contacts = 0;

            for (var seat = 0; seat < GameSession.SeatCount; seat++)
            {
                if (social.EncounterTargetState(recipient, seat).ContactCount != 0)
                    contacts++;
            }

            AddCoefficientRowIf(coefficientRows, 257, contacts > contactPartnerThreshold);
        }
    }
}