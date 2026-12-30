using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int EncounterMaximumCompatibility = 999;
    private const int EncounterOutsideCompatibilityDivisor = 2;

    private static readonly int[] EncounterCompatibilityThresholds =
    [
        99,
        199,
        399,
        699,
        999
    ];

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
            (initiator, recipient),
            (recipient, initiator)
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
}