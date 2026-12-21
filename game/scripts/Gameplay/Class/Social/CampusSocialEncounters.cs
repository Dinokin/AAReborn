using AAReborn.Characters.Personalities;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterRestartFlag = 1;
    private const int GroupEncounterAction = (int)CampusAction.GroupEncounter;
    private const int EncounterMaximumCompatibility = 999;
    private const int EncounterOutsideCompatibilityDivisor = 2;
    private const int EncounterFirstExperienceFlag = 1;
    private const int EncounterFirstAnalExperienceFlag = 2;
    private static readonly int[] EncounterCompatibilityThresholds = [99, 199, 399, 699, 999];

    internal bool IsEncounterInexperienced(int owner)
    {
        Actor actor = _actors[owner];

        return !actor.HasEncounterExperience && !actor.HasAnalExperience;
    }

    internal bool HasPriorReceivingRoute(int owner, int other) => _actors[owner].Status.PairEncounterFlag(other);

    internal bool HasEncounterPreference(int owner, CreatorPreference preference)
    {
        int preferenceMask = 1 << (int)preference;

        return (_actors[owner].EncounterPreferences & preferenceMask) != 0;
    }

    internal bool HasOtherCheater(int owner, int listener)
    {
        const int cheaterOpinion = 7;
        Actor actor = _actors[owner];

        return actor.HasOpinion(listener) && !actor.Opinion(listener, cheaterOpinion) && Enumerable.Range(0, GameSession.SeatCount).Any(seat => seat != owner && actor.Opinion(seat, cheaterOpinion));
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
        Actor woman = initiator.Gender == 1 ? initiator : recipient;
        int risk = initiator.Gender != recipient.Gender ? woman.CycleRisk(cycleDay) : -1;
        // DEVIATION: 44DC90 replaces the route flags with 1; preserve the module's forced flags on a restart with the same pair.
        int routeFlags = request.ModuleRoute is { } moduleRoute && moduleRoute.InitiatorId == initiator.CharacterId && moduleRoute.RecipientId == recipient.CharacterId ? moduleRoute.Flags | routeFlagsOverride.GetValueOrDefault() : CampusEncounterLaunch.RouteFlags(request, initiator.IsPlayer, recipient.IsPlayer, routeFlagsOverride);
        bool protection = request.ModuleStarted ? initiator.Gender != recipient.Gender && CampusEncounterLaunch.UseProtection(recipient, risk, routeFlags) : CampusEncounterLaunch.SelectProtection(initiator, recipient, risk, routeFlags);

        // 478B00 stores the effective protection when it prepares the encounter.
        if (initiator.Gender != recipient.Gender && Modules is { } modules)
            protection = modules.EncounterProtection(protection);

        return new CampusEncounterSession(request, initiator, recipient, risk, routeFlags, protection);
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

    private void ApplyEncounterEndSnapshot(EncounterActorPair actors, CampusEncounterSession? session)
    {
        Actor initiator = actors.Initiator;
        Actor recipient = actors.Recipient;
        // 0x490CE0 writes each directional snapshot, including event 74 on an untouched intro.
        ApplySnapshot(initiator, recipient, session?.Initiator, session?.Recipient, session);
        ApplySnapshot(recipient, initiator, session?.Recipient, session?.Initiator, session);
        bool initiatorFirst = CampusEncounterSession.InitiatorComesFirst(initiator, recipient);

        if (session?.UsesReversedCompatibilityOrder == true)
            initiatorFirst = !initiatorFirst;

        Actor firstCompatibilityActor = initiatorFirst ? initiator : recipient;
        Actor secondCompatibilityActor = initiatorFirst ? recipient : initiator;
        int compatibilityDelta = session?.CompatibilityDelta ?? 0;
        ApplyCompatibility(firstCompatibilityActor, secondCompatibilityActor, compatibilityDelta);
    }

    private static void ApplySnapshot(Actor owner, Actor counterpart, CampusEncounterSession.Participant? ownerState, CampusEncounterSession.Participant? partner, CampusEncounterSession? session)
    {
        const int encounterHistoryType = 74;
        const int kissHistoryType = 4;
        const int firstExperiencePartner = 0;
        const int firstAnalExperiencePartner = 1;
        const int lastEncounterPartner = 2;
        const int firstContactFlag = 1;
        const int secondContactFlag = 2;
        const int protectedFinishCountMultiplier = 2;
        const int playerOwnershipFlags = 6;
        const int otherOwnershipFlags = 0x18;
        const int dangerousCyclePhase = 2;
        owner.Status.RecordEvent(encounterHistoryType, 0, counterpart.Seat);

        if (ownerState is null || partner is null || session is null)
            return;

        CampusSocialStatus status = owner.Status;

        if (ownerState.StoppedInPublic)
        {
            const int publicStopEvent = 50;
            owner.Status.RecordEvent(publicStopEvent, 0, owner.Seat, counterpart.Seat);
        }

        if (ownerState.Kissed)
            owner.Status.RecordEvent(kissHistoryType, 0, counterpart.Seat);

        if (session.ContactPartMask != 0)
        {
            status.AddEncounterCounter(EncounterCounterKind.EncounterTotal, 1, capped: false);

            if (status.PairEncounterCount(counterpart.Seat) == 0)
                status.AddEncounterCounter(EncounterCounterKind.UniquePartners, 1, capped: false);

            if (ownerState.FirstExperience)
            {
                status.SetEncounterPartner(firstExperiencePartner, counterpart.EncounterName);
                owner._encounterExperience |= EncounterFirstExperienceFlag;
            }

            if (ownerState.FirstAnalExperience)
            {
                status.SetEncounterPartner(firstAnalExperiencePartner, counterpart.EncounterName);
                owner._encounterExperience |= EncounterFirstAnalExperienceFlag;
            }

            status.SetEncounterPartner(lastEncounterPartner, counterpart.EncounterName);
            status.IncrementContactActivity(counterpart.Seat);
            status.AddEncounterCounter(EncounterCounterKind.PairEncounters, 1, counterpart.Seat);
        }

        if ((session.ContactPartMask & firstContactFlag) != 0)
            status.AddEncounterCounter(EncounterCounterKind.VaginalContacts, 1, counterpart.Seat);

        if ((session.ContactPartMask & secondContactFlag) != 0)
            status.AddEncounterCounter(EncounterCounterKind.AnalContacts, 1, counterpart.Seat);

        status.AddEncounterCounter(EncounterCounterKind.ProtectionUses, session.ProtectionUses, counterpart.Seat);
        int combinedClimaxCount = ownerState.Climaxes + ownerState.SharedClimaxes + partner.Climaxes;
        status.AddEncounterCounter(EncounterCounterKind.CombinedClimaxes, combinedClimaxCount, counterpart.Seat);
        status.AddEncounterCounter(EncounterCounterKind.SharedClimaxes, ownerState.SharedClimaxes, counterpart.Seat);
        int weightedFinishCount = ownerState.Outside + ownerState.Anal + ownerState.Oral + ownerState.Internal + ownerState.Protected * protectedFinishCountMultiplier;
        status.AddEncounterCounter(EncounterCounterKind.WeightedFinishes, weightedFinishCount, counterpart.Seat);
        status.AddEncounterCounter(EncounterCounterKind.AnalFinishes, ownerState.Anal, counterpart.Seat);
        status.AddEncounterCounter(EncounterCounterKind.OralFinishes, ownerState.Oral, counterpart.Seat);

        if (owner.Gender != counterpart.Gender)
        {
            int internalAndProtectedFinishCount = ownerState.Internal + ownerState.Protected;
            status.AddEncounterCounter(EncounterCounterKind.InternalFinishes, internalAndProtectedFinishCount, counterpart.Seat);
        }

        bool ownerIsPlayer = session.Request.ModuleStarted ? owner.Seat == session.Request.InitiatorSeat : owner.IsPlayer;
        int ownerRouteMask = !session.Simulated && ownerIsPlayer ? playerOwnershipFlags : otherOwnershipFlags;

        if ((session.RouteFlags & ownerRouteMask) != 0)
            status.SetEncounterCounter(EncounterCounterKind.OwnerRouteFlags, 1, counterpart.Seat);

        bool counterpartIsPlayer = session.Request.ModuleStarted ? counterpart.Seat == session.Request.InitiatorSeat : counterpart.IsPlayer;

        if (!session.Simulated && owner.Gender == 1 && counterpartIsPlayer && session.CycleRisk == dangerousCyclePhase)
        {
            status.AddEncounterCounter(EncounterCounterKind.RiskyInternalFinishes, ownerState.Internal, counterpart.Seat);

            if ((session.RouteFlags & (ownerRouteMask == playerOwnershipFlags ? otherOwnershipFlags : playerOwnershipFlags)) != 0)
                status.SetEncounterCounter(EncounterCounterKind.OtherRouteFlags, 1, counterpart.Seat);
        }
    }

    private void ApplyCompatibility(Actor initiator, Actor recipient, int delta)
    {
        const int compatibilityHistoryType = 47;
        int previousCompatibility = initiator.CompatibilityWith(recipient.Seat);
        int unclampedCompatibility = previousCompatibility + delta;
        int compatibility = Math.Clamp(unclampedCompatibility, 0, EncounterMaximumCompatibility);
        bool crossedThreshold = EncounterCompatibilityThresholds.Any(threshold => previousCompatibility < threshold && compatibility >= threshold);
        int runtimeValue = crossedThreshold ? 1 : 0;
        initiator.SetCompatibility(recipient.Seat, compatibility);
        recipient.SetCompatibility(initiator.Seat, compatibility);

        foreach ((Actor owner, Actor partner) in new[]
        {
            (initiator, recipient), (recipient, initiator)
        })
        {
            // 0x4793E0 changes compatibility symmetrically, preserving nonzero values at a minimum of 1.
            foreach (Actor outsideActor in _actors.Values.Where(actor => actor != owner && actor != partner))
            {
                int old = owner.CompatibilityWith(outsideActor.Seat);
                int outsideCompatibilityBeforeClamp = old - (owner.HasLover(outsideActor.Seat) ? 0 : delta / EncounterOutsideCompatibilityDivisor);
                int minimumOutsideCompatibility = old == 0 ? 0 : 1;
                int updated = Math.Clamp(outsideCompatibilityBeforeClamp, minimumOutsideCompatibility, EncounterMaximumCompatibility);
                owner.SetCompatibility(outsideActor.Seat, updated);
                outsideActor.SetCompatibility(owner.Seat, updated);
            }

            owner.Status.RecordRuntimeEvent(compatibilityHistoryType, delta, runtimeValue, owner.Seat, partner.Seat);
        }
    }

    // 521660 refreshes these two encounter predicates after visible exit effects.
    private void RefreshEncounterOpinions(Actor first, Actor second)
    {
        RefreshEncounterInterestOpinion(first, second);
        RefreshEncounterInterestOpinion(second, first);
    }

    private readonly record struct EncounterActorPair(Actor Initiator, Actor Recipient);

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, int> _encounterCompatibility = new();
        internal int _encounterExperience;

        internal string EncounterName { get; set; }

        internal bool EncounterCardChanged => _itemsChanged || _encounterExperience != 0 || _encounterCompatibility.Count > 0;

        internal bool HasAnalExperience => (_encounterExperience & EncounterFirstAnalExperienceFlag) != 0 || RosterCard.ReadEncounterExperience(Card, true);

        internal int EncounterPreferences => RosterCard.ReadEncounterPreferences(Card);

        internal bool HasProtectionExclusion => RosterCard.ReadProtectionExclusion(Card);

        internal bool HasEncounterPreferenceValue(byte preference) => RosterCard.HasEncounterPreferenceValue(Card, preference);

        internal void SetCompatibility(int seat, int compatibilityScore)
        {
            int previous = CompatibilityWith(seat);

            if (compatibilityScore != previous)
            {
                _encounterCompatibility[seat] = compatibilityScore;

                if (previous >= OpinionCompatibilityMinimum != compatibilityScore >= OpinionCompatibilityMinimum)
                    InvalidateActivityOpinion(seat);
            }
        }

        private void WriteEncounterCardFields(Span<byte> nativeCardFields)
        {
            if ((_encounterExperience & EncounterFirstExperienceFlag) != 0)
                RosterCard.WriteEncounterExperience(nativeCardFields, false, true);

            if ((_encounterExperience & EncounterFirstAnalExperienceFlag) != 0)
                RosterCard.WriteEncounterExperience(nativeCardFields, true, true);

            foreach ((int seat, int compatibilityScore) in _encounterCompatibility)
                RosterCard.WriteCompatibility(nativeCardFields, seat, compatibilityScore);
        }
    }
}