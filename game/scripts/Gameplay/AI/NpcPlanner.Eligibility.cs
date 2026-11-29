using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private static bool CanSelectAbout(int actionId, int recipient, int chosen, PlanningInputs inputs)
    {
        int actorSeat = inputs.Actor.Seat;
        var social = inputs.Social;
        return actionId switch
        {
            (int)CampusAction.AskToIgnore or (int)CampusAction.AskAboutSexWithSomeone => social.CanResolveConflict(
            actionId,
            actorSeat,
            recipient,
            chosen),
            (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanResolveConcernReport(
            actionId,
            actorSeat,
            recipient,
            chosen),
            _ => social.CanAttemptAbout(
            actionId,
            actorSeat,
            recipient,
            chosen)
        };
    }

    private bool CanTarget(int actionId, NpcCandidate candidate, PlanningInputs inputs)
    {
        var (actor, period, details, social) = inputs;
        int actorSeat = actor.Seat;
        return actionId switch
        {
            (int)CampusAction.ResumeMeeting or (int)CampusAction.SpecialDoorEncounter => true,
            PlannerStalkAction or PlannerStalkFromAfarAction => true, //579A30 emits one-sided movement tasks, with no social response.
            (int)CampusAction.Insult => social.CanResolveConflict(actionId, actorSeat, candidate.Seat) && !social.HasFightIgnoreHistory(candidate.Seat, actorSeat),
            (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear => (candidate.Seat != details.PlayerSeat || AutoPlayer) &&
                social.CanPlanPublicCommand(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.Fight => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.RecruitToClub or (int)CampusAction.InviteOnDate or (int)CampusAction.AskToBeLovers or (int)CampusAction.BreakUp => social.CanResolveNpcRomance(
                actionId,
                actorSeat,
                candidate.Seat,
                details,
                candidate.Room),
            >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss =>
                social.CanResolvePublicAffection(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.AskAboutSexWithSomeone or (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanPlanConcernReport(actionId, actorSeat, candidate.Seat),
            PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction or PlannerStopFollowingAction => social.CanResolveAutomaticAlias(actionId, actorSeat, candidate.Seat),
            _ when CampusSocialState.IsForcedConversation(actionId) => social.CanResolveAutomaticAlias(actionId, actorSeat, candidate.Seat),
            _ when CampusSocialState.IsRequestConversation(actionId) => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.PublicSlap => candidate.Seat == details.PlayerSeat && !AutoPlayer
                ? canPromptPublicSlap?.Invoke() == true && social.CanBeginManualPublicSlap(actorSeat, candidate.Seat)
                : social.CanResolvePublicSlap(actorSeat, candidate.Seat),
            >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke => (candidate.Seat != details.PlayerSeat || AutoPlayer) && social.CanAttempt(actionId, actorSeat, candidate.Seat),
            PlannerTogetherForeverAction or PlannerMurderAction => social.CanPlanSpecialAttack(
                actionId,
                actorSeat,
                candidate.Seat,
                details.Weekday,
                period),
            PlannerPregnancyRevealAction => social.PregnancyReveal(actorSeat, candidate.Seat) is not null,
            (int)CampusAction.Confess => social.CanResolveRomance(
                actionId,
                actorSeat,
                candidate.Seat,
                details,
                candidate.Room),
            _ when CampusSocialState.IsEncounterConversation(actionId) => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
            _ => social.CanAttempt(actionId, actorSeat, candidate.Seat),
        };
    }

    private bool IsEnabled(int candidateActionId, NpcCandidate[] availableTargets, PlanningInputs inputs)
    {
        var (actor, period, details, social) = inputs;
        int actorSeat = actor.Seat;
        if (!_columns.ContainsKey(candidateActionId))
        {
            return false;
        }

        if (CampusGroupRules.Supports(candidateActionId))
        {
            return !Setting("disable_everyone_actions") &&
                (candidateActionId != (int)CampusAction.GroupEncounter || !Setting("disable_intimate_actions"));
        }

        if (CampusSocialState.IsEncounterConversation(candidateActionId))
        {
            return IsEncounterEnabled(candidateActionId);
        }

        switch (candidateActionId)
        {
            case (int)CampusAction.Insult:
                return !Setting("disable_insults_and_rumors");
            case (int)CampusAction.Fight or (int)CampusAction.PublicSlap:
                return !Setting("disable_violence");
            case (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear:
                return !Setting("disable_commands");
            case (int)CampusAction.RecruitToClub:
                return !Setting("disable_club_invitations");
            case (int)CampusAction.AskToBeLovers:
                return !Setting("disable_ask_to_be_lover");
            case (int)CampusAction.BreakUp or (int)CampusAction.ForcedBreakUp or (int)CampusAction.AnnounceCheating:
                return !Setting("disable_breakup");
            case >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug:
                return !Setting("disable_close_contact");
            case (int)CampusAction.GoHome:
                return !Setting("prevent_npc_going_home");
            case (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.SkipClassWithEncounter or (int)CampusAction.SkipClassSurpriseEncounter or
                (int)CampusAction.LewdReward or (int)CampusAction.UnpromptedEncounter or (int)CampusAction.SpecialDoorEncounter:
                return !Setting("disable_sexual_acts_outside_scenes");
            case PlannerGoodMorningKissAction or PlannerGoodbyeKissAction or PlannerUnpromptedKissAction:
                bool closeContactEnabled = !Setting("disable_close_contact");
                bool departureEnabled = candidateActionId != PlannerGoodbyeKissAction || !Setting("prevent_npc_going_home");

                return closeContactEnabled && departureEnabled;
            case PlannerTogetherForeverAction or PlannerMurderAction:
                foreach (var candidate in availableTargets)
                {
                    if (social.CanPlanSpecialAttack(
                        candidateActionId,
                        actorSeat,
                        candidate.Seat,
                        details.Weekday,
                        period))
                    {
                        return true;
                    }
                }

                return false;
            case PlannerPregnancyRevealAction:
                return CanPlanPregnancyReveal(actorSeat, availableTargets, social);
            case (int)CampusAction.InviteOnDate or (int)CampusAction.Confess or (int)CampusAction.ResumeMeeting or PlannerStopFollowingAction or PlannerStalkAction or PlannerStalkFromAfarAction:
                return true;
            case var forced when CampusSocialState.IsForcedConversation(forced):
            case var requested when CampusSocialState.IsRequestConversation(requested):
                return true;
            default:
                bool supported = social.SupportsAction(candidateActionId);
                bool isDisabledBadRumor = candidateActionId == (int)CampusAction.SpreadBadRumor && Setting("disable_insults_and_rumors");

                return supported && !isDisabledBadRumor;
        }
    }
}
