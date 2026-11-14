using System.Buffers.Binary;

internal sealed partial class CampusSocialState
{
    internal CampusEncounterSession? BeginEncounter(CampusEncounterRequest request, int cycleDay)
    {
        return CreateEncounterSession(request, cycleDay, null);
    }

    // 44DC90 assigns global+9C=1 before 47A170 constructs the replacement.
    internal CampusEncounterSession? BeginRestartedEncounter(CampusEncounterRequest request, int cycleDay)
    {
        return CreateEncounterSession(request, cycleDay, 1);
    }

    private CampusEncounterSession? CreateEncounterSession(CampusEncounterRequest request, int cycleDay, int? nativeFlags)
    {
        if (!TryEncounterActors(request, out var initiator, out var recipient))
        {
            return null;
        }

        var woman = initiator.Gender == 1 ? initiator : recipient;
        int risk = initiator.Gender != recipient.Gender ? woman.CycleRisk(cycleDay) : -1;
        int flags = nativeFlags ?? (request.Route switch
        {
            CampusEncounterRoute.ForcedByLovedOne => 2,
            CampusEncounterRoute.Forced => 4,
            CampusEncounterRoute.SavedAgreement => 0x800,
            _ => 0,
        });
        bool protection = initiator.Gender != recipient.Gender && UseProtection(
            initiator,
            recipient,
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

    private bool TryEncounterActors(CampusEncounterRequest request, out Actor initiator, out Actor recipient)
    {
        _actors.TryGetValue(request.InitiatorSeat, out initiator!);
        _actors.TryGetValue(request.RecipientSeat, out recipient!);

        return initiator is not null && recipient is not null && initiator != recipient;
    }

    private static bool UseProtection(
        Actor initiator,
        Actor recipient,
        int risk,
        int flags)
    {
        if (CampusSocialRules.AdditionalFlag("force_condom_enabled"))
        {
            return CampusSocialRules.AdditionalFlag("force_condom");
        }
        // 0x478C00 reads the participant other than the PC, or the first participant offscreen.
        var partner = initiator.IsPlayer ? recipient : initiator;
        if ((flags & 0x20) != 0)
        {
            return true;
        }

        if ((flags & 0x1c0) != 0)
        {
            return false;
        }

        if ((flags & 0x200) != 0)
        {
            return true;
        }

        if ((flags & 0x41f) != 0 || partner.HasTrait(36) || partner.EncounterCardFields[0x6d2] != 0 ||
            partner.EncounterCardFields[0x6d4] != 0)
        {
            return false;
        }

        return partner.HasTrait(14) || (flags & 0x800) != 0 ||
            risk == 2 && partner.Virtue >= 2 || risk == 0 && partner.Virtue >= 3;
    }

    internal bool SimulateEncounter(
        CampusEncounterRequest request,
        int cycleDay,
        IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw = null)
    {
        return SimulatePreparedEncounter(BeginEncounter(request, cycleDay), styles, draw);
    }

    internal bool SimulateRestartedEncounter(
        CampusEncounterRequest request,
        int cycleDay,
        IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw = null)
    {
        return SimulatePreparedEncounter(BeginRestartedEncounter(request, cycleDay), styles, draw);
    }

    private bool SimulatePreparedEncounter(CampusEncounterSession? session, IReadOnlyList<EncounterStyle> styles,
        Func<int>? draw)
    {
        if (session is null || styles.Count == 0)
        {
            return false;
        }

        draw ??= Draw;
        session.Simulate(styles, draw);
        RecordEncounterExit(session.Request, session, draw);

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
        if (!TryEncounterActors(request, out var initiator, out var recipient) ||
            session is not null && (session.Request != request || !session.TryFinalize()))
        {
            return;
        }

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
        ApplyCompatibility(initiator, recipient, session?.CompatibilityDelta ?? 0);
        if (session is not null && applyAftermath)
        {
            ApplyEncounterAftermath(
                initiator,
                recipient,
                session,
                draw ?? Draw);
        }
    }

    private static void ApplySnapshot(
        Actor owner,
        Actor other,
        CampusEncounterSession.Participant? state,
        CampusEncounterSession.Participant? partner,
        CampusEncounterSession? session)
    {
        owner.RecordEvent(74, 0, other.Seat);
        if (state is null || partner is null || session is null)
        {
            return;
        }

        var status = owner.Status;
        int pair = other.Seat * sizeof(int);
        if (state.Kissed)
        {
            owner.RecordEvent(4, 0, other.Seat);
        }

        if (session.ContactFlags != 0)
        {
            status.IncrementEncounterWord(0x204, 1, capped: false);
            if (status.PairEncounterCount(other.Seat) == 0)
            {
                status.IncrementEncounterWord(0x208, 1, capped: false);
            }

            if (state.FirstExperience)
            {
                status.SetEncounterPartner(0, other.EncounterName);
                owner._encounterExperience |= 1;
            }
            if (state.FirstAnalExperience)
            {
                status.SetEncounterPartner(1, other.EncounterName);
                owner._encounterExperience |= 2;
            }
            status.SetEncounterPartner(2, other.EncounterName);
            status.IncrementEncounterWord(0x2d0 + pair, 1);
            status.IncrementEncounterWord(0x334 + pair, 1);
        }
        if ((session.ContactFlags & 1) != 0)
        {
            status.IncrementEncounterWord(0x398 + pair, 1);
        }

        if ((session.ContactFlags & 2) != 0)
        {
            status.IncrementEncounterWord(0x3fc + pair, 1);
        }

        status.IncrementEncounterWord(0x460 + pair, session.ProtectionUses);
        status.IncrementEncounterWord(0x4c4 + pair, state.Climaxes + state.SharedClimaxes + partner.Climaxes);
        status.IncrementEncounterWord(0x528 + pair, state.SharedClimaxes);
        status.IncrementEncounterWord(0x58c + pair, state.Outside + state.Anal + state.Oral + state.Internal + state.Protected * 2);
        status.IncrementEncounterWord(0x654 + pair, state.Anal);
        status.IncrementEncounterWord(0x6b8 + pair, state.Oral);
        if (owner.Gender != other.Gender)
        {
            status.IncrementEncounterWord(0x5f0 + pair, state.Internal + state.Protected);
        }

        int ownFlags = ReferenceEquals(state, session.Initiator) ? 0x18 : 6;
        if ((session.RouteFlags & ownFlags) != 0)
        {
            status.SetEncounterWord(0x71c + pair, 1);
        }

        if (!session.Simulated && owner.Gender == 1 && other.IsPlayer && session.CycleRisk == 2)
        {
            status.IncrementEncounterWord(0x780 + pair, state.Internal);
            if ((session.RouteFlags & (ownFlags == 6 ? 0x18 : 6)) != 0)
            {
                status.SetEncounterWord(0x7e4 + pair, 1);
            }
        }
    }

    private void ApplyCompatibility(Actor initiator, Actor recipient, int delta)
    {
        int value = Math.Clamp(initiator.CompatibilityWith(recipient.Seat) + delta, 0, 999);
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
                int updated = Math.Clamp(old - (owner.HasLover(other.Seat) ? 0 : delta / 2), old == 0 ? 0 : 1, 999);
                owner.SetCompatibility(other.Seat, updated);
                other.SetCompatibility(owner.Seat, updated);
            }
            owner.RecordEvent(
                47,
                delta,
                owner.Seat,
                partner.Seat);
        }
    }

    internal sealed partial class Actor
    {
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
                return Card.AsSpan(RosterCard.PreviewLength(Card));
            }
        }

        internal bool EncounterCardChanged
        {
            get
            {
                return _encounterExperience != 0 || _encounterCompatibility.Count > 0;
            }
        }

        internal bool HasAnalExperience
        {
            get
            {
                return (_encounterExperience & 2) != 0 || EncounterCardFields[0x6a0] != 0;
            }
        }

        internal int EncounterPreferences
        {
            get
            {
                int mask = 0;
                var bytes = EncounterCardFields.Slice(0x6c9, 16);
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
            if ((_encounterExperience & 1) != 0)
            {
                fields[0x69f] = 1;
            }

            if ((_encounterExperience & 2) != 0)
            {
                fields[0x6a0] = 1;
            }

            foreach (var (seat, value) in _encounterCompatibility)
            {
                BinaryPrimitives.WriteInt32LittleEndian(fields[(0x6e7 + seat * sizeof(int))..], value);
            }
        }
    }
}
