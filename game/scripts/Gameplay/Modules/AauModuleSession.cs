using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Modules.Compatibility;
using AAReborn.Storage.Modules;

namespace AAReborn.Gameplay.Modules;

internal enum AauEventId
{
    ClothesChanged = 1,
    CardInitialized = 2,
    CardDestroyed = 3,
    HighDetailInitializing = 4,
    HighDetailLoaded = 5,
    CardAdded = 6,
    PeriodEnded = 7,
    NpcResponse = 8,
    NpcWalkToRoom = 9,
    NpcSoloIntent = 10,
    NpcTalkIntent = 11,
    NpcTalkAboutIntent = 12,
    PlayerConversationState = 13,
    PlayerResponse = 14,
    PlayerConversationLine = 15,
    RoomChanged = 16,
    KeyPressed = 17,
    EncounterPositionChanged = 18,
    PlayerAfterResponse = 19,
    NpcAfterResponse = 20,
    HighDetailDespawning = 21,
    EncounterEnded = 22,
    EncounterStarted = 23,
    CardExpelled = 24,
    ConversationEnded = 25,
    RelationshipChanging = 26,
    DelayedExecution = 27
}

internal abstract record AauEventContext;
internal sealed record AauTriggerEvent(AauEventId Id, int Seat, AauEventContext? Context = null, Func<int>? Draw = null);

internal sealed record AauHighDetailContext(int Seat) : AauEventContext
{
    internal required int Clothing { get; set; }
}

internal sealed partial class AauModuleSession
{
    private const int MaximumNestedEvents = 64;
    private readonly Dictionary<string, AauStoredValue> _classStorage;
    private readonly AauModuleCompatibility _compatibility;
    private readonly string _dataDirectory;
    private readonly Dictionary<AauEventId, Subscription[]> _dispatchSnapshots = [];
    private readonly GameSession _game;
    private readonly Dictionary<string, AauModule?> _looseModules = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<int> _memberOrder = [];
    private readonly Dictionary<int, ModuleMember> _members = [];
    private readonly Dictionary<int, Guid> _openingRoster = [];
    private readonly Dictionary<int, AauModuleMemberSave> _restoring;
    private readonly Dictionary<AauEventId, List<Subscription>> _subscriptions = [];
    private readonly bool _usesImportedStorageKeys;
    private int _dispatchDepth;
    private AauExecutionBudget? _eventBudget;
    private bool _limitAttributed;
    private AauEncounterResume? _restoringEncounter;
    private AauModuleWorldSave? _restoringWorld;

    internal AauModuleSession(GameSession game, string dataDirectory, AauModuleSave? loaded)
    {
        _game = game;
        _dataDirectory = dataDirectory;
        _restoring = loaded is null ? [] : new Dictionary<int, AauModuleMemberSave>(loaded.Members);
        _restoringWorld = loaded?.World;
        _restoringEncounter = loaded?.Encounter;
        _classStorage = loaded is null ? new Dictionary<string, AauStoredValue>(StringComparer.Ordinal) : new Dictionary<string, AauStoredValue>(loaded.ClassStorage, StringComparer.Ordinal);
        _usesImportedStorageKeys = _classStorage.ContainsKey(AauModuleSave.ImportedStorageKey);
        _compatibility = new AauModuleCompatibility(game, _members, _classStorage, CurrentRoom);

        if (_restoringWorld is { } world)
            RestoreWorld(world);
    }

    internal bool IsClosed { get; private set; }

    internal bool HasActiveInteraction => _playerTalk is not null || _moduleEncounterView is not null || _renderedEncounter is not null || _highDetailAppearance.Count != 0;

    private ModuleActorIdentity? CurrentActor(int? seat) => seat is { } occupied && _game.ModuleMemberAt(occupied) is { } member ? new ModuleActorIdentity(occupied, member.CharacterId) : null;

    private bool IsCurrentActor(ModuleActorIdentity actor) => _game.ModuleMemberAt(actor.Seat)?.CharacterId == actor.CharacterId;

    internal bool HasListeners(AauEventId eventId) => _subscriptions.TryGetValue(eventId, out List<Subscription>? subscriptions) && subscriptions.Count != 0;

    internal void OpenRoster(ClassData details)
    {
        if (_restoringWorld is { } world)
        {
            foreach (AauModuleRuntimeMemberSave saved in world.Members)
                Attach(saved.Seat, details.Roster[saved.Seat], false, saved);

            _restoringWorld = null;
            _restoring.Clear();

            return;
        }

        KeyValuePair<int, RosterMember>[] incoming = details.Roster.ToArray();

        foreach ((int seat, RosterMember member) in incoming)
            _openingRoster.Add(seat, member.CharacterId);

        foreach ((int seat, RosterMember member) in incoming)
        {
            if (IsClosed)
                return;

            _openingRoster.Remove(seat);

            if (_game.ModuleMemberAt(seat)?.CharacterId == member.CharacterId)
                Attach(seat, member, false);
        }

        _restoring.Clear();

        if (!IsClosed && _restoringEncounter is { } encounter)
        {
            _restoringEncounter = null;
            ResumeScriptedEncounter(encounter);
        }

        _compatibility.RestoreRosterReturns(_game.ModuleCurrentPeriod, this);
    }

    internal void Attach(int seat, RosterMember member, bool transfer, AauModuleRuntimeMemberSave? runtime = null)
    {
        if (IsClosed || member.NativeCard is null || _members.ContainsKey(seat))
            return;

        AauModuleCardData? card = AauCardMetadata.ReadModuleData(member.NativeCard);
        AauModuleMemberSave? saved = null;

        if (!transfer)
            _restoring.Remove(seat, out saved);
        else
            saved = _compatibility.TakeRosterReturn(seat, member.CharacterId);

        var state = new ModuleMember(member.CharacterId, saved, card?.CardStorage);
        _members.Add(seat, state);
        _memberOrder.Add(seat);
        var modules = new List<AauModule>();

        foreach (AauGlobal global in card?.Globals ?? [])
            AddGlobal(state, global);

        foreach (AauModule embedded in card?.Modules ?? [])
        {
            AauModule? replacement = LooseReplacement(embedded.Name);
            modules.Add(replacement ?? embedded);

            if (replacement is not null)
                foreach (AauGlobal global in replacement.Globals)
                    AddGlobal(state, global);
        }

        Attachment[] attachments = modules.Select(BindAttachment).ToArray();
        ExcludeDependentAttachments(attachments);

        if (saved is not null)
            foreach ((string name, AauValue savedValue) in saved.Globals)
            {
                if (state.Globals.TryGetValue(name, out AauValue initial) && (savedValue.Type == AauValueKind.Invalid || initial.Type == savedValue.Type || (AauValue.IsNumeric(initial.Type) && AauValue.IsNumeric(savedValue.Type))))
                    state.Globals[name] = savedValue;
            }

        foreach (Attachment attachment in attachments)
        {
            if (attachment.Failure is not AauBindingFailure.None)
                continue;

            attachment.Faulted = runtime?.FaultedAttachments.Contains(attachment.Index) == true;
            state.HasPrograms = true;

            foreach (AauBoundTrigger trigger in attachment.Triggers)
                Register(seat, state, attachment, trigger);
        }

        RestoreAppearance(seat, state.Style);

        if (runtime is not null)
        {
            RestoreRuntimeMember(member, state, runtime);

            return;
        }

        if (transfer && _members.Values.Any(attached => attached.HasPrograms))
            _classStorage["LastCardFileName"] = new AauValue(member.CardFilename);

        if (transfer && member.CardFilename.Length != 0 && _subscriptions.TryGetValue(AauEventId.CardExpelled, out List<Subscription>? expelled) && expelled.Any(listener => listener.Member == state))
            AauModuleCompatibility.StoreSourceFingerprint(state, member.NativeCard);

        Dispatch(new AauTriggerEvent(AauEventId.CardInitialized, seat));

        if (transfer && _members.GetValueOrDefault(seat) == state)
            Dispatch(new AauTriggerEvent(AauEventId.CardAdded, seat));

        Attachment BindAttachment(AauModule module, int index)
        {
            AauBindingResult binding = AauTriggerInterpreter.Bind(module, state.Globals, SupportsOperation);

            return new Attachment(module, binding.Triggers, index)
            {
                Failure = binding.Failure
            };
        }
    }

    internal static Dictionary<string, AauStoredValue> StoreScalars(IReadOnlyDictionary<string, AauValue>? scalars)
    {
        var storage = new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);

        if (scalars is not null)
            foreach ((string key, AauValue stored) in scalars)
                storage.Add(key, stored);

        return storage;
    }

    private static void AddGlobal(ModuleMember member, AauGlobal global)
    {
        member.Globals.TryAdd(global.Name, global.InitialValue);
    }

    private static void ExcludeDependentAttachments(Attachment[] attachments)
    {
        HashSet<string>? excluded = null;

        foreach (Attachment attachment in attachments)
        {
            if (attachment.Failure is not AauBindingFailure.None)
                (excluded ??= new HashSet<string>(StringComparer.Ordinal)).Add(attachment.Program.Name);
        }

        if (excluded is null)
            return;

        bool changed;

        do
        {
            changed = false;

            foreach (Attachment attachment in attachments)
            {
                if (attachment.Failure is not AauBindingFailure.None || !attachment.Program.Dependencies.Any(excluded.Contains))
                    continue;

                attachment.Failure = AauBindingFailure.UnavailableOperation;
                changed |= excluded.Add(attachment.Program.Name);
            }
        } while (changed);
    }

    private AauModule? LooseReplacement(string name)
    {
        if (_looseModules.TryGetValue(name, out AauModule? cached))
            return cached;

        AauModule? replacement = AauModuleFiles.Find(_dataDirectory, name);
        _looseModules.Add(name, replacement);

        return replacement;
    }

    private void Register(int seat, ModuleMember member, Attachment attachment, AauBoundTrigger trigger)
    {
        var subscription = new Subscription(seat, member, attachment, trigger);

        foreach (AauEventBinding binding in trigger.Trigger.Events)
        {
            var eventId = (AauEventId)binding.Id;

            if (!_subscriptions.TryGetValue(eventId, out List<Subscription>? listeners))
                _subscriptions.Add(eventId, listeners = []);

            listeners.Add(subscription);
            _dispatchSnapshots.Remove(eventId);
        }
    }

    internal bool Retire(int seat, Guid characterId)
    {
        if (!_members.TryGetValue(seat, out ModuleMember? state) || state.CharacterId != characterId)
            return true;

        if (state.Retiring)
            return false;

        state.Retiring = true;

        try
        {
            Dispatch(new AauTriggerEvent(AauEventId.CardDestroyed, seat));
            RemoveState(seat, state);

            return !IsClosed;
        }
        finally
        {
            state.Retiring = false;
        }
    }

    internal void Synchronize(ClassData details)
    {
        foreach ((int seat, ModuleMember state) in _members)
        {
            if (details.Roster.GetValueOrDefault(seat)?.CharacterId != state.CharacterId)
                RemoveState(seat, state);
        }

        foreach ((int seat, RosterMember member) in details.Roster.ToArray())
        {
            if (IsClosed)
                return;

            if (_game.ModuleMemberAt(seat)?.CharacterId == member.CharacterId && (!_openingRoster.TryGetValue(seat, out Guid openingIdentity) || openingIdentity != member.CharacterId))
                Attach(seat, member, true);
        }
    }

    private void RemoveState(int seat, ModuleMember state)
    {
        if (_members.GetValueOrDefault(seat) != state)
            return;

        _members.Remove(seat);
        _memberOrder.Remove(seat);

        foreach ((AauEventId eventId, List<Subscription> listeners) in _subscriptions)
        {
            if (listeners.RemoveAll(subscription => subscription.Member == state) != 0)
                _dispatchSnapshots.Remove(eventId);
        }

        _highDetailAppearance.RemoveAll(WasRenderedMember);

        bool WasRenderedMember(HighDetailAppearance appearance) => appearance.Seat == seat && appearance.Character == state.CharacterId;
    }

    internal void Dispatch(AauTriggerEvent signal)
    {
        if (IsClosed || !_subscriptions.TryGetValue(signal.Id, out List<Subscription>? subscribers) || subscribers.Count == 0)
            return;

        if (_dispatchDepth >= MaximumNestedEvents)
            throw new AauExecutionLimitException();

        bool topLevel = _eventBudget is null;
        AauExecutionBudget budget = _eventBudget ??= new AauExecutionBudget();
        _dispatchDepth++;

        try
        {
            if (!_dispatchSnapshots.TryGetValue(signal.Id, out Subscription[]? snapshot))
                _dispatchSnapshots.Add(signal.Id, snapshot = subscribers.ToArray());

            foreach (Subscription subscription in snapshot)
            {
                if (IsClosed || subscription.Attachment.Faulted || _members.GetValueOrDefault(subscription.Seat) != subscription.Member)
                    continue;

                try
                {
                    var invocation = new Invocation(this, subscription.Seat, subscription.Member.CharacterId, signal);
                    AauTriggerInterpreter.Execute(subscription.Trigger, new AauInvocation(budget, invocation.Apply, invocation.Evaluate));
                }
                catch (AauExecutionLimitException)
                {
                    if (!_limitAttributed)
                    {
                        subscription.Attachment.Faulted = true;
                        _limitAttributed = true;
                    }

                    throw;
                }
            }
        }
        catch (AauExecutionLimitException) when (topLevel)
        {
        }
        finally
        {
            _dispatchDepth--;

            if (topLevel)
            {
                _eventBudget = null;
                _limitAttributed = false;
                CloseScriptedEncounter();
            }
        }
    }

    internal AauModuleSave? Capture(ClassData details, bool includeWorld = false)
    {
        var members = new Dictionary<int, AauModuleMemberSave>();

        foreach ((int seat, ModuleMember member) in _members)
        {
            if (details.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId || !member.HasState)
                continue;

            members.Add(seat, CaptureMemberState(member));
        }

        AauEncounterResume? encounter = CaptureScriptedEncounter();
        AauModuleWorldSave? world = includeWorld ? CaptureWorld(details) : null;

        if (members.Count == 0 && _classStorage.Count == 0 && encounter is null && world is null)
            return null;

        return new AauModuleSave(new Dictionary<string, AauStoredValue>(_classStorage, StringComparer.Ordinal), members)
        {
            Encounter = encounter,
            World = world
        };
    }

    private static AauModuleMemberSave CaptureMemberState(ModuleMember member) => new(new Dictionary<string, AauStoredValue>(member.Storage, StringComparer.Ordinal), new Dictionary<string, AauValue>(member.Globals, StringComparer.Ordinal), member.Style)
    {
        Modifiers = new Dictionary<string, AauValue>(member.Modifiers, StringComparer.Ordinal)
    };

    internal void Close()
    {
        IsClosed = true;
        CloseWorld();
        _members.Clear();
        _memberOrder.Clear();
        _dispatchSnapshots.Clear();
        _subscriptions.Clear();
        _restoring.Clear();
        _openingRoster.Clear();
        _compatibility.ClearRosterReturns();
    }

    partial void RestoreAppearance(int seat, int style);

    internal readonly record struct ModuleActorIdentity(int Seat, Guid CharacterId);

    internal sealed class ModuleMember(Guid characterId, AauModuleMemberSave? saved, IReadOnlyDictionary<string, AauValue>? cardStorage)
    {
        private readonly bool _wasSaved = saved is not null;
        internal Guid CharacterId { get; } = characterId;
        internal Dictionary<string, AauStoredValue> Storage { get; } = saved is null ? StoreScalars(cardStorage) : new Dictionary<string, AauStoredValue>(saved.CardStorage, StringComparer.Ordinal);
        internal Dictionary<string, AauValue> Globals { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, AauValue> Modifiers { get; } = saved is null ? new Dictionary<string, AauValue>(StringComparer.Ordinal) : new Dictionary<string, AauValue>(saved.Modifiers, StringComparer.Ordinal);
        internal ForcedNpcPlan? ForcedPlan { get; set; }
        internal int ActionAboutRoom { get; set; } = NoRoom;
        internal int? NpcRoomTarget { get; set; }
        internal bool Retiring { get; set; }
        internal bool HasPrograms { get; set; }
        internal bool StorageChanged { get; set; }
        internal int Style { get; set; } = saved?.ActiveStyle ?? 0;
        internal bool HasState => _wasSaved || StorageChanged || Style > 0 || (HasPrograms && (Globals.Count != 0 || Storage.Count != 0));

        internal void Store(string key, AauStoredValue stored)
        {
            Storage[key] = stored;
            StorageChanged = true;
        }
    }

    private sealed record Attachment(AauModule Program, IReadOnlyList<AauBoundTrigger> Triggers, int Index)
    {
        internal AauBindingFailure Failure { get; set; }
        internal bool Faulted { get; set; }
    }

    private sealed record Subscription(int Seat, ModuleMember Member, Attachment Attachment, AauBoundTrigger Trigger);
}