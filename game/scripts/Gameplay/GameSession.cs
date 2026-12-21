using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;
using AAReborn.Settings;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Saves;
using Godot;

namespace AAReborn.Gameplay;

public partial class GameSession : Node
{
    public const int SeatCount = ClassData.SeatCount;
    public const int TeacherSeat = ClassData.TeacherSeat;

    private const int CycleDays = 42;
    private const int DaysPerWeek = 7;
    private const int MaximumRemovalReason = 2;
    private const int PlaytimeMillisecondsPerSecond = 1000;

    private ClassData? _active;
    private int _classGeneration;
    private double _elapsedMs;
    private ClassPhase _phase;
    private string _savedId = "";

    public static GameSession Instance { get; private set; } = null!;

    internal CampusSocialState Social { get; } = new();

    internal AauModuleSession? Modules { get; private set; }
    internal int ModulePlayerSeat => _active is { Roster.Count: > 0 } active ? active.PlayerSeat : -1;
    internal int ModuleCycleDay => _active?.CycleDay ?? 1;
    internal static bool EffectiveAutoPlayer => Instance?.Modules?.AutoPlayer ?? GameSettings.StoredAutoPlayer;
    internal bool IsMorning => _phase == ClassPhase.Morning;

    internal bool CanSleep => _phase == ClassPhase.Night && _active is { Roster.Count: > 0 };

    internal bool CanLeaveBedroom => IsMorning && _active is { } active && active.Roster.ContainsKey(active.PlayerSeat);

    internal DayOfWeek Weekday => _active?.Weekday ?? DayOfWeek.Sunday;
    internal event Action<string, bool>? ModuleNotice;
    public event Action? CatalogChanged;

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _ExitTree()
    {
        _publishing?.GetAwaiter().GetResult();
        CloseModules();

        if (Instance == this)
            Instance = null!;
    }

    public void BeginClass(ClassData details)
    {
        CloseModules();
        Assets.ResetClassCaches(true);
        ResetCampusCheckpoint();
        _classGeneration++;

        _active = details with
        {
            Clubs = details.Clubs.ToArray(),
            Roster = new Dictionary<int, RosterMember>(),
            NativeState = null,
            Progress = null,
            RemovedMembers = [],
            SelectedPlayer = null
        };

        Social.Load(_active);
        _phase = ClassPhase.Night;
        _savedId = "";
        _elapsedMs = 0;
        OpenModules(null);
    }

    public void ResumeClass(ClassSave record)
    {
        switch (record.Resume?.SnapshotStatus)
        {
            case CampusSnapshotStatus.Invalid:
                throw new InvalidDataException("The campus snapshot is incomplete or damaged.");
            case CampusSnapshotStatus.UnsupportedVersion:
                throw new InvalidDataException("The campus snapshot was saved with an unsupported version.");
            case CampusSnapshotStatus.Complete:
            case CampusSnapshotStatus.Bedroom:
            case null:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(record));
        }

        if (record.Resume?.Snapshot?.Autonomy.Planning is { } planning)
            NpcPlanner.ValidatePlanningReplay(planning, Assets.Instance.ReadMember);

        Assets.ResetClassCaches(true);
        ClassData loaded;

        try
        {
            loaded = CharacterCardAssets.InstallClass(record.SavedClass, Assets.DataDirectory);
        }
        catch
        {
            Assets.ResetClassCaches(_active is not null);

            throw;
        }

        CloseModules();
        ResetCampusCheckpoint();

        if (record.Resume is { Period: not null and not CampusPeriod.Home } campusResume)
            _loadedCampusResume = campusResume;

        _classGeneration++;
        _active = loaded;
        Social.Load(_active);

        _phase = record.Resume is { Period: not CampusPeriod.Home } ? ClassPhase.Morning : ClassPhase.Night;
        _savedId = record.Id;

        if (record.Resume?.Snapshot is { } snapshot)
        {
            _elapsedMs = snapshot.Session.PlaytimeMs;
            Social.RestoreCheckpoint(snapshot.Social);
        }
        else
        {
            _elapsedMs = record.PlaytimeMs;
        }

