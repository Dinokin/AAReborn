public partial class CampusScreen
{
    private bool HandleIncomingReaction(CampusSocialOutcome outcome)
    {
        if (outcome.Action is not (33 or 50) || outcome.RecipientSeat != _details.PlayerSeat ||
            outcome.InitiatorSeat == _details.PlayerSeat)
        {
            return false;
        }
        // 5A85D0 assigns movement2 and the MP_tousou destination to the
        // dismissed participant, including the manually controlled player.
        if (outcome is { Action: 50, Response: 1 })
        {
            int destination = _room.DismissalRoom(_currentRoom);
            if (destination is >= 0 and < 40 && destination != _currentRoom)
            {
                WalkTo(destination);
            }
        }

        return true;
    }
}
