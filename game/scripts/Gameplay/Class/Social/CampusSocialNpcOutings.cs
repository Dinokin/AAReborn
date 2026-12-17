using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal int? ApplyNpcOuting(int action, int initiatorSeat, IReadOnlyList<int> participants, ClassData details, CampusPeriod period, Func<int> draw)
    {
        bool manualPlayer = !GameSession.EffectiveAutoPlayer;

        if (action is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke or >= 58 and <= 60) || (manualPlayer && (initiatorSeat == _playerSeat || participants.Contains(_playerSeat))) || !_actors.TryGetValue(initiatorSeat, out Actor? initiator))
            return null;

        CampusPeriod? absence = IsCampusTime(details, period) ? period : null;

        if (action >= 58)
            return ApplyGroup(action, initiatorSeat, participants, draw, absencePeriod: absence);

        Actor[] attendees = GroupAttendees(initiatorSeat, participants);

        return attendees.Length == 0 ? null : ApplyActivityOutcome(action, 3, initiator, attendees, draw, null, absence);
    }
}