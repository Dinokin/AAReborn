using System.Buffers.Binary;

internal sealed partial class CampusSocialState
{
    private const int EncounterRestartFlag = 1;
    private const int EncounterForcedByLovedOneFlag = 2;
    private const int EncounterForcedFlag = 4;
    private const int EncounterSavedAgreementFlag = 0x800;
    private const int EncounterHomeStudyFlag = 0x2000;
    private const int EncounterPlayerInvitedHomeFlag = 0x20000;
    private const int EncounterPartnerInvitedHomeFlag = 0x10000;
    private const int EncounterSkipClassFlag = 0x4000;
    private const int EncounterSkipClassSurpriseFlag = 0x8000;
    private const int EncounterGroupAction117 = (int)CampusAction.GroupEncounter;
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
        int mask = 1 << (int)preference;

        return (_actors[owner].EncounterPreferences & mask) != 0;
    }

    internal bool HasOtherCheater(int owner, int listener)
    {
        const int cheaterOpinion = 7;
        var actor = _actors[owner];

        return actor.HasOpinion(listener) && !actor.Opinion(listener, cheaterOpinion) && Enumerable.Range(0, ClassSaves.SeatCount).Any(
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

    private CampusEncounterSession? CreateEncounterSession(CampusEncounterRequest request, int cycleDay, int? nativeFlags)
    {
        if (EncounterActors(request) is not { } actors)
        {
            return null;
        }

        var initiator = actors.Initiator;
        var recipient = actors.Recipient;
        var woman = initiator.Gender == 1 ? initiator : recipient;
        int risk = initiator.Gender != recipient.Gender ? woman.CycleRisk(cycleDay) : -1;
        int flags = nativeFlags ?? (request.Route switch
        {
            CampusEncounterRoute.ForcedByLovedOne => EncounterForcedByLovedOneFlag,
            CampusEncounterRoute.Forced => EncounterForcedFlag,
            CampusEncounterRoute.SavedAgreement => EncounterSavedAgreementFlag,
            CampusEncounterRoute.Invitation => 0,
            CampusEncounterRoute.HomeStudy => EncounterHomeStudyFlag | (initiator.IsPlayer ? EncounterPlayerInvitedHomeFlag : EncounterPartnerInvitedHomeFlag),
            CampusEncounterRoute.SkipClass => EncounterSkipClassFlag,
            CampusEncounterRoute.SkipClassSurprise => EncounterSkipClassSurpriseFlag,
            _ => throw new ArgumentOutOfRangeException(nameof(request.Route)),
        });
        if (nativeFlags is null)
        {
            flags |= (int)request.ReplyFlags;
        }

        if (nativeFlags is null && request.GroupAction == EncounterGroupAction117 && (initiator.IsPlayer || recipient.IsPlayer) &&
            !CampusSocialRules.AdditionalFlag("pc_auto_mode"))
        {
            const int groupPlayerSlotOrderFlag = CampusEncounterSession.ReversedOriginalOrderFlag;
            flags |= groupPlayerSlotOrderFlag;
        }

        bool initiatorFirst = CampusEncounterSession.InitiatorComesFirst(initiator, recipient);
        var first = initiatorFirst ? initiator : recipient;
        var second = initiatorFirst ? recipient : initiator;
        bool protection = initiator.Gender != recipient.Gender && UseProtection(
            first,
            second,
            risk,
            flags);

        return new CampusEncounterSession(
            request,
            initiator,
            recipient,
            risk,
            flags,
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
        int flags)
    {
        const int requiredProtectionFlags = 0x20;
        const int rejectedProtectionFlags = 0x1c0;
        const int enabledProtectionFlags = 0x200;
        const int unprotectedRouteFlags = 0x41f;
        const int protectionExclusionTrait = 36;
        const int protectionPreferenceTrait = 14;
        const int firstProtectionExclusionOffset = 0x6d2;
        const int secondProtectionExclusionOffset = 0x6d4;
        const int firstProtectionRiskPhase = 2;
        const int secondProtectionRiskPhase = 0;
        const int firstProtectionVirtueThreshold = 2;
        const int secondProtectionVirtueThreshold = 3;
        if (CampusSocialRules.AdditionalFlag("force_condom_enabled"))
        {
            return CampusSocialRules.AdditionalFlag("force_condom");
        }
        // 0x478C00 reads the participant other than the PC, or the first participant offscreen.
        var partner = initiator.IsPlayer ? recipient : initiator;
        if ((flags & requiredProtectionFlags) != 0)
        {
            return true;
        }

        if ((flags & rejectedProtectionFlags) != 0)
        {
            return false;
        }

        if ((flags & enabledProtectionFlags) != 0)
        {
            return true;
        }

        if ((flags & unprotectedRouteFlags) != 0 || partner.HasTrait(protectionExclusionTrait) || partner.EncounterCardFields[firstProtectionExclusionOffset] != 0 ||
            partner.EncounterCardFields[secondProtectionExclusionOffset] != 0)
        {
            return false;
        }

        return partner.HasTrait(protectionPreferenceTrait) || (flags & EncounterSavedAgreementFlag) != 0 ||
            risk == firstProtectionRiskPhase && partner.Virtue >= firstProtectionVirtueThreshold || risk == secondProtectionRiskPhase && partner.Virtue >= secondProtectionVirtueThreshold;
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
        global::CampusEncounterSession? computedSession2 = BeginRestartedEncounter(request, cycleDay);

        return SimulatePreparedEncounter(
            computedSession2,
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

    private void FinalizeEncounter(
        CampusEncounterRequest request,
        CampusEncounterSession? session,
        Func<int>? draw,
        bool applyAftermath)
    {
        if (EncounterActors(request) is not { } actors ||
            session is not null && (session.Request != request || !session.TryFinalize()))
        {
            return;
        }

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

        var first = initiatorFirst ? initiator : recipient;
        var second = initiatorFirst ? recipient : initiator;
        int compatibilityDelta = session?.CompatibilityDelta ?? 0;
        ApplyCompatibility(first, second, compatibilityDelta);
        if (session is not null && applyAftermath)
        {
            global::CampusSocialState.Actor computedInitiator = initiator;
            global::CampusSocialState.Actor computedRecipient = recipient;
            global::CampusEncounterSession computedSession3 = session;
            global::System.Func<int> computedDraw = draw ?? Draw;
            ApplyEncounterAftermath(
                computedInitiator,
                computedRecipient,
                computedSession3,
                computedDraw);
        }
    }

    private static void ApplySnapshot(
        Actor owner,
        Actor other,
        CampusEncounterSession.Participant? state,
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
        const int recordedCycleRiskPhase = 2;
        owner.RecordEvent(encounterHistoryType, 0, other.Seat);
        if (state is null || partner is null || session is null)
        {
            return;
        }

        var status = owner.Status;
        int pair = other.Seat * sizeof(int);
        if (state.StoppedInPublic)
        {
            const int publicStopEvent = 50;
            owner.RecordEvent(
                publicStopEvent,
                0,
                owner.Seat,
                other.Seat);
        }
        if (state.Kissed)
        {
            owner.RecordEvent(kissHistoryType, 0, other.Seat);
        }

        if (session.ContactFlags != 0)
        {
            status.IncrementEncounterWord(encounterCountOffset, 1, capped: false);
            if (status.PairEncounterCount(other.Seat) == 0)
            {
                status.IncrementEncounterWord(firstPairCountOffset, 1, capped: false);
            }

            if (state.FirstExperience)
            {
                status.SetEncounterPartner(firstExperiencePartner, other.EncounterName);
                owner._encounterExperience |= EncounterFirstExperienceFlag;
            }
            if (state.FirstAnalExperience)
            {
                status.SetEncounterPartner(firstAnalExperiencePartner, other.EncounterName);
                owner._encounterExperience |= EncounterFirstAnalExperienceFlag;
            }
            status.SetEncounterPartner(lastEncounterPartner, other.EncounterName);
            global::CampusSocialStatus receiverStatus = status;
            int computedOffset = pairCountOffset + pair;
            receiverStatus.IncrementEncounterWord(computedOffset, 1);
            global::CampusSocialStatus receiverStatus2 = status;
            int computedOffset2 = dailyPairCountOffset + pair;
            receiverStatus2.IncrementEncounterWord(computedOffset2, 1);
        }
        if ((session.ContactFlags & firstContactFlag) != 0)
        {
            global::CampusSocialStatus receiverStatus3 = status;
            int computedOffset3 = firstContactCountOffset + pair;
            receiverStatus3.IncrementEncounterWord(computedOffset3, 1);
        }

        if ((session.ContactFlags & secondContactFlag) != 0)
        {
            global::CampusSocialStatus receiverStatus4 = status;
            int computedOffset4 = secondContactCountOffset + pair;
            receiverStatus4.IncrementEncounterWord(computedOffset4, 1);
        }

        global::CampusSocialStatus receiverStatus5 = status;
        int computedOffset5 = protectionCountOffset + pair;
        receiverStatus5.IncrementEncounterWord(computedOffset5, session.ProtectionUses);
        global::CampusSocialStatus receiverStatus6 = status;
        int computedOffset6 = climaxCountOffset + pair;
        int computedAmount = state.Climaxes + state.SharedClimaxes + partner.Climaxes;
        receiverStatus6.IncrementEncounterWord(computedOffset6, computedAmount);
        global::CampusSocialStatus receiverStatus7 = status;
        int computedOffset7 = sharedClimaxCountOffset + pair;
        receiverStatus7.IncrementEncounterWord(computedOffset7, state.SharedClimaxes);
        global::CampusSocialStatus receiverStatus8 = status;
        int computedOffset8 = finishCountOffset + pair;
        int computedAmount2 = state.Outside + state.Anal + state.Oral + state.Internal + state.Protected * protectedFinishCountMultiplier;
        receiverStatus8.IncrementEncounterWord(computedOffset8, computedAmount2);
        global::CampusSocialStatus receiverStatus9 = status;
        int computedOffset9 = analCountOffset + pair;
        receiverStatus9.IncrementEncounterWord(computedOffset9, state.Anal);
        global::CampusSocialStatus receiverStatus10 = status;
        int computedOffset10 = oralCountOffset + pair;
        receiverStatus10.IncrementEncounterWord(computedOffset10, state.Oral);
        if (owner.Gender != other.Gender)
        {
            global::CampusSocialStatus receiverStatus11 = status;
            int computedOffset11 = internalCountOffset + pair;
            int computedAmount3 = state.Internal + state.Protected;
            receiverStatus11.IncrementEncounterWord(computedOffset11, computedAmount3);
        }

        int ownFlags = !session.Simulated && owner.IsPlayer ? playerOwnershipFlags : otherOwnershipFlags;
        if ((session.RouteFlags & ownFlags) != 0)
        {
            global::CampusSocialStatus receiverStatus12 = status;
            int computedOffset12 = ownFlagOffset + pair;
            receiverStatus12.SetEncounterWord(computedOffset12, 1);
        }

        if (!session.Simulated && owner.Gender == 1 && other.IsPlayer && session.CycleRisk == recordedCycleRiskPhase)
        {
            global::CampusSocialStatus receiverStatus13 = status;
            int computedOffset13 = cycleRiskCountOffset + pair;
            receiverStatus13.IncrementEncounterWord(computedOffset13, state.Internal);
            if ((session.RouteFlags & (ownFlags == playerOwnershipFlags ? otherOwnershipFlags : playerOwnershipFlags)) != 0)
            {
                global::CampusSocialStatus receiverStatus14 = status;
                int computedOffset14 = otherFlagOffset + pair;
                receiverStatus14.SetEncounterWord(computedOffset14, 1);
            }
        }
    }

    private void ApplyCompatibility(Actor initiator, Actor recipient, int delta)
    {
        const int compatibilityHistoryType = 47;
        int previous = initiator.CompatibilityWith(recipient.Seat);
        int computedValue = previous + delta;
        int value = Math.Clamp(computedValue, 0, EncounterMaximumCompatibility);
        bool crossedThreshold = EncounterCompatibilityThresholds.Any(
            threshold => previous < threshold && value >= threshold);
        int runtimeValue = crossedThreshold ? 1 : 0;
        initiator.SetCompatibility(recipient.Seat, value);
        recipient.SetCompatibility(initiator.Seat, value);
        foreach (var (owner, partner) in new[]
        {
            (initiator, recipient),
            (recipient, initiator)
        })
        {
            // 0x4793E0 changes compatibility symmetrically, preserving nonzero values at a minimum of 1.
            foreach (var other in _actors.Values.Where(
                actor => actor != owner && actor != partner))
            {
                int old = owner.CompatibilityWith(other.Seat);
                int computedValue2 = old - (owner.HasLover(other.Seat) ? 0 : delta / EncounterOutsideCompatibilityDivisor);
                int computedMin = old == 0 ? 0 : 1;
                int updated = Math.Clamp(computedValue2, computedMin, EncounterMaximumCompatibility);
                owner.SetCompatibility(other.Seat, updated);
                other.SetCompatibility(owner.Seat, updated);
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
        RefreshOwner(first, second);
        RefreshOwner(second, first);

        void RefreshOwner(Actor owner, Actor other)
        {
            if (!owner.HasOpinion(other.Seat))
            {
                return;
            }

            var relationships = _relationships;
            var key = (owner.Seat, other.Seat);
            if (!relationships.TryGetValue(key, out var relation))
            {
                return;
            }

            const int experiencedInterestOpinion = 0x23;
            const int inexperiencedInterestOpinion = 0x24;
            bool lover = owner.HasLover(other.Seat);
            bool hasEncounters = owner.Status.PairEncounterCount(other.Seat) != 0;
            bool experiencedInterest = !lover && hasEncounters && (relation.Levels[0] != 2 || relation.Levels[1] != 2);
            bool inexperiencedInterest = !lover && !hasEncounters && relation.Levels[0] != 2 && relation.Levels[1] != 2 && relation.Counts[0] <= relation.Counts[1];
            owner.SetOpinion(other.Seat, experiencedInterestOpinion, experiencedInterest);
            owner.SetOpinion(other.Seat, inexperiencedInterestOpinion, inexperiencedInterest);
        }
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
            get;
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
                int mask = 0;
                var bytes = EncounterCardFields.Slice(SnapshotEncounterPreferenceOffset, EncounterPreferenceBytes);
                for (int index = 0; index < bytes.Length; index++)
                {
                    if (bytes[index] != 0)
                    {
                        mask |= 1 << index;
                    }
                }

                return mask;
            }
        }

        internal void SetCompatibility(int seat, int value)
        {
            if (value != CompatibilityWith(seat))
            {
                _encounterCompatibility[seat] = value;
            }
        }

        private void WriteEncounterCardFields(Span<byte> fields)
        {
            if ((_encounterExperience & EncounterFirstExperienceFlag) != 0)
            {
                fields[FirstExperienceCardOffset] = 1;
            }

            if ((_encounterExperience & EncounterFirstAnalExperienceFlag) != 0)
            {
                fields[FirstAnalExperienceCardOffset] = 1;
            }

            foreach (var (seat, value) in _encounterCompatibility)
            {
                int offset = ActorEncounterCompatibilityOffset + seat * sizeof(int);
                var target = fields[offset..];
                BinaryPrimitives.WriteInt32LittleEndian(target, value);
            }
        }
    }
}
