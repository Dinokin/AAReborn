using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Cards;

namespace AAReborn.Gameplay;

public partial class GameSession
{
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

    public void RemoveMember(int seat)
    {
        if (ModuleMemberAt(seat) is { } departing)
            TryRemoveMember(seat, departing.CharacterId);
    }

    private bool TryRemoveMember(int seat, Guid characterId)
    {
        if (!PrepareModuleRemoval(seat, characterId))
            return false;

        _active!.Roster.Remove(seat);
        SynchronizeRoster();

        return true;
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

    private void SynchronizeRoster(bool newcomers = false)
    {
        Social.SyncRoster(_active, newcomers);
        Modules?.Synchronize(_active!);
    }
}