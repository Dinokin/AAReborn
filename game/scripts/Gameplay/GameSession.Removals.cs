using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private const int MaximumRemovalReason = 2;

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
}