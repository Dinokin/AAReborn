using AAReborn.Gameplay.Actions;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    internal CampusConversationReservation Reservation => _session.Reservation(_encounterInterruption is not null, _publicSlap, IsPromisedDate);
}
