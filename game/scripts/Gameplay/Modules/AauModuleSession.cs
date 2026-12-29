using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules.Compatibility;
using AAReborn.Gameplay.Modules.Triggers;
using AAReborn.Storage.Modules;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private readonly AauModuleCompatibility _compatibility;
    private readonly string _dataDirectory;
    private readonly GameSession _game;
    private readonly Dictionary<string, AauModule?> _looseModules = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<int> _memberOrder = [];
    private readonly Dictionary<int, ModuleMember> _members = [];
    private readonly Dictionary<int, Guid> _openingRoster = [];
    private readonly Dictionary<int, AauModuleMemberSave> _restoring;
    private PreparedRoster? _prepared;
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

    internal static PreparedRoster ReadRoster(ClassData details, CancellationToken stop)
    {
        var roster = new PreparedRoster();
        string directory = Assets.DataDirectory;

        foreach (RosterMember member in details.Roster.Values)
        {
            stop.ThrowIfCancellationRequested();

            if (member.NativeCard is not { } source || roster.Cards.ContainsKey(source))
                continue;

            AauModuleCardData? card = AauCardMetadata.ReadModuleData(source);
            roster.Cards.Add(source, card);

            if (card is null)
                continue;

            foreach (AauModule module in card.Modules)
            {
                stop.ThrowIfCancellationRequested();

                if (!roster.Replacements.ContainsKey(module.Name))
                    roster.Replacements.Add(module.Name, AauModuleFiles.Find(directory, module.Name));
            }
        }

        return roster;
    }

    internal void OpenRoster(ClassData details, PreparedRoster? prepared)
    {
        _prepared = prepared;

        try
        {
            AttachRoster(details);
        }
        finally
        {
            _prepared = null;
        }
    }

    private void AttachRoster(ClassData details)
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

        if (_prepared is null || !_prepared.Cards.TryGetValue(member.NativeCard, out AauModuleCardData? card))
            card = AauCardMetadata.ReadModuleData(member.NativeCard);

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

        if (_prepared is null || !_prepared.Replacements.TryGetValue(name, out AauModule? replacement))
            replacement = AauModuleFiles.Find(_dataDirectory, name);

        _looseModules.Add(name, replacement);

        return replacement;
    }

    internal void RecordInvestigationRemoval(CampusSpecialRemoval removal, Guid departingId)
    {
        _compatibility.RecordInvestigationRemoval(removal, departingId);
    }

    internal void DispatchCardExpelled(int seat)
    {
        int previousReturnCount = _compatibility.LegacyReturnCount();
        ModuleMember? departing = _members.GetValueOrDefault(seat);
        Dispatch(new AauTriggerEvent(AauEventId.CardExpelled, seat));

        if (!IsClosed && departing is not null && _members.GetValueOrDefault(seat) == departing)
            _compatibility.CaptureRosterReturn(seat, departing, previousReturnCount);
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

        Unregister(subscription => subscription.Member == state);
        _highDetailAppearance.RemoveAll(WasRenderedMember);

        bool WasRenderedMember(HighDetailAppearance appearance) => appearance.Seat == seat && appearance.Character == state.CharacterId;
    }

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

    internal sealed class PreparedRoster
    {
        internal Dictionary<byte[], AauModuleCardData?> Cards { get; } = [];
        internal Dictionary<string, AauModule?> Replacements { get; } = new(StringComparer.Ordinal);
    }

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
}