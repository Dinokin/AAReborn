using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal sealed record CampusRosterRemoval(StationDeparture? Departure, bool StopPursuit);

internal sealed partial class CampusSimulation
{
    internal ClassData? ApplyModuleRoster()
    {
        // DEVIATION: AA2U mutates seats immediately. Wait until the activity releases its participants so delayed callbacks cannot target a removed or replacement character.
        if (PlayerBusy || World.PlayerTravel.InDoorway || Activities.Outing is not null || Activities.IncomingGroup is not null || Activities.Departure is not null || Fight is not null || GroupEncounterApproach is not null)
            return null;

        return _session.ApplyModuleCampusRoster();
    }

    internal bool ApplyModuleCharacter(int seat, RosterMember member)
    {
        if (Details.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
            return false;

        Details.Roster[seat] = member;

        return true;
    }

    internal RosterMember? ReconcileRoster(ClassData roster, RosterMember currentPlayer, Action<int, CampusRosterRemoval> presentRemoval, Action stopWalking)
    {
        int previousSeat = Details.PlayerSeat;

        foreach ((int seat, RosterMember member) in Details.Roster.ToArray())
        {
            if (roster.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
                presentRemoval(seat, RemoveMember(seat));
        }

        foreach ((int seat, RosterMember member) in roster.Roster)
        {
            if (!Details.Roster.ContainsKey(seat))
                World.AddModuleClassmate(seat, member, Clock.Period);
        }

        int playerSeat = roster.PlayerSeat;

        if (!roster.Roster.TryGetValue(playerSeat, out RosterMember? player) || (playerSeat == previousSeat && player.CharacterId == currentPlayer.CharacterId))
            return null;

        stopWalking();
        World.SelectModulePlayer(previousSeat, new SelectedPlayerIdentity(playerSeat, player.CharacterId));
        Autonomy?.TakeManualPlayerControl();

        return player;
    }

    internal CampusRosterRemoval? CompleteSpecialRemoval(CampusSpecialRemoval removal) => _session.CompleteSpecialRemoval(removal) ? RemoveMember(removal.Seat) : null;

    private CampusRosterRemoval RemoveMember(int seat)
    {
        World.RemoveClassmate(seat, Autonomy);
        StationDeparture? departure = Activities.CancelOutingDeparture(seat);
        bool stopPursuit = World.PlayerTravel.PursuitSeat == seat;
        World.PlayerTravel.ClearQueuedPursuit(seat);

        return new CampusRosterRemoval(departure, stopPursuit);
    }
}