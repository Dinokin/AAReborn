using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterRestartFlag = 1;
    private const int GroupEncounterAction = (int)CampusAction.GroupEncounter;

    private readonly HashSet<CampusSocialOutcome> _pendingEncounters = new(ReferenceEqualityComparer.Instance);

    internal static bool IsEncounterConversation(int action) => action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter;

    internal CampusEncounterRequest? GetEncounterRequest(CampusSocialOutcome outcome, int encounterRoom)
    {
        if (!_pendingEncounters.Remove(outcome) || !_actors.TryGetValue(outcome.InitiatorSeat, out Actor? initiator) || !_actors.TryGetValue(outcome.RecipientSeat, out Actor? recipient))
            return null;

        // 0x45BC80 finalizes the accepted conversation and consumes a matching prior agreement.
        CampusEncounterRoute route = CampusEncounterRoute.Invitation;
        bool manualPair = (initiator.IsPlayer || recipient.IsPlayer) && !GameSession.EffectiveAutoPlayer;
        bool outgoingManualInvitation = manualPair && initiator.IsPlayer && outcome.Action == (int)CampusAction.InviteToEncounter;

        if (outcome.Action == (int)CampusAction.ForceEncounter)
        {
            route = RelationshipLevel(recipient.Seat, initiator.Seat, 0) == 0 ? CampusEncounterRoute.ForcedByLovedOne : CampusEncounterRoute.Forced;
        }
        else if (outgoingManualInvitation && initiator.Status.EncounterAgreement(0, recipient.Seat) is > 0)
        {
            ConsumeEncounterAgreements(initiator.Seat, recipient.Seat);
            route = CampusEncounterRoute.SavedAgreement;
        }

        if (outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter)
            route = CampusEncounterRoute.HomeStudy;
        else if (outcome.Action == (int)CampusAction.LewdReward)
            route = CampusEncounterRoute.SavedAgreement;

        return new CampusEncounterRequest(outcome.Action, initiator.Seat, recipient.Seat, encounterRoom, route, ReplyFlags: outcome.ReplyFlags)
        {
            ModuleRoute = outcome.ModuleRoute
        };
    }

    internal CampusEncounterSession? BeginEncounter(CampusEncounterRequest request, int cycleDay) => CreateEncounterSession(request, cycleDay, null);

    internal CampusModuleEncounterRoute? BindModuleEncounterRoute(int initiator, int recipient, int flags) => ActorAt(initiator) is { } first && ActorAt(recipient) is { } second ? new CampusModuleEncounterRoute(flags, first.CharacterId, second.CharacterId) : null;

    // 44DC90 assigns global+9C=1 before 47A170 constructs the replacement.
    internal CampusEncounterSession? BeginRestartedEncounter(CampusEncounterRequest request, int cycleDay) => CreateEncounterSession(request, cycleDay, EncounterRestartFlag);

    private CampusEncounterSession? CreateEncounterSession(CampusEncounterRequest request, int cycleDay, int? routeFlagsOverride)
    {
        if (EncounterActors(request) is not { } actors)
            return null;

        Actor initiator = actors.Initiator;
        Actor recipient = actors.Recipient;
        // DEVIATION: 44DC90 replaces the route flags with 1; preserve the module's forced flags on a restart with the same pair.
        int routeFlags = request.ModuleRoute is { } moduleRoute && moduleRoute.InitiatorId == initiator.CharacterId && moduleRoute.RecipientId == recipient.CharacterId ? moduleRoute.Flags | routeFlagsOverride.GetValueOrDefault() : CampusEncounterLaunch.RouteFlags(request, initiator.IsPlayer, recipient.IsPlayer, routeFlagsOverride);
        int risk = -1;
        bool? protectionOverride = null;

        if (initiator.Gender != recipient.Gender)
        {
            risk = (initiator.Gender == 1 ? initiator : recipient).CycleRisk(cycleDay);
            protectionOverride = Modules?.EncounterProtectionOverride;

            if (!protectionOverride.HasValue && CampusSocialRules.AdditionalFlag("force_condom_enabled"))
                protectionOverride = CampusSocialRules.AdditionalFlag("force_condom");
        }

        return new CampusEncounterSession(request, initiator, recipient, new EncounterConditions(risk, routeFlags, protectionOverride));
    }

    internal bool IsCurrentEncounter(CampusEncounterSession session) => EncounterActors(session.Request, session) is not null;

    private EncounterActorPair? EncounterActors(CampusEncounterRequest request, CampusEncounterSession? session = null)
    {
        _actors.TryGetValue(request.InitiatorSeat, out Actor? initiator);
        _actors.TryGetValue(request.RecipientSeat, out Actor? recipient);

        if (initiator is null || recipient is null || initiator == recipient)
            return null;

        if (session is not null && (session.Request != request || !ReferenceEquals(session.Initiator.Actor, initiator) || !ReferenceEquals(session.Recipient.Actor, recipient)))
            return null;

        return new EncounterActorPair(initiator, recipient);
    }

    internal CampusEncounterSession? SimulateEncounterSession(CampusEncounterRequest request, int cycleDay, IReadOnlyList<EncounterStyle> styles, Func<int>? draw = null)
    {
        CampusEncounterSession? session = BeginEncounter(request, cycleDay);

        if (session is null || styles.Count == 0)
            return null;

        SimulatePreparedEncounter(session, styles, draw);

        return session;
    }

    internal void SimulatePreparedEncounter(CampusEncounterSession session, IReadOnlyList<EncounterStyle> styles, Func<int>? draw = null)
    {
        draw ??= CampusRandom.Draw;
        session.Simulate(styles, draw);
        RecordEncounterExit(session.Request, session, draw);
    }

    internal void RecordEncounterExit(CampusEncounterRequest request, CampusEncounterSession? session = null, Func<int>? draw = null)
    {
        FinalizeEncounter(request, session, draw, true);
    }

    // 4839D0 records 490CE0 snapshots and compatibility before the intervenor's
    // dialogue. 43B7B0 skips the ordinary pair aftermath when a third actor exists.
    internal void RecordInterruptedEncounterExit(CampusEncounterSession session)
    {
        FinalizeEncounter(session.Request, session, null, false);
    }

    internal void RecordEncounterEndSnapshot(CampusEncounterSession session)
    {
        if (EncounterActors(session.Request, session) is { } actors && session.TryFinalize())
            ApplyEncounterEndSnapshot(actors, session);
    }

    private void FinalizeEncounter(CampusEncounterRequest request, CampusEncounterSession? session, Func<int>? draw, bool applyAftermath)
    {
        if (EncounterActors(request, session) is not { } actors)
            return;

        if (session is null || session.TryFinalize())
            ApplyEncounterEndSnapshot(actors, session);

        if (session is not null && session.TryResolveAftermath() && applyAftermath)
            ApplyEncounterAftermath(actors.Initiator, actors.Recipient, session, draw ?? CampusRandom.Draw);
    }

    // 521660 refreshes these two encounter predicates after visible exit effects.
    private void RefreshEncounterOpinions(Actor first, Actor second)
    {
        RefreshEncounterInterestOpinion(first, second);
        RefreshEncounterInterestOpinion(second, first);
    }

    private readonly record struct EncounterActorPair(Actor Initiator, Actor Recipient);
}