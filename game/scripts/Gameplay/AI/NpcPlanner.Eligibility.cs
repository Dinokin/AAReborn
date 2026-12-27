using System.Numerics;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private static bool IsOrdinary(int actionId) => CampusSocialState.IsEncounterConversation(actionId) ||
        actionId is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHomeWithEncounter
            or (int)CampusAction.Insult
            or (int)CampusAction.Fight
            or (int)CampusAction.AskToIgnore
            or (int)CampusAction.AskToWear
            or >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.Kiss
            or >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupBefriend
            or (int)CampusAction.TogetherForever
            or (int)CampusAction.Murder
            or (int)CampusAction.PublicSlap
            or (int)CampusAction.ResumeMeeting
            or (int)CampusAction.Stalk
            or (int)CampusAction.StalkFromAfar
            or (int)CampusAction.SpecialDoorEncounter
            or (int)CampusAction.GroupEncounter ||
        CampusSocialState.IsRequestConversation(actionId) ||
        CampusSocialState.IsForcedConversation(actionId);

    // 57E960: NoContactPC keys off candidate identity; NoContactNPC excludes
    // AutoPC actors, which have their own NoContactAutoPC switch.
    private bool MaySelectOrdinaryCandidate(int actor, int candidate, ClassData details)
    {
        bool autoActor = actor == details.PlayerSeat && AutoPlayer;

        return !(candidate == details.PlayerSeat && Setting("disable_npc_to_pc_action")) && !(!autoActor && candidate != details.PlayerSeat && Setting("disable_npc_to_npc_action")) && !(autoActor && Setting("disable_auto_pc_action"));
    }

    private static bool CanSelectAbout(int actionId, int recipient, int chosen, PlanningInputs inputs)
    {
        int actorSeat = inputs.Actor.Seat;
        CampusSocialState social = inputs.Social;

        return actionId switch
        {
            (int)CampusAction.AskToIgnore or (int)CampusAction.AskAboutSexWithSomeone => social.CanResolveConflict(actionId, actorSeat, recipient, chosen),
            (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanResolveConcernReport(actionId, actorSeat, recipient, chosen),
            _ => social.CanAttemptAbout(actionId, actorSeat, recipient, chosen)
        };
    }

    private bool CanTarget(int actionId, NpcCandidate candidate, PlanningInputs inputs)
    {
        (NpcCandidate actor, CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        int actorSeat = actor.Seat;

        return actionId switch
        {
            (int)CampusAction.ResumeMeeting or (int)CampusAction.SpecialDoorEncounter => true,
            (int)CampusAction.Stalk or (int)CampusAction.StalkFromAfar => true, //579A30 emits one-sided movement tasks, with no social response.
            (int)CampusAction.Insult => social.CanResolveConflict(actionId, actorSeat, candidate.Seat) && !social.HasAcceptedIgnoreRequest(candidate.Seat, actorSeat),
            (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear => (candidate.Seat != details.PlayerSeat || AutoPlayer) && social.CanPlanPublicCommand(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.Fight => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.RecruitToClub or (int)CampusAction.InviteOnDate or (int)CampusAction.AskToBeLovers or (int)CampusAction.BreakUp => social.CanResolveNpcRomance(actionId, actorSeat, candidate.Seat, candidate.Room),
            >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss => social.CanResolvePublicAffection(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.AskAboutSexWithSomeone or (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex => social.CanPlanConcernReport(actionId, actorSeat, candidate.Seat),
            _ when CampusSocialState.IsForcedConversation(actionId) => social.CanResolveAutomaticAlias(actionId, actorSeat, candidate.Seat),
            _ when CampusSocialState.IsRequestConversation(actionId) => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.PublicSlap => candidate.Seat == details.PlayerSeat && !AutoPlayer ? canPromptPublicSlap?.Invoke() == true && social.CanBeginManualPublicSlap(actorSeat, candidate.Seat) : social.CanResolvePublicSlap(actorSeat, candidate.Seat),
            >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke => (candidate.Seat != details.PlayerSeat || AutoPlayer) && social.CanAttempt(actionId, actorSeat, candidate.Seat),
            (int)CampusAction.TogetherForever or (int)CampusAction.Murder => social.CanPlanSpecialAttack(actionId, actorSeat, candidate.Seat, details.Weekday, period),
            (int)CampusAction.Confess => social.CanResolveRomance(actionId, actorSeat, candidate.Seat, details, candidate.Room),
            _ when CampusSocialState.IsEncounterConversation(actionId) => social.CanResolveConflict(actionId, actorSeat, candidate.Seat),
            _ => social.CanAttempt(actionId, actorSeat, candidate.Seat)
        };
    }

    private bool IsEnabled(int candidateActionId, NpcCandidate[] availableTargets, PlanningInputs inputs)
    {
        (NpcCandidate actor, CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        int actorSeat = actor.Seat;

        if (!_columns.ContainsKey(candidateActionId))
            return false;

        if (CampusGroupRules.Supports(candidateActionId))
            return !Setting("disable_everyone_actions") && (candidateActionId != (int)CampusAction.GroupEncounter || !Setting("disable_intimate_actions"));

        if (CampusSocialState.IsEncounterConversation(candidateActionId))
            return IsEncounterEnabled(candidateActionId);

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
            case (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.SkipClassWithEncounter or (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.LewdReward or (int)CampusAction.UnpromptedEncounter or (int)CampusAction.SpecialDoorEncounter:
                return !Setting("disable_sexual_acts_outside_scenes");
            case (int)CampusAction.GoodMorningKiss or (int)CampusAction.GoodbyeKiss or (int)CampusAction.UnpromptedKiss:
                bool closeContactEnabled = !Setting("disable_close_contact");
                bool departureEnabled = candidateActionId != (int)CampusAction.GoodbyeKiss || !Setting("prevent_npc_going_home");

                return closeContactEnabled && departureEnabled;
            case (int)CampusAction.TogetherForever or (int)CampusAction.Murder:
                foreach (NpcCandidate candidate in availableTargets)
                {
                    if (social.CanPlanSpecialAttack(candidateActionId, actorSeat, candidate.Seat, details.Weekday, period))
                        return true;
                }

                return false;
            case (int)CampusAction.RevealPregnancy:
                return CanPlanPregnancyReveal(actorSeat, availableTargets, social);
            case (int)CampusAction.InviteOnDate or (int)CampusAction.Confess or (int)CampusAction.ResumeMeeting or (int)CampusAction.StopFollowing or (int)CampusAction.Stalk or (int)CampusAction.StalkFromAfar:
                return true;
            case var _ when CampusSocialState.IsForcedConversation(candidateActionId):
            case var _ when CampusSocialState.IsRequestConversation(candidateActionId):
                return true;
            default:
                bool supported = CampusSocialRules.Supports(candidateActionId);
                bool isDisabledBadRumor = candidateActionId == (int)CampusAction.SpreadBadRumor && Setting("disable_insults_and_rumors");

                return supported && !isDisabledBadRumor;
        }
    }

    private static bool CanPlanPregnancyReveal(int speakerSeat, IReadOnlyList<NpcCandidate> targets, CampusSocialState social)
    {
        foreach (NpcCandidate candidate in targets)
        {
            if (social.PregnancyReveal(speakerSeat, candidate.Seat) is not null)
                return true;
        }

        return false;
    }

    private Eligibility CaptureEligibility(PlanningInputs inputs, NpcCandidate[] targets, NpcCandidate[] available)
    {
        NpcCandidate actor = inputs.Actor;
        var result = new Eligibility(CharacterAppearanceState.HasSkirt(inputs.Details.Roster[actor.Seat], schoolDay?.Outfit(actor.Seat) ?? 0));
        uint subjects = 0;

        foreach (NpcCandidate subject in inputs.Subjects ?? inputs.Candidates)
        {
            if (subject.Seat != actor.Seat && subject.Room is >= 0 and < PlannerPublicRoomCount && inputs.Details.Roster.ContainsKey(subject.Seat))
                subjects |= 1u << subject.Seat;
        }

        foreach ((int action, OriginalActionColumns columns) in _columns)
        {
            if (!IsEnabled(action, available, inputs))
                continue;

            result.Actions.Add(action);

            if (CampusGroupRules.Supports(action))
                continue;

            uint allowedTargets = 0;

            foreach (NpcCandidate candidate in targets)
            {
                if (!CanTarget(action, candidate, inputs))
                    continue;

                allowedTargets |= 1u << candidate.Seat;

                if (!columns.About.HasValue)
                    continue;

                // Topic admission distinguishes the speaker, the listener, and other roster members.
                uint topics = subjects & ~(1u << candidate.Seat);

                if (topics != 0 && !CanSelectAbout(action, candidate.Seat, BitOperations.TrailingZeroCount(topics), inputs))
                    topics = 0;

                if (columns.AboutSelf.HasValue && CanSelectAbout(action, candidate.Seat, actor.Seat, inputs))
                    topics |= 1u << actor.Seat;

                result.Topics.Add((action, candidate.Seat), topics);
            }

            result.Targets.Add(action, allowedTargets);
        }

        return result;
    }

    private NpcCandidate[] OrdinaryTargets(PlanningInputs inputs)
    {
        return inputs.Candidates.Where(CanSelect).OrderBy(candidate => candidate.Seat).ToArray();

        bool CanSelect(NpcCandidate candidate) => candidate.Seat != inputs.Actor.Seat && candidate.Room is >= 0 and < PlannerPublicRoomCount && MaySelectOrdinaryCandidate(inputs.Actor.Seat, candidate.Seat, inputs.Details) && inputs.Details.Roster.ContainsKey(candidate.Seat);
    }

    private static NpcCandidate[] FilterPursuitTargets(NpcCandidate[] targets)
    {
        return Array.Exists(targets, candidate => candidate.RequiresContactPursuit) ? Array.FindAll(targets, candidate => !candidate.RequiresContactPursuit) : targets;
    }

    internal sealed record Eligibility(bool ActorHasSkirt)
    {
        internal HashSet<int> Actions { get; } = [];
        internal Dictionary<int, uint> Targets { get; } = [];
        internal Dictionary<(int Action, int Recipient), uint> Topics { get; } = [];

        internal bool AllowsTarget(int action, int seat) => (Targets.GetValueOrDefault(action) & (1u << seat)) != 0;

        internal bool AllowsTopic(int action, int recipient, int seat) => (Topics.GetValueOrDefault((action, recipient)) & (1u << seat)) != 0;
    }
}