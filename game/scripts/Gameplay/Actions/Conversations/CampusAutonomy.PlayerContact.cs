using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal enum CampusPlayerContactStatus
{
    Unavailable,
    Available,
    Interruptible
}

internal readonly record struct CampusPlayerContact(CampusPlayerContactStatus Status, int? PartnerSeat = null);

internal sealed partial class CampusAutonomy
{
    internal CampusPlayerContactStatus ReadPlayerContactStatus(int seat)
    {
        if (ReadPlayerContactActivity(seat) is not { } activity)
            return CampusPlayerContactStatus.Unavailable;

        return activity is { ControllerTargetSeat: not null, AiState: (int)CampusAiState.ContactRecipient or (int)CampusAiState.Executing } ? CampusPlayerContactStatus.Interruptible : CampusPlayerContactStatus.Available;
    }

    internal CampusPlayerContact ResolvePlayerContact(int seat, int currentRoom)
    {
        if (ReadPlayerContactActivity(seat) is not { } activity || activity.RoomId != currentRoom || !CanStartPlayerActivity(seat) || _routines.GetValueOrDefault(seat)?.OrdinaryLink is { PendingInitialization: true } || (activity.AiState == (int)CampusAiState.ContactPursuit && !CanReceiveOrdinaryContact(seat, activity)) || (CampusAction)activity.ActionId is CampusAction.RevealPregnancy or CampusAction.GustOfWind or CampusAction.ThreeCharacterEncounter)
            return new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);

        if (activity.AiState == (int)CampusAiState.TargetTracking && activity.ControllerTargetSeat != _class.PlayerSeat && activity.LinkedPartnerSeat == NoActivitySeat && activity.ActionId != (int)CampusAction.Stalk)
            return new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);

        if (activity.AiState != (int)CampusAiState.Executing)
            return new CampusPlayerContact(CampusPlayerContactStatus.Available);

        if (activity.ControllerTargetSeat is not { } partner || partner == _class.PlayerSeat || ActiveConversation(seat) is not { } routine || (CampusSocialState.IsEncounterConversation(routine.Plan.Action) && !_npcEncounters.ContainsKey(routine)))
            return new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);

        CampusAiActivity partnerActivity = ReadAiActivity(partner);

        return partnerActivity is { AiState: (int)CampusAiState.Executing } && partnerActivity.RoomId == currentRoom && partnerActivity.ControllerTargetSeat == seat ? new CampusPlayerContact(CampusPlayerContactStatus.Interruptible, partner) : new CampusPlayerContact(CampusPlayerContactStatus.Unavailable);
    }

    private CampusAiActivity? ReadPlayerContactActivity(int seat)
    {
        if (!_class.Roster.ContainsKey(seat) || _world.Location(seat) is not { } location || CampusRoomId.IsPrivateRoom(location.Room) || _social.ActorAt(seat)?.IsNpcInteractionLocked == true || IsRecoveringFromFall(seat) || _routines.GetValueOrDefault(seat) is { AutomaticPartingDeparture: true } or { PublicReactionEscape: true } || ContactForSeat(seat) is { ControllerStarting: false })
            return null;

        CampusAiActivity activity = ReadAiActivity(seat);

        // 4E1DC0 and 5745E0 both reject the activity hold set by 59FC10.
        if (activity.PreserveActivity || activity.AiState == (int)CampusAiState.ContactInitiator || activity.HasGroupEncounterPairContext)
            return null;

        return (CampusAction)activity.ActionId switch
        {
            CampusAction.ContestConversation or CampusAction.ConversationIntervention or CampusAction.FightIntervention or CampusAction.ContestEncounter or CampusAction.EncounterObserved or CampusAction.SpecialDoorEncounter or CampusAction.PromisedDate => null,
            _ => activity
        };
    }
}