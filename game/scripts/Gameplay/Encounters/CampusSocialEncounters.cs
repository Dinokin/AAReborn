using System.Buffers.Binary;

internal sealed partial class CampusSocialState
{
    private const int EncounterRestartFlag = 1;
    private const int EncounterSavedAgreementFlag = 0x800;
    private const int EncounterHomeStudyFlag = 0x2000;
    private const int EncounterPlayerInvitedHomeFlag = 0x20000;
    private const int EncounterPartnerInvitedHomeFlag = 0x10000;
    private const int EncounterSkipClassFlag = 0x4000;
    private const int EncounterSkipClassSurpriseFlag = 0x8000;
    private const int GroupEncounterAction = (int)CampusAction.GroupEncounter;
    private const int EncounterMaximumCompatibility = 999;
    private const int EncounterOutsideCompatibilityDivisor = 2;
    private const int EncounterFirstExperienceFlag = 1;
    private const int EncounterFirstAnalExperienceFlag = 2;
    private static readonly int[] EncounterCompatibilityThresholds = [99, 199, 399, 699, 999];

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
            routeFlagsOverride ??= Modules?.TakeEncounterRoute();

        int routeFlags = routeFlagsOverride ?? (request.Route switch
        {
            CampusEncounterRoute.ForcedByLovedOne => CampusEncounterSession.AcceptingForcedRouteFlag,
            CampusEncounterRoute.Forced => CampusEncounterSession.UnwillingForcedRouteFlag,
            CampusEncounterRoute.SavedAgreement => EncounterSavedAgreementFlag,
            CampusEncounterRoute.Invitation => 0,
            CampusEncounterRoute.HomeStudy => EncounterHomeStudyFlag | (initiator.IsPlayer ? EncounterPlayerInvitedHomeFlag : EncounterPartnerInvitedHomeFlag),
            CampusEncounterRoute.SkipClass => EncounterSkipClassFlag,
            CampusEncounterRoute.SkipClassSurprise => EncounterSkipClassSurpriseFlag,
            _ => throw new ArgumentOutOfRangeException(nameof(request.Route)),
        });
        if (routeFlagsOverride is null)
        {
            // 0x459590 sets the receiving flags for the PC and reverses the scene order on incoming forced encounters.
            if (recipient.IsPlayer && request.Route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne && !CampusSocialRules.AdditionalFlag("pc_auto_mode"))
                routeFlags = (routeFlags << CampusEncounterSession.PlayerReceivingRouteShift) | CampusEncounterSession.ReversedOriginalOrderFlag;

            routeFlags |= (int)request.ReplyFlags;
        }

        if (routeFlagsOverride is null && request.GroupActionId == GroupEncounterAction && (initiator.IsPlayer || recipient.IsPlayer) &&
            !CampusSocialRules.AdditionalFlag("pc_auto_mode"))
        {
            const int groupPlayerSlotOrderFlag = CampusEncounterSession.ReversedOriginalOrderFlag;
            routeFlags |= groupPlayerSlotOrderFlag;
        }

        bool initiatorFirst = CampusEncounterSession.InitiatorComesFirst(initiator, recipient);
        var firstParticipant = initiatorFirst ? initiator : recipient;
        var secondParticipant = initiatorFirst ? recipient : initiator;
        bool protection = initiator.Gender != recipient.Gender && (Modules is { EncounterProtectionOverride: true } modules
            ? modules.EncounterProtection : UseProtection(firstParticipant, secondParticipant, risk, routeFlags));

        return new CampusEncounterSession(
            request,
            initiator,
            recipient,
            risk,
            routeFlags,
            protection);
    }

    private readonly record struct EncounterActorPair(Actor Initiator, Actor Recipient);

    private EncounterActorPair? EncounterActors(CampusEncounterRequest request)
    {
        _actors.TryGetValue(request.InitiatorSeat, out var initiator);
        _actors.TryGetValue(request.RecipientSeat, out var recipient);

        return initiator is not null && recipient is not null && initiator != recipient ? new(initiator, recipient) : null;
    }

    private static bool UseProtection(
        Actor initiator,
        Actor recipient,
        int risk,
        int routeFlags)
    {
        const int requiredProtectionFlags = 0x20;
        const int protectionBlockingReplyFlags = 0x1c0;
        const int requestedProtectionFlag = 0x200;
        const int unprotectedRouteFlags = 0x41f;
        const int asexualTrait = 36;
        const int seriousTrait = 14;
        const int firstProtectionExclusionOffset = 0x6d2;
        const int secondProtectionExclusionOffset = 0x6d4;
        const int dangerousCyclePhase = 2;
        const int normalCyclePhase = 0;
        const int firstProtectionVirtueThreshold = 2;
        const int secondProtectionVirtueThreshold = 3;
        if (CampusSocialRules.AdditionalFlag("force_condom_enabled"))
        {
            return CampusSocialRules.AdditionalFlag("force_condom");
        }
        // 0x478C00 reads the participant other than the PC, or the first participant offscreen.
        var partner = initiator.IsPlayer ? recipient : initiator;
        if ((routeFlags & requiredProtectionFlags) != 0)
        {
            return true;
        }

        if ((routeFlags & protectionBlockingReplyFlags) != 0)
        {
            return false;
        }

        if ((routeFlags & requestedProtectionFlag) != 0)
        {
            return true;
        }

        if ((routeFlags & unprotectedRouteFlags) != 0 || partner.HasTrait(asexualTrait) || partner.EncounterCardFields[firstProtectionExclusionOffset] != 0 ||
            partner.EncounterCardFields[secondProtectionExclusionOffset] != 0)
        {
            return false;
        }

        return partner.HasTrait(seriousTrait) || (routeFlags & EncounterSavedAgreementFlag) != 0 ||
            risk == dangerousCyclePhase && partner.Virtue >= firstProtectionVirtueThreshold || risk == normalCyclePhase && partner.Virtue >= secondProtectionVirtueThreshold;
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
        global::CampusEncounterSession? restartedSession = BeginRestartedEncounter(request, cycleDay);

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
        if (EncounterActors(session.Request) is { } actors && session.TryFinalize())
            ApplyEncounterEndSnapshot(actors, session);
    }

    private void FinalizeEncounter(
        CampusEncounterRequest request,
        CampusEncounterSession? session,
        Func<int>? draw,
        bool applyAftermath)
    {
        if (EncounterActors(request) is not { } actors || session is not null && session.Request != request)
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
        const int encounterCountOffset = 0x204;
        const int firstPairCountOffset = 0x208;
        const int pairCountOffset = 0x2d0;
        const int dailyPairCountOffset = 0x334;
        const int firstContactCountOffset = 0x398;
        const int secondContactCountOffset = 0x3fc;
        const int protectionCountOffset = 0x460;
        const int climaxCountOffset = 0x4c4;
        const int sharedClimaxCountOffset = 0x528;
        const int finishCountOffset = 0x58c;
        const int analCountOffset = 0x654;
        const int oralCountOffset = 0x6b8;
        const int internalCountOffset = 0x5f0;
        const int ownFlagOffset = 0x71c;
        const int cycleRiskCountOffset = 0x780;
        const int otherFlagOffset = 0x7e4;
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
        int pair = counterpart.Seat * sizeof(int);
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
            status.IncrementEncounterWord(encounterCountOffset, 1, capped: false);
            if (status.PairEncounterCount(counterpart.Seat) == 0)
            {
                status.IncrementEncounterWord(firstPairCountOffset, 1, capped: false);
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
            global::CampusSocialStatus pairContactStatus = status;
            int partnerContactCountOffset = pairCountOffset + pair;
            pairContactStatus.IncrementEncounterWord(partnerContactCountOffset, 1);
            global::CampusSocialStatus pairEncounterStatus = status;
            int partnerEncounterCountOffset = dailyPairCountOffset + pair;
            pairEncounterStatus.IncrementEncounterWord(partnerEncounterCountOffset, 1);
        }
        if ((session.ContactPartMask & firstContactFlag) != 0)
        {
            global::CampusSocialStatus vaginalContactStatus = status;
            int partnerVaginalContactOffset = firstContactCountOffset + pair;
            vaginalContactStatus.IncrementEncounterWord(partnerVaginalContactOffset, 1);
        }

        if ((session.ContactPartMask & secondContactFlag) != 0)
        {
            global::CampusSocialStatus analContactStatus = status;
            int partnerAnalContactOffset = secondContactCountOffset + pair;
            analContactStatus.IncrementEncounterWord(partnerAnalContactOffset, 1);
        }

        global::CampusSocialStatus protectionStatus = status;
        int partnerProtectionUseOffset = protectionCountOffset + pair;
        protectionStatus.IncrementEncounterWord(partnerProtectionUseOffset, session.ProtectionUses);
        global::CampusSocialStatus climaxStatus = status;
        int partnerClimaxOffset = climaxCountOffset + pair;
        int combinedClimaxCount = ownerState.Climaxes + ownerState.SharedClimaxes + partner.Climaxes;
        climaxStatus.IncrementEncounterWord(partnerClimaxOffset, combinedClimaxCount);
        global::CampusSocialStatus sharedClimaxStatus = status;
        int partnerSharedClimaxOffset = sharedClimaxCountOffset + pair;
        sharedClimaxStatus.IncrementEncounterWord(partnerSharedClimaxOffset, ownerState.SharedClimaxes);
        global::CampusSocialStatus finishStatus = status;
        int partnerFinishOffset = finishCountOffset + pair;
        int weightedFinishCount = ownerState.Outside + ownerState.Anal + ownerState.Oral + ownerState.Internal + ownerState.Protected * protectedFinishCountMultiplier;
        finishStatus.IncrementEncounterWord(partnerFinishOffset, weightedFinishCount);
        global::CampusSocialStatus analFinishStatus = status;
        int partnerAnalFinishOffset = analCountOffset + pair;
        analFinishStatus.IncrementEncounterWord(partnerAnalFinishOffset, ownerState.Anal);
        global::CampusSocialStatus oralFinishStatus = status;
        int partnerOralFinishOffset = oralCountOffset + pair;
        oralFinishStatus.IncrementEncounterWord(partnerOralFinishOffset, ownerState.Oral);
        if (owner.Gender != counterpart.Gender)
        {
            global::CampusSocialStatus internalFinishStatus = status;
            int partnerInternalFinishOffset = internalCountOffset + pair;
            int internalAndProtectedFinishCount = ownerState.Internal + ownerState.Protected;
            internalFinishStatus.IncrementEncounterWord(partnerInternalFinishOffset, internalAndProtectedFinishCount);
        }

        int ownerRouteMask = !session.Simulated && owner.IsPlayer ? playerOwnershipFlags : otherOwnershipFlags;
        if ((session.RouteFlags & ownerRouteMask) != 0)
        {
            global::CampusSocialStatus ownerRouteStatus = status;
            int partnerOwnerRouteFlagOffset = ownFlagOffset + pair;
            ownerRouteStatus.SetEncounterWord(partnerOwnerRouteFlagOffset, 1);
        }

        if (!session.Simulated && owner.Gender == 1 && counterpart.IsPlayer && session.CycleRisk == dangerousCyclePhase)
        {
            global::CampusSocialStatus riskyInternalFinishStatus = status;
            int partnerRiskyInternalFinishOffset = cycleRiskCountOffset + pair;
            riskyInternalFinishStatus.IncrementEncounterWord(partnerRiskyInternalFinishOffset, ownerState.Internal);
            if ((session.RouteFlags & (ownerRouteMask == playerOwnershipFlags ? otherOwnershipFlags : playerOwnershipFlags)) != 0)
            {
                global::CampusSocialStatus otherRouteStatus = status;
                int partnerOtherRouteFlagOffset = otherFlagOffset + pair;
                otherRouteStatus.SetEncounterWord(partnerOtherRouteFlagOffset, 1);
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
        private const int FirstExperienceCardOffset = 0x69f;
        private const int FirstAnalExperienceCardOffset = 0x6a0;
        private const int SnapshotEncounterPreferenceOffset = 0x6c9;
        private const int EncounterPreferenceBytes = 16;
        private const int ActorEncounterCompatibilityOffset = 0x6e7;
        private readonly Dictionary<int, int> _encounterCompatibility = new();
        internal int _encounterExperience;
        internal string EncounterName
        {
            get; set;
        }
        internal ReadOnlySpan<byte> EncounterCardFields
        {
            get
            {
                var card = Card;
                int previewLength = RosterCard.PreviewLength(Card);

                return card.AsSpan(previewLength);
            }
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
                return (_encounterExperience & EncounterFirstAnalExperienceFlag) != 0 || EncounterCardFields[FirstAnalExperienceCardOffset] != 0;
            }
        }

        internal int EncounterPreferences
        {
            get
            {
                int preferenceMask = 0;
                var preferenceBytes = EncounterCardFields.Slice(SnapshotEncounterPreferenceOffset, EncounterPreferenceBytes);
                for (int preferenceIndex = 0; preferenceIndex < preferenceBytes.Length; preferenceIndex++)
                {
                    if (preferenceBytes[preferenceIndex] != 0)
                    {
                        preferenceMask |= 1 << preferenceIndex;
                    }
                }

                return preferenceMask;
            }
        }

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
            {
                nativeCardFields[FirstExperienceCardOffset] = 1;
            }

            if ((_encounterExperience & EncounterFirstAnalExperienceFlag) != 0)
            {
                nativeCardFields[FirstAnalExperienceCardOffset] = 1;
            }

            foreach (var (seat, compatibilityScore) in _encounterCompatibility)
            {
                int compatibilityOffset = ActorEncounterCompatibilityOffset + seat * sizeof(int);
                var compatibilityBytes = nativeCardFields[compatibilityOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(compatibilityBytes, compatibilityScore);
            }
        }
    }
}