        OpenModules(record.ModuleState);
    }

    internal void RecordPlaytime(double delta)
    {
        _elapsedMs += delta * PlaytimeMillisecondsPerSecond;
        Modules?.AdvanceWorldTime(delta);
    }

    public void EndClass()
    {
        CloseModules();
        Assets.ResetClassCaches(false);
        ResetCampusCheckpoint();
        _classGeneration++;
        _active = null;
        Social.Load(null);
        _phase = ClassPhase.Night;
        _savedId = "";
    }

    internal bool TrySleep()
    {
        if (_phase != ClassPhase.Night || _active is not { Roster.Count: > 0 })
            return false;

        BeginModuleSleep();

        _active = _active with
        {
            CycleDay = _active.CycleDay % CycleDays + 1,
            Weekday = (DayOfWeek)(((int)_active.Weekday + 1) % DaysPerWeek)
        };

        Social.AdvanceDay(_active.Weekday);
        _phase = ClassPhase.Morning;
        BeginModuleMorning();

        return true;
    }

    internal bool TryLeaveBedroom(bool skipPeriodSettlement = false)
    {
        if (!CanLeaveBedroom)
            return false;

        bool resuming = _loadedCampusResume is not null;
        _phase = ClassPhase.Campus;
        _loadedCampusResume = null;

        if (skipPeriodSettlement)
        {
            BeginModuleCampusPeriod(resuming);

            return true;
        }

        Social.SettlePeriod(CampusPeriod.BeforeClass, _active!.Weekday, _active.Roster.Keys);
        BeginModuleCampusPeriod(resuming);

        return true;
    }

    internal void ReturnFromCampus()
    {
        if (_phase == ClassPhase.Campus)
        {
            _phase = ClassPhase.Night;
            ApplyModuleCampusRoster();
            CompleteModuleCampusPeriod();
            ResetCampusCheckpoint();
        }
    }

    internal bool TrySelectPlayer(int seat) => IsMorning && SelectPlayer(seat);

    private bool SelectPlayer(int seat)
    {
        if (_active is not { } active || !active.Roster.TryGetValue(seat, out RosterMember? member) || member.NativeCard is null)
            return false;

        ApplySelectedPlayer(new SelectedPlayerIdentity(seat, member.CharacterId));

        return true;
    }

    private void ApplySelectedPlayer(SelectedPlayerIdentity selected)
    {
        _active = _active! with
        {
            SelectedPlayer = selected
        };

        Social.SyncRoster(_active);
    }

    public ClassData? ActiveDetails() => _active is null ? null : CopyClass(_active);

    public string ActiveId() => _active is null ? "" : _savedId.Length == 0 ? FormattableString.Invariant($"{_active.University} Year {_active.Year} Class {_active.ClassNumber}") : _savedId;

    internal RosterMember? ModuleMemberAt(int seat) => _active?.Roster.GetValueOrDefault(seat);

    internal void ShowModuleNotice(string message, bool important)
    {
        ModuleNotice?.Invoke(message, important);
    }

    public bool SetMember(int seat, RosterMember member)
    {
        if (_active is null || seat is < 0 or >= SeatCount || ClassData.NormalizeMember(member) is not { } normalized)
            return false;

        if (_active.Roster.Any(entry => entry.Key != seat && entry.Value.CharacterId == normalized.CharacterId))
            normalized = normalized with
            {
                CharacterId = Guid.NewGuid()
            };

        RosterMember installed = CharacterCardAssets.Install(normalized, Assets.DataDirectory);

        if (_active.Roster.GetValueOrDefault(seat)?.CharacterId != installed.CharacterId)
        {
            if (_active.Roster.TryGetValue(seat, out RosterMember? previous) && !PrepareModuleRemoval(seat, previous.CharacterId))
                return false;

            ClassData current = _active!;
            var roster = new Dictionary<int, RosterMember>(current.Roster.Count + 1);

            foreach ((int memberSeat, RosterMember memberInSeat) in current.Roster)
            {
                if (memberSeat != seat)
                    roster.Add(memberSeat, memberInSeat);
            }

            roster.Add(seat, installed);

            _active = current with
            {
                Roster = roster
            };
        }
        else
        {
            _active.Roster[seat] = installed;
        }

        bool newcomers = _phase == ClassPhase.Night;
        SynchronizeRoster(newcomers);

        return true;
    }

    internal RosterMember? TransferOutMember(int seat)
    {
        if (_active is not { } active || !active.Roster.TryGetValue(seat, out RosterMember? departing))
            return null;

        bool playFarewell = active.SelectedPlayer is { } selected && active.Roster.TryGetValue(selected.Seat, out RosterMember? player) && selected.CharacterId == player.CharacterId && Social.HasStrongLove(seat, selected.Seat);
        RemoveMember(seat);

        return playFarewell ? departing : null;
    }

    public void RemoveMember(int seat)
    {
        if (ModuleMemberAt(seat) is not { } departing || !PrepareModuleRemoval(seat, departing.CharacterId))
            return;

        _active!.Roster.Remove(seat);
        SynchronizeRoster();
    }

    internal bool CompleteSpecialRemoval(CampusSpecialRemoval removal)
    {
        CampusPlayerAttackParticipants? playerAttack = removal.PlayerAttack;

        if (_active is not { } active || removal.Reason is < 0 or > MaximumRemovalReason || !active.Roster.TryGetValue(removal.Seat, out RosterMember? victim) || (playerAttack is not null && victim.CharacterId != playerAttack.InjuredCharacterId) || (playerAttack is null && removal.Seat == active.PlayerSeat && !EffectiveAutoPlayer))
            return false;

        Modules?.RecordInvestigationRemoval(removal, victim.CharacterId);
        Modules?.DispatchCardExpelled(removal.Seat);

        if (!PrepareModuleRemoval(removal.Seat, victim.CharacterId))
            return false;

        active = _active!;

        // Original removal keeps the first record associated with a seat.
        if (!active.RemovedMembers.ContainsKey(removal.Seat))
            active.RemovedMembers.Add(removal.Seat, new RemovedClassMember(RemovalIdentity(removal.Seat), removal.Reason, victim.Club, victim.Portrait));

        bool removedPlayer = removal.Seat == active.PlayerSeat;
        active.Roster.Remove(removal.Seat);

        if (removedPlayer)
        {
            SelectedPlayerIdentity? selected = null;

            if (playerAttack is { Survivor: var survivor } && active.Roster.GetValueOrDefault(survivor.Seat)?.CharacterId == survivor.CharacterId)
            {
                selected = survivor;
            }
            else if (active.Roster.Count > 0)
            {
                KeyValuePair<int, RosterMember> replacementPlayerEntry = active.Roster.First();
                selected = new SelectedPlayerIdentity(replacementPlayerEntry.Key, replacementPlayerEntry.Value.CharacterId);
            }

            _active = active with
            {
                SelectedPlayer = selected
            };
        }

        SynchronizeRoster();

        if (playerAttack is not null)
            Social.RecordPlayerSpecialAttackRemoval(removal);

        return true;
    }

    internal string? RemovedMemberName(int seat) => _active?.RemovedMembers.GetValueOrDefault(seat) is { } removed ? $"{removed.Identity.Family} {removed.Identity.Given}".Trim() : null;

    internal RemovedMemberIdentity RemovalIdentity(int seat)
    {
        ClassData active = _active!;

        if (active.RemovedMembers.GetValueOrDefault(seat) is { } previous)
            return previous.Identity;

        RosterMember member = active.Roster[seat];

        return new RemovedMemberIdentity(member.CharacterId, member.Family, member.Given)
        {
            Personality = member.Personality,
            VoiceCode = Assets.Instance.Personalities.Find(member.Personality)?.VoiceCode ?? ""
        };
    }

    internal void ApplyWardrobe(int seat, RosterMember edited, bool all)
    {
        if (_active is null || !_active.Roster.TryGetValue(seat, out RosterMember? source) || source.CharacterId != edited.CharacterId)
            return;

        _active.Roster[seat] = edited;

        if (edited.ActiveAauAppearance is { } active)
        {
            IReadOnlyList<AauCardStyle> styles = AauCardMetadata.ReadStyles(edited.NativeCard!);

            if ((uint)active.Index < styles.Count)
                edited.SetAauAppearance(new AauMemberAppearance(active.Index, styles[active.Index].ProjectNative(edited.NativeCard!)));
        }

        if (!all)
            return;

        WardrobeStyle[] defaults = [new(AauCardMetadata.DefaultStyleName, 0, edited.Wardrobe!)];

        foreach ((int memberSeat, RosterMember member) in _active.Roster)
        {
            if (memberSeat != seat && member.Gender == source.Gender)
                _active.Roster[memberSeat] = AauCardMetadata.ApplyWardrobes(member, defaults);
        }
    }

    public bool ReplaceRoster(Dictionary<int, RosterMember> roster)
    {
        if (_active is null)
            return false;

        ClassData candidate = _active with
        {
            Roster = roster
        };

        if (ClassData.Normalize(candidate) is not { } normalized)
            return false;

        ClassData installed = CharacterCardAssets.InstallClass(normalized, Assets.DataDirectory);

        foreach ((int seat, RosterMember departing) in _active.Roster.ToArray())
        {
            if (ModuleMemberAt(seat)?.CharacterId == departing.CharacterId && installed.Roster.GetValueOrDefault(seat)?.CharacterId != departing.CharacterId && !PrepareModuleRemoval(seat, departing.CharacterId))
                return false;
        }

        _active = installed;
        bool newcomers = _phase == ClassPhase.Night;
        SynchronizeRoster(newcomers);

        return true;
    }

    private void OpenModules(AauModuleSave? saved)
    {
        var runtime = new AauModuleSession(this, Assets.DataDirectory, saved);
        Modules = runtime;
        Social.Modules = runtime;
        runtime.OpenRoster(_active!);
    }

    private void CloseModules()
    {
        Modules?.Close();
        Modules = null;
        Social.Modules = null;
        _moduleRosterChanges.Clear();
    }

    private bool PrepareModuleRemoval(int seat, Guid characterId)
    {
        AauModuleSession? runtime = Modules;

        if (runtime?.Retire(seat, characterId) == false)
            return false;

        return runtime == Modules && ModuleMemberAt(seat)?.CharacterId == characterId;
    }

    private void SynchronizeRoster(bool newcomers = false)
    {
        Social.SyncRoster(_active, newcomers);
        Modules?.Synchronize(_active!);
    }

    private static ClassData CopyClass(ClassData classToCopy) => classToCopy with
    {
        Clubs = classToCopy.Clubs.ToArray(),
        Roster = new Dictionary<int, RosterMember>(classToCopy.Roster),
        RemovedMembers = new Dictionary<int, RemovedClassMember>(classToCopy.RemovedMembers)
    };

    private enum ClassPhase
    {
        Night = 0,
        Morning = 1,
        Campus = 2
    }
}