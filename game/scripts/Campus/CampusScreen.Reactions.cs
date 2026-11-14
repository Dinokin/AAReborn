public partial class CampusScreen
{
    private const int PublicNavigationRoomCount = 40;

    private bool HandleIncomingReaction(CampusSocialOutcome outcome)
    {
        if (outcome.Action is not ((int)CampusAction.Insult or (int)CampusAction.GoAway) || outcome.RecipientSeat != _details.PlayerSeat ||
            outcome.InitiatorSeat == _details.PlayerSeat)
        {
            return false;
        }
        // 5A85D0 assigns movement2 and the MP_tousou destination to the
        // dismissed participant, including the manually controlled player.
        if (outcome is { Action: (int)CampusAction.GoAway, Response: (int)CampusResponse.Accepted })
        {
            int destination = _room.DismissalRoom(_currentRoom);
            if (destination is >= 0 and < PublicNavigationRoomCount && destination != _currentRoom)
            {
                WalkTo(destination);
            }
        }

        return true;
    }
}
