using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay;

internal enum CampusRecruitmentMilestone
{
    Accepted,
    ReplyClosed,
}

internal sealed record CampusRosterRemoval(StationDeparture? Departure, bool StopPursuit);

public partial class GameSession
{
    internal static bool UpdateLiveCampusMember(ClassData campus, int seat, RosterMember member)
    {
        if (campus.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
            return false;

        campus.Roster[seat] = member;
        return true;
    }

    internal bool CompleteCampusSpecialRemoval(CampusSpecialRemoval removal, ClassData campus, CampusAutonomy? autonomy)
    {
        var activity = autonomy?.ReadAiActivity(removal.Seat);
        int target = activity?.ControllerTargetSeat is { } seat && campus.Roster.ContainsKey(seat) ? seat : -1;
        return CompleteSpecialRemoval(removal, new AauCardExpulsion(target, activity?.ActionId ?? (int)CampusAction.None));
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
