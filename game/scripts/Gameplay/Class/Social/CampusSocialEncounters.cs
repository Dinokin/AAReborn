using AAReborn.Content.Original;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterRestartFlag = 1;
    private const int ForcedEncounterRouteMask = 0x1e;
    private const int GroupEncounterAction = (int)CampusAction.GroupEncounter;
    private const int EncounterMaximumCompatibility = 999;
    private const int EncounterOutsideCompatibilityDivisor = 2;
    private const int EncounterFirstExperienceFlag = 1;
    private const int EncounterFirstAnalExperienceFlag = 2;
    private static readonly int[] EncounterCompatibilityThresholds = [99, 199, 399, 699, 999];
    private int? _pendingEncounterRoute;

    internal void SetEncounterRoute(CampusEncounterSession? rendered, int flags)
    {
        if (rendered is not null)
            rendered.RouteFlags = flags;
        else
            _pendingEncounterRoute = flags;
    }

    internal CampusEncounterRoute ScriptedEncounterRoute()
    {
        return (_pendingEncounterRoute.GetValueOrDefault() & ForcedEncounterRouteMask) != 0 ? CampusEncounterRoute.Forced : CampusEncounterRoute.Invitation;
    }

    internal int? TakeEncounterRoute()
    {
        int? pending = _pendingEncounterRoute;
        _pendingEncounterRoute = null;

        return pending;
    }

    internal bool IsEncounterInexperienced(int owner)
    {
        var actor = _actors[owner];

        return !actor.HasEncounterExperience && !actor.HasAnalExperience;
    }

    internal bool HasPriorReceivingRoute(int owner, int other)
    {
        return _actors[owner].Status.PairEncounterFlag(other);
    }

    internal bool HasEncounterPreference(int owner, CreatorPreference preference)
    {
        int preferenceMask = 1 << (int)preference;

        return (_actors[owner].EncounterPreferences & preferenceMask) != 0;
    }

    internal bool HasOtherCheater(int owner, int listener)
    {
        const int cheaterOpinion = 7;
        var actor = _actors[owner];

        return actor.HasOpinion(listener) && !actor.Opinion(listener, cheaterOpinion) && Enumerable.Range(0, GameSession.SeatCount).Any(
            seat => seat != owner && actor.Opinion(seat, cheaterOpinion));
    }

    internal CampusEncounterSession? BeginEncounter(CampusEncounterRequest request, int cycleDay)
    {
        return CreateEncounterSession(request, cycleDay, null);
    }

    // 44DC90 assigns global+9C=1 before 47A170 constructs the replacement.
    internal CampusEncounterSession? BeginRestartedEncounter(CampusEncounterRequest request, int cycleDay)
    {
        return CreateEncounterSession(request, cycleDay, EncounterRestartFlag);
    }

    private CampusEncounterSession? CreateEncounterSession(CampusEncounterRequest request, int cycleDay, int? routeFlagsOverride)
    {
        if (EncounterActors(request) is not { } actors)
        {
            return null;
        }

        var initiator = actors.Initiator;
        var recipient = actors.Recipient;
        var woman = initiator.Gender == 1 ? initiator : recipient;
        int risk = initiator.Gender != recipient.Gender ? woman.CycleRisk(cycleDay) : -1;
        if (initiator.IsPlayer || recipient.IsPlayer)
            routeFlagsOverride ??= TakeEncounterRoute();

        int routeFlags = CampusEncounterLaunch.RouteFlags(request, initiator.IsPlayer, recipient.IsPlayer, routeFlagsOverride);
        bool protection = CampusEncounterLaunch.SelectProtection(initiator, recipient, risk, new(routeFlags, ReadProtectionOverride));

        return new CampusEncounterSession(request, initiator, recipient, risk, routeFlags, protection);

        bool? ReadProtectionOverride()
        {
            return Modules is { EncounterProtectionOverride: true } modules ? modules.EncounterProtection : null;
        }
    }

    private readonly record struct EncounterActorPair(Actor Initiator, Actor Recipient);

    internal bool IsCurrentEncounter(CampusEncounterSession session)
    {
        return EncounterActors(session.Request, session) is not null;
    }

    private EncounterActorPair? EncounterActors(CampusEncounterRequest request, CampusEncounterSession? session = null)
    {
        _actors.TryGetValue(request.InitiatorSeat, out var initiator);
        _actors.TryGetValue(request.RecipientSeat, out var recipient);
        if (initiator is null || recipient is null || initiator == recipient)
            return null;

        if (session is not null && (session.Request != request || !ReferenceEquals(session.Initiator.Actor, initiator) || !ReferenceEquals(session.Recipient.Actor, recipient)))
            return null;

        return new(initiator, recipient);
    }

    internal bool SimulateEncounter(
        CampusEncounterRequest request,
        int cycleDay,
        IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw = null)
    {
        return SimulateEncounterSession(
            request,
            cycleDay,
            styles,
            draw) is not null;
    }

    internal CampusEncounterSession? SimulateEncounterSession(
        CampusEncounterRequest request,
        int cycleDay,
        IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw = null)
    {
        var session = BeginEncounter(request, cycleDay);
        bool completed = SimulatePreparedEncounter(
            session,
            styles,
            draw);

        return completed ? session : null;
    }

    internal bool SimulateRestartedEncounter(
        CampusEncounterRequest request,
        int cycleDay,
        IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw = null)
    {
        global::AAReborn.Gameplay.Encounters.CampusEncounterSession? restartedSession = BeginRestartedEncounter(request, cycleDay);

        return SimulatePreparedEncounter(
            restartedSession,
            styles,
            draw);
    }

    private bool SimulatePreparedEncounter(CampusEncounterSession? session, IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw)
    {
        if (session is null || styles.Count == 0)
        {
            return false;
        }

        draw ??= Draw;
        session.Simulate(
            styles,
            draw);
        RecordEncounterExit(
            session.Request,
            session,
            draw);

        return true;
    }

    internal void RecordEncounterExit(CampusEncounterRequest request, CampusEncounterSession? session = null,
        Func<int>? draw = null)
    {
        FinalizeEncounter(
            request,
            session,
            draw,
            applyAftermath: true);
    }

    // 4839D0 records 490CE0 snapshots and compatibility before the intervenor's
    // dialogue. 43B7B0 skips the ordinary pair aftermath when a third actor exists.
    internal void RecordInterruptedEncounterExit(CampusEncounterRequest request, CampusEncounterSession session,
        Func<int>? draw = null)
    {
        FinalizeEncounter(
            request,
            session,
            draw,
            applyAftermath: false);
    }

    internal void RecordEncounterEndSnapshot(CampusEncounterSession session)
    {
        if (EncounterActors(session.Request, session) is { } actors && session.TryFinalize())
            ApplyEncounterEndSnapshot(actors, session);
    }

    private void FinalizeEncounter(
        CampusEncounterRequest request,
        CampusEncounterSession? session,
        Func<int>? draw,
        bool applyAftermath)
    {
        if (EncounterActors(request, session) is not { } actors)
            return;

        if (session is null || session.TryFinalize())
            ApplyEncounterEndSnapshot(actors, session);

        if (session is not null && session.TryResolveAftermath() && applyAftermath)
            ApplyEncounterAftermath(actors.Initiator, actors.Recipient, session, draw ?? Draw);
    }

    private void ApplyEncounterEndSnapshot(EncounterActorPair actors, CampusEncounterSession? session)
    {
        var initiator = actors.Initiator;
        var recipient = actors.Recipient;
        // 0x490CE0 writes each directional snapshot, including event 74 on an untouched intro.
        ApplySnapshot(
            initiator,
            recipient,
            session?.Initiator,
            session?.Recipient,
            session);
        ApplySnapshot(
            recipient,
            initiator,
            session?.Recipient,
            session?.Initiator,
            session);
        bool initiatorFirst = CampusEncounterSession.InitiatorComesFirst(initiator, recipient);
        if (session?.UsesReversedCompatibilityOrder == true)
        {
            initiatorFirst = !initiatorFirst;
        }

        var firstCompatibilityActor = initiatorFirst ? initiator : recipient;
        var secondCompatibilityActor = initiatorFirst ? recipient : initiator;
        int compatibilityDelta = session?.CompatibilityDelta ?? 0;
        ApplyCompatibility(firstCompatibilityActor, secondCompatibilityActor, compatibilityDelta);
    }

    private static void ApplySnapshot(
        Actor owner,
        Actor counterpart,
        CampusEncounterSession.Participant? ownerState,
        CampusEncounterSession.Participant? partner,
        CampusEncounterSession? session)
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
        owner.RecordEvent(encounterHistoryType, 0, counterpart.Seat);
        if (ownerState is null || partner is null || session is null)
        {
            return;
        }

        var status = owner.Status;
        if (ownerState.StoppedInPublic)
        {
            const int publicStopEvent = 50;
            owner.RecordEvent(
                publicStopEvent,
                0,
                owner.Seat,
                counterpart.Seat);
        }
        if (ownerState.Kissed)
        {
            owner.RecordEvent(kissHistoryType, 0, counterpart.Seat);
        }

        if (session.ContactPartMask != 0)
        {
            status.AddEncounterCounter(EncounterCounterKind.EncounterTotal, 1, capped: false);
            if (status.PairEncounterCount(counterpart.Seat) == 0)
            {
                status.AddEncounterCounter(EncounterCounterKind.UniquePartners, 1, capped: false);
            }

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
        {
            status.AddEncounterCounter(EncounterCounterKind.VaginalContacts, 1, counterpart.Seat);
        }

        if ((session.ContactPartMask & secondContactFlag) != 0)
        {
            status.AddEncounterCounter(EncounterCounterKind.AnalContacts, 1, counterpart.Seat);
        }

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

        int ownerRouteMask = !session.Simulated && owner.IsPlayer ? playerOwnershipFlags : otherOwnershipFlags;
        if ((session.RouteFlags & ownerRouteMask) != 0)
        {
            status.SetEncounterCounter(EncounterCounterKind.OwnerRouteFlags, 1, counterpart.Seat);
        }

        if (!session.Simulated && owner.Gender == 1 && counterpart.IsPlayer && session.CycleRisk == dangerousCyclePhase)
        {
            status.AddEncounterCounter(EncounterCounterKind.RiskyInternalFinishes, ownerState.Internal, counterpart.Seat);
            if ((session.RouteFlags & (ownerRouteMask == playerOwnershipFlags ? otherOwnershipFlags : playerOwnershipFlags)) != 0)
            {
                status.SetEncounterCounter(EncounterCounterKind.OtherRouteFlags, 1, counterpart.Seat);
            }
        }
    }

    private void ApplyCompatibility(Actor initiator, Actor recipient, int delta)
    {
        const int compatibilityHistoryType = 47;
        int previousCompatibility = initiator.CompatibilityWith(recipient.Seat);
        int unclampedCompatibility = previousCompatibility + delta;
        int compatibility = Math.Clamp(unclampedCompatibility, 0, EncounterMaximumCompatibility);
        bool crossedThreshold = EncounterCompatibilityThresholds.Any(
            threshold => previousCompatibility < threshold && compatibility >= threshold);
        int runtimeValue = crossedThreshold ? 1 : 0;
        initiator.SetCompatibility(recipient.Seat, compatibility);
        recipient.SetCompatibility(initiator.Seat, compatibility);
        foreach (var (owner, partner) in new[]
        {
            (initiator, recipient),
            (recipient, initiator)
        })
        {
            // 0x4793E0 changes compatibility symmetrically, preserving nonzero values at a minimum of 1.
            foreach (var outsideActor in _actors.Values.Where(
                actor => actor != owner && actor != partner))
            {
                int old = owner.CompatibilityWith(outsideActor.Seat);
                int outsideCompatibilityBeforeClamp = old - (owner.HasLover(outsideActor.Seat) ? 0 : delta / EncounterOutsideCompatibilityDivisor);
                int minimumOutsideCompatibility = old == 0 ? 0 : 1;
                int updated = Math.Clamp(outsideCompatibilityBeforeClamp, minimumOutsideCompatibility, EncounterMaximumCompatibility);
                owner.SetCompatibility(outsideActor.Seat, updated);
                outsideActor.SetCompatibility(owner.Seat, updated);
            }
            owner.Status.RecordRuntimeEvent(
                compatibilityHistoryType,
                delta,
                runtimeValue,
                owner.Seat,
                partner.Seat);
        }
    }

    // 521660 refreshes these two encounter predicates after visible exit effects.
    private void RefreshEncounterOpinions(Actor first, Actor second)
    {
        RefreshEncounterInterestOpinion(first, second);
        RefreshEncounterInterestOpinion(second, first);
    }

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, int> _encounterCompatibility = new();
        internal int _encounterExperience;
        internal string EncounterName
        {
            get; set;
        }
        internal bool EncounterCardChanged
        {
            get
            {
                return _itemsChanged || _encounterExperience != 0 || _encounterCompatibility.Count > 0;
            }
        }

        internal bool HasAnalExperience
        {
            get
            {
                return (_encounterExperience & EncounterFirstAnalExperienceFlag) != 0 || RosterCard.ReadEncounterExperience(Card, anal: true);
            }
        }

        internal int EncounterPreferences
        {
            get
            {
                return RosterCard.ReadEncounterPreferences(Card);
            }
        }

        internal bool HasEncounterPreferenceValue(byte preference)
        {
            return RosterCard.HasEncounterPreferenceValue(Card, preference);
        }

        internal bool HasProtectionExclusion => RosterCard.ReadProtectionExclusion(Card);

        internal void SetCompatibility(int seat, int compatibilityScore)
        {
            if (compatibilityScore != CompatibilityWith(seat))
            {
                _encounterCompatibility[seat] = compatibilityScore;
            }
        }

        private void WriteEncounterCardFields(Span<byte> nativeCardFields)
        {
            if ((_encounterExperience & EncounterFirstExperienceFlag) != 0)
                RosterCard.WriteEncounterExperience(nativeCardFields, anal: false, experienced: true);

            if ((_encounterExperience & EncounterFirstAnalExperienceFlag) != 0)
                RosterCard.WriteEncounterExperience(nativeCardFields, anal: true, experienced: true);

            foreach (var (seat, compatibilityScore) in _encounterCompatibility)
                RosterCard.WriteCompatibility(nativeCardFields, seat, compatibilityScore);
        }
    }
}
