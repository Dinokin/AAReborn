using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay;

internal enum CampusRecruitmentMilestone
{
    Accepted,
    ReplyClosed
}

public partial class GameSession
{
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
}