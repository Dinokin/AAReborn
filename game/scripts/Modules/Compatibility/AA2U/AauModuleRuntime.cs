internal enum AauProgramStatusKind
{
    Ready,
    Unsupported,
    Invalid
}

internal sealed record AauProgramStatus(string Name, bool Attached, AauProgramStatusKind Kind, string? Reason);

internal sealed partial class AauModuleRuntime(string dataDirectory, AauClassStorage storage, CampusSocialState? social = null, GameSession? session = null)
{
    private readonly Dictionary<int, CardState> _cards = [];
    private readonly Dictionary<AauEventId, List<Subscription>> _subscribers = [];
    internal AauClassStorage Storage { get; } = storage;
    private CampusSocialState? Social => social;

    private int PlayerSeat()
    {
        return social is { } active && _cards.ContainsKey(active.AauPlayerSeat) ? active.AauPlayerSeat : -1;
    }

    private CampusSocialState.Actor? CardActor(int seat)
    {
        return _cards.ContainsKey(seat) ? social?.AauActor(seat) : null;
    }

    private int RelationshipPoints(int owner, int target, AauRelationshipAxis axis)
    {
        return social?.AauRelationshipPoints(owner, target, axis) ?? 0;
    }

    private void AddRelationshipPoints(int owner, AauRelationshipDelta delta, Func<int> draw)
    {
        social?.AddAauRelationshipPoints(owner, delta, draw);
    }

    internal IReadOnlyList<AauProgramStatus> Programs(int seat)
    {
        return _cards.TryGetValue(seat, out var card) ? card.Programs : [];
    }

    internal void AddMember(int seat, RosterMember member, bool transferred)
    {
        var source = CardModelOverrides.ReadPrograms(member.ImportedCardData ?? member.NativeCard!);
        var effective = AauModuleLibrary.Resolve(source, dataDirectory);
        var names = RosterCard.AauNames(member);
        var card = new CardState(seat, names.StorageKey(seat), effective, names);
        _cards.Add(seat, card);
        RegisterAppearance(seat, member);
        if (source.Error is { } error)
            card.Programs.Add(new(member.CardFilename, false, AauProgramStatusKind.Invalid, error));

        foreach (var trigger in effective.Triggers)
            RegisterProgram(card, trigger.Name, [trigger], attached: false);
        foreach (var attachment in effective.Modules)
            RegisterProgram(card, attachment.Name, attachment.Triggers, attached: true);

        Dispatch(new(AauEventId.CardInitialized, seat));
        if (_cards.GetValueOrDefault(seat) != card)
            return;

        if (transferred)
            Dispatch(new(AauEventId.CardAdded, _lua?.TransferSeat(seat) ?? seat));
        else
            _lua?.Emit("load_card", new(seat), new(false));
    }

    internal bool IsRemovingMember(int seat)
    {
        return _removingMembers.Contains(seat);
    }

    internal void RemoveMember(int seat, AauCardExpulsion? expulsion = null, Action? recordExpulsion = null)
    {
        if (!_cards.ContainsKey(seat))
        {
            recordExpulsion?.Invoke();
            return;
        }
        if (!_removingMembers.Add(seat))
            return;

        try
        {
            if (expulsion is not null)
            {
                _lua?.Emit("card_expelled", new(seat), new(expulsion.Target), new(expulsion.Action));
                Dispatch(new(AauEventId.CardExpelled, seat));
                recordExpulsion?.Invoke();
            }

            Dispatch(new(AauEventId.CardDestroyed, seat));
            _lua?.Emit("unload_card", new AauValue(seat));
            RemoveAppearance(seat);
            _cards.Remove(seat);
            foreach (var subscribers in _subscribers.Values)
                subscribers.RemoveAll(subscription => subscription.Card.Seat == seat);
        }
        finally
        {
            _removingMembers.Remove(seat);
        }
    }

    internal RosterMember CaptureCard(int seat, RosterMember member)
    {
        member = ApplyAppearanceStyle(seat, member);
        var card = _cards[seat];
        if (!card.AtomsChanged && !card.Program.Globals.Where((global, index) => global.Current != card.Globals[index]).Any())
            return member;

        var globals = card.Program.Globals.Select((global, index) => global with { Current = card.Globals[index] }).ToArray();
        byte[] rewritten = CardModelOverrides.WriteProgramState(member.ImportedCardData ?? member.NativeCard!, globals, card.Atoms);

        return member.ImportedCardData is null ? member with
        {
            NativeCard = rewritten
        } : member with
        {
            ImportedCardData = rewritten
        };
    }

    internal bool HasSubscribers(AauEventId id)
    {
        return _subscribers.TryGetValue(id, out var subscribers) && subscribers.Count > 0;
    }

    internal void EndConversation(int initiator, int recipient, int action, Func<int> draw)
    {
        EndConversationParticipant(initiator, recipient, action, draw);
        EndConversationParticipant(recipient, initiator, action, draw);
    }

    internal void EndConversationParticipant(int seat, int partner, int action, Func<int> draw)
    {
        if (!HasSubscribers(AauEventId.ConversationEnded))
            return;

        Dispatch(new(AauEventId.ConversationEnded, seat)
        {
            Intent = new(action, partner),
            Draw = draw
        });
    }

    internal void Dispatch(AauTriggerEvent triggerEvent)
    {
        if (!_subscribers.TryGetValue(triggerEvent.Id, out var subscribers))
            return;

        foreach (var subscription in subscribers.ToArray())
        {
            if (subscription.Faulted || _cards.GetValueOrDefault(subscription.Card.Seat) != subscription.Card)
                continue;

            var invocation = new AauInvocation(this, subscription.Card, triggerEvent);
            try
            {
                subscription.Trigger.Execute(subscription.Card.Globals, new(invocation.Action, invocation.Expression));
                if (invocation.CalledLua)
                    subscription.Card.Programs[subscription.StatusIndex] = new(subscription.ProgramName, subscription.Attached, AauProgramStatusKind.Ready, invocation.LuaProblem);
            }
            catch (Exception error) when (error is InvalidDataException or ArithmeticException)
            {
                subscription.Faulted = true;
                subscription.Card.Programs[subscription.StatusIndex] = new(subscription.ProgramName, subscription.Attached, AauProgramStatusKind.Invalid, error.Message);
            }
        }
    }

    private void RegisterProgram(CardState card, string name, IReadOnlyList<AauTrigger> triggers, bool attached)
    {
        foreach (var trigger in triggers)
        {
            if (MissingOperation(trigger) is not { } operation)
                continue;

            card.Programs.Add(new(name, attached, AauProgramStatusKind.Unsupported, operation));

            return;
        }

        int statusIndex = card.Programs.Count;
        card.Programs.Add(new(name, attached, AauProgramStatusKind.Ready, null));
        foreach (var trigger in triggers)
        {
            try
            {
                var bound = AauTriggerLanguage.Bind(trigger, card.Program.Globals);
                var subscription = new Subscription(card, bound, name, statusIndex) { Attached = attached };
                RegisterModelEffects(trigger.Actions);
                foreach (var entry in trigger.Events)
                    Subscribe((AauEventId)entry.Id, subscription);
            }
            catch (InvalidDataException error)
            {
                card.Programs[statusIndex] = new(name, attached, AauProgramStatusKind.Invalid, error.Message);
            }
        }
    }

    private void Subscribe(AauEventId id, Subscription subscription)
    {
        if (!_subscribers.TryGetValue(id, out var subscribers))
        {
            subscribers = [];
            _subscribers.Add(id, subscribers);
        }

        subscribers.Add(subscription);
    }

    private sealed partial class CardState(int seat, string storageKey, AauCardPrograms program, AauCardNames names)
    {
        internal int Seat { get; } = seat;
        internal string StorageKey { get; private set; } = storageKey;
        internal AauCardPrograms Program { get; } = program;
        internal AauCardNames Names { get; private set; } = names;
        internal AauValue[] Globals { get; } = program.Globals.Select(global => global.Current).ToArray();
        internal Dictionary<string, AauValue> Atoms { get; } = new(program.Atoms, StringComparer.Ordinal);
        internal List<AauProgramStatus> Programs { get; } = [];
        internal bool AtomsChanged
        {
            get; set;
        }

        internal void Rename(AauCardNames updated)
        {
            Names = updated;
            StorageKey = updated.StorageKey(Seat);
        }
    }

    private sealed record Subscription(CardState Card, AauBoundTrigger Trigger, string ProgramName, int StatusIndex)
    {
        internal bool Attached
        {
            get; init;
        }
        internal bool Faulted
        {
            get; set;
        }
    }
}
