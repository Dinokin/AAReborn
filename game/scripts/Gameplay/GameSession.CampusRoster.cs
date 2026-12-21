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
    ReplyClosed
}

internal sealed record CampusRosterRemoval(StationDeparture? Departure, bool StopPursuit);

public partial class GameSession
{
    private readonly Queue<ModuleRosterCommand> _moduleRosterChanges = [];
    private bool _applyingModuleRoster;


    internal void SelectModulePlayer(AauTriggerEvent signal, int seat)
    {
        ChangeModuleRoster(signal, seat, AauModuleRosterOperation.SelectPlayer);
    }

    internal void KickModuleMember(AauTriggerEvent signal, int seat)
    {
        ChangeModuleRoster(signal, seat, AauModuleRosterOperation.Kick);
    }

    internal void AddModuleMember(AauTriggerEvent signal, int seat, bool female, string filename)
    {
        if (seat is < 0 or >= SeatCount)
            return;

        if (CharacterCards.FindTransferCard(Assets.DataDirectory, female, filename) is { Member: var member })
            ChangeModuleRoster(signal, seat, AauModuleRosterOperation.Add, member);
    }

    internal void RestoreModuleMember(int seat, AauRosterReturnCard returning)
    {
        if (_active is null || _active.Roster.ContainsKey(seat) || _active.Roster.Values.Any(member => member.CharacterId == returning.CharacterId))
            return;

        if (CharacterCards.FindTransferCard(Assets.DataDirectory, returning.Female, returning.FileName, MatchesSource) is not { Member: var member })
            return;

        try
        {
            SetMember(seat, member with
            {
                CharacterId = returning.CharacterId
            });
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // The pending return remains available when the card's assets cannot be installed yet.
        }

        bool MatchesSource(RosterMember candidate) => candidate.NativeCard is { } nativeCard && AauModuleCompatibility.SourceCardFingerprint(nativeCard) == returning.SourceFingerprint;
    }

    private void ChangeModuleRoster(AauTriggerEvent signal, int seat, AauModuleRosterOperation operation, RosterMember? replacement = null)
    {
        // DEVIATION: AA2U changes the native class immediately. Commit campus changes between scheduler ticks so gameplay and the scene adopt the same roster.
        bool defer = _phase == ClassPhase.Campus && Social.SchoolDay is not null && !_applyingModuleRoster;
        AauModuleRosterChange? previous = defer ? _moduleRosterChanges.LastOrDefault(ChangesThisSeat)?.Change : null;
        Guid? occupant = previous is null ? ModuleMemberAt(seat)?.CharacterId : previous.Replacement?.CharacterId;

        if (occupant is null && operation != AauModuleRosterOperation.Add)
            return;

        var change = new AauModuleRosterChange(operation, seat, occupant, replacement);

        if (defer)
            _moduleRosterChanges.Enqueue(new ModuleRosterCommand(change, signal));
        else
            CommitModuleRosterChange(change);

        bool ChangesThisSeat(ModuleRosterCommand pending) =>
            // A single event may transfer a card and select it immediately afterward.
            ReferenceEquals(pending.Signal, signal) && pending.Change.Seat == seat && pending.Change.Operation != AauModuleRosterOperation.SelectPlayer;
    }

    private void CommitModuleRosterChange(AauModuleRosterChange change)
    {
        if (ModuleMemberAt(change.Seat)?.CharacterId != change.Occupant)
            return;

        switch (change.Operation)
        {
            case AauModuleRosterOperation.SelectPlayer:
                SelectPlayer(change.Seat);

                break;
            case AauModuleRosterOperation.Kick:
                if (_phase != ClassPhase.Campus || _active is { Roster.Count: > 1 })
                    RemoveMember(change.Seat);

                break;
            case AauModuleRosterOperation.Add:
                SetMember(change.Seat, change.Replacement!);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }
    }

    internal AauModuleRosterChange[] CaptureModuleRosterChanges()
    {
        return _moduleRosterChanges.Select(static command => command.Change).ToArray();
    }

    internal void RestoreModuleRosterChanges(IReadOnlyList<AauModuleRosterChange> changes)
    {
        foreach (AauModuleRosterChange change in changes)
            _moduleRosterChanges.Enqueue(new ModuleRosterCommand(change, null));
    }

    internal ClassData? ApplyModuleCampusRoster()
    {
        if (_moduleRosterChanges.Count == 0)
            return null;

        _applyingModuleRoster = true;

        try
        {
            while (_moduleRosterChanges.TryDequeue(out ModuleRosterCommand? change))
                CommitModuleRosterChange(change.Change);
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
        StationDeparture? departure = activities.CancelOutingDeparture(seat);
        bool stopPursuit = world.PlayerTravel.PursuitSeat == seat;
        world.PlayerTravel.ClearQueuedPursuit(seat);

        return new CampusRosterRemoval(departure, stopPursuit);
    }

    internal RosterMember? ChangeCampusClub(ClassData campus, int seat, int club)
    {
        if (!campus.Roster.TryGetValue(seat, out RosterMember? current) || _active?.Roster.GetValueOrDefault(seat)?.CharacterId != current.CharacterId)
            return null;

        RosterMember member = current with
        {
            Club = club
        };

        if (!SetMember(seat, member))
            return null;

        campus.Roster[seat] = member;

        return member;
    }

    internal static RosterMember ChangeLocalCampusClub(ClassData campus, int seat, int club)
    {
        RosterMember member = campus.Roster[seat] with
        {
            Club = club
        };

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
            _ => throw new ArgumentOutOfRangeException(nameof(milestone))
        };

        return playerSeat == campus.PlayerSeat ? ChangeCampusClub(campus, outcome.RecipientSeat, campus.Roster[outcome.InitiatorSeat].Club) : null;
    }

    private sealed record ModuleRosterCommand(AauModuleRosterChange Change, AauTriggerEvent? Signal);
}