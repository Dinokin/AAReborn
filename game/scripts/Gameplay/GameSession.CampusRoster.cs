using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;
using AAReborn.Gameplay.Modules.Compatibility;
using AAReborn.Storage.Cards;

namespace AAReborn.Gameplay;

internal enum CampusRecruitmentMilestone
{
    Accepted,
    ReplyClosed,
}

internal sealed record CampusRosterRemoval(StationDeparture? Departure, bool StopPursuit);

public partial class GameSession
{
    private enum ModuleRosterOperation
    {
        SelectPlayer,
        Kick,
        Add
    }

    private sealed record ModuleRosterChange(AauTriggerEvent Signal, int Seat, Guid? Occupant, RosterMember? Replacement)
    {
        internal required ModuleRosterOperation Operation { get; init; }
    }

    private readonly Queue<ModuleRosterChange> _moduleRosterChanges = [];
    private bool _applyingModuleRoster;

    internal CampusSchoolDay? ModuleSchoolDay => Social.SchoolDay;

    internal void SelectModulePlayer(AauTriggerEvent signal, int seat)
    {
        ChangeModuleRoster(signal, seat, ModuleRosterOperation.SelectPlayer);
    }

    internal void KickModuleMember(AauTriggerEvent signal, int seat)
    {
        ChangeModuleRoster(signal, seat, ModuleRosterOperation.Kick);
    }

    internal void AddModuleMember(AauTriggerEvent signal, int seat, bool female, string filename)
    {
        if (seat is < 0 or >= SeatCount)
            return;
        if (CharacterCards.FindTransferCard(Assets.DataDirectory, female, filename) is { Member: var member })
            ChangeModuleRoster(signal, seat, ModuleRosterOperation.Add, member);
    }

    internal void RestoreModuleMember(int seat, AauRosterReturnCard returning)
    {
        if (_active is null || _active.Roster.ContainsKey(seat) || _active.Roster.Values.Any(member => member.CharacterId == returning.CharacterId))
            return;

        if (CharacterCards.FindTransferCard(Assets.DataDirectory, returning.Female, returning.FileName) is not { Member: { NativeCard: { } nativeCard } member } ||
            AauModuleCompatibility.SourceCardFingerprint(nativeCard) != returning.SourceFingerprint)
            return;

        try
        {
            SetMember(seat, member with { CharacterId = returning.CharacterId });
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // The pending return remains available when the card's assets cannot be installed yet.
        }
    }

    private void ChangeModuleRoster(AauTriggerEvent signal, int seat, ModuleRosterOperation operation, RosterMember? replacement = null)
    {
        // DEVIATION: AA2U changes the native class immediately. Commit campus changes between scheduler ticks so gameplay and the scene adopt the same roster.
        bool defer = _phase == ClassPhase.Campus && ModuleSchoolDay is not null && !_applyingModuleRoster;
        var previous = defer ? _moduleRosterChanges.LastOrDefault(ChangesThisSeat) : null;
        Guid? occupant = previous is null ? ModuleMemberAt(seat)?.CharacterId : previous.Replacement?.CharacterId;
        if (occupant is null && operation != ModuleRosterOperation.Add)
            return;

        var change = new ModuleRosterChange(signal, seat, occupant, replacement) { Operation = operation };
        if (defer)
            _moduleRosterChanges.Enqueue(change);
        else
            CommitModuleRosterChange(change);

        bool ChangesThisSeat(ModuleRosterChange pending)
        {
            // A single event may transfer a card and select it immediately afterward.
            return ReferenceEquals(pending.Signal, signal) && pending.Seat == seat && pending.Operation != ModuleRosterOperation.SelectPlayer;
        }
    }

    private void CommitModuleRosterChange(ModuleRosterChange change)
    {
        if (ModuleMemberAt(change.Seat)?.CharacterId != change.Occupant)
            return;

        switch (change.Operation)
        {
            case ModuleRosterOperation.SelectPlayer:
                SelectPlayer(change.Seat);
                break;
            case ModuleRosterOperation.Kick:
                if (_phase != ClassPhase.Campus || _active is { Roster.Count: > 1 })
                    RemoveMember(change.Seat);
                break;
            case ModuleRosterOperation.Add:
                SetMember(change.Seat, change.Replacement!);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }
    }

    internal ClassData? ApplyModuleCampusRoster()
    {
        if (_moduleRosterChanges.Count == 0)
            return null;

        _applyingModuleRoster = true;
        try
        {
            while (_moduleRosterChanges.TryDequeue(out var change))
                CommitModuleRosterChange(change);
        }
        finally
        {
            _applyingModuleRoster = false;
        }

        return _active;
    }

    internal static CampusRosterRemoval RemoveLiveCampusMember(CampusWorld world, CampusAutonomy? autonomy, CampusPlayerActivities activities, int seat)
    {
        world.RemoveClassmate(seat, autonomy);
        var departure = activities.CancelOutingDeparture(seat);
        bool stopPursuit = world.PlayerTravel.PursuitSeat == seat;
        world.PlayerTravel.ClearQueuedPursuit(seat);

        return new(departure, stopPursuit);
    }

    internal RosterMember? ChangeCampusClub(ClassData campus, int seat, int club)
    {
        if (!campus.Roster.TryGetValue(seat, out var current) || _active?.Roster.GetValueOrDefault(seat)?.CharacterId != current.CharacterId)
            return null;

        var member = current with { Club = club };
        if (!SetMember(seat, member))
            return null;

        campus.Roster[seat] = member;

        return member;
    }

    internal static RosterMember ChangeLocalCampusClub(ClassData campus, int seat, int club)
    {
        var member = campus.Roster[seat] with { Club = club };
        campus.Roster[seat] = member;

        return member;
    }

    internal RosterMember? ApplyCampusRecruitment(ClassData campus, CampusSocialOutcome outcome, CampusRecruitmentMilestone milestone)
    {
        if (outcome is not { Action: (int)CampusAction.RecruitToClub, Response: (int)CampusResponse.Accepted })
            return null;

        int playerSeat = milestone switch
        {
            CampusRecruitmentMilestone.Accepted => outcome.RecipientSeat,
            CampusRecruitmentMilestone.ReplyClosed => outcome.InitiatorSeat,
            _ => throw new ArgumentOutOfRangeException(nameof(milestone)),
        };

        return playerSeat == campus.PlayerSeat ? ChangeCampusClub(campus, outcome.RecipientSeat, campus.Roster[outcome.InitiatorSeat].Club) : null;
    }
}
