using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal readonly record struct CampusConversationRequest(CampusAction Action, int InitiatorSeat, int RecipientSeat, int? AboutSeat);

internal readonly record struct CampusConversationContext(ClassData Class, CampusPeriod Period, int Room, int Occupants)
{
    internal int? MeetingRoom
    {
        get; init;
    }
    internal int? FollowRoom
    {
        get; init;
    }
    internal CampusDeferredCommand? DisplacedCommand
    {
        get; init;
    }
}

internal sealed class CampusConversationActions(CampusSocialState social)
{
    internal bool CanChoose(CampusConversationRequest request, CampusConversationContext context)
    {
        int action = (int)request.Action;
        switch (request.Action)
        {
            case >= CampusAction.RecruitToClub and <= CampusAction.BreakUp:
                return social.CanResolveRomance(action, request.InitiatorSeat, request.RecipientSeat, context.Class, context.Room);
            case >= CampusAction.Insult and <= CampusAction.ForceEncounter or >= CampusAction.Caress and <= CampusAction.MeetLater:
                return social.CanResolveConflict(action, request.InitiatorSeat, request.RecipientSeat, request.AboutSeat);
            default:
                return social.CanPlayerConverse(action, request.RecipientSeat, request.AboutSeat);
        }
    }

    internal CampusSocialOutcome? ResolvePlayer(CampusConversationRequest request, CampusConversationContext context, Action<CampusSocialOutcome> beforeEffects)
    {
        int action = (int)request.Action;
        switch (request.Action)
        {
            case CampusAction.NeverMind:
                return null;
            case >= CampusAction.RecruitToClub and <= CampusAction.BreakUp:
                return social.ResolveRomance(action, request.InitiatorSeat, request.RecipientSeat, context.Class, context.Room, beforeEffects: beforeEffects);
            case >= CampusAction.Insult and <= CampusAction.ForceEncounter or >= CampusAction.Caress and <= CampusAction.MeetLater:
                return social.ResolveConflict(action, request.InitiatorSeat, request.RecipientSeat, request.AboutSeat, meetingRoom: context.MeetingRoom,
                    beforeEffects: beforeEffects, conversationRoom: context.Room, cycleDay: context.Class.CycleDay, roomOccupants: context.Occupants);
            default:
                return social.ResolvePlayerConversation(action, request.RecipientSeat, request.AboutSeat, context.Class, context.Period, beforeEffects);
        }
    }

    internal CampusSocialOutcome? ResolveIncoming(CampusConversationRequest request, CampusConversationContext context, CampusResponse response, Action<CampusSocialOutcome>? beforeRomanceEffects = null)
    {
        int action = (int)request.Action;
        switch (request.Action)
        {
            case >= CampusAction.RecruitToClub and <= CampusAction.BreakUp:
                return social.ResolveRomance(action, request.InitiatorSeat, request.RecipientSeat, context.Class, context.Room, beforeEffects: beforeRomanceEffects, playerResponseOverride: (int)response);
            // Reaction tokens 14 and 15 use the same response and effect family as the player menu.
            case CampusAction.Insult:
            case CampusAction.Fight:
            case CampusAction.GoAway:
            case CampusAction.FollowMe:
            case CampusAction.MeetLater:
            case >= CampusAction.Caress and <= CampusAction.Kiss:
            case var _ when CampusSocialState.IsEncounterConversation(action) || CampusSocialState.IsRequestConversation(action):
                return social.ResolveConflict(action, request.InitiatorSeat, request.RecipientSeat, subject: request.AboutSeat,
                    playerResponse: (int)response, conversationRoom: context.Room, cycleDay: context.Class.CycleDay, roomOccupants: context.Occupants, details: context.Class, period: context.Period,
                    meetingRoom: context.MeetingRoom, displacedCommand: context.DisplacedCommand);
            default:
                return social.ResolveIncomingConversation(action, request.InitiatorSeat, request.AboutSeat, (int)response, context.Class, context.Period);
        }
    }

    internal CampusSocialOutcome? ResolveNpc(CampusConversationRequest request, CampusConversationContext context, Func<int> draw, Action<CampusSocialOutcome> beforeEffects)
    {
        int action = (int)request.Action;
        switch (request.Action)
        {
            case CampusAction.SpecialDoorEncounter:
                return social.ResolveSpecialDoor(request, context, draw, beforeEffects);
            case CampusAction.Confess:
                return social.ResolveRomance(action, request.InitiatorSeat, request.RecipientSeat, context.Class, context.Room, draw: draw, beforeEffects: beforeEffects);
            case CampusAction.FollowMe:
            case CampusAction.MeetLater:
            case var _ when CampusSocialState.IsEncounterConversation(action) || CampusSocialState.IsRequestConversation(action):
                return social.ResolveConflict(action, request.InitiatorSeat, request.RecipientSeat, subject: request.AboutSeat, draw: draw,
                    beforeEffects: beforeEffects, conversationRoom: context.Room, cycleDay: context.Class.CycleDay, roomOccupants: context.Occupants, details: context.Class, period: context.Period,
                    meetingRoom: context.MeetingRoom, displacedCommand: context.DisplacedCommand, ordinaryFollowRoom: context.FollowRoom);
            default:
                return request.AboutSeat is { } aboutSeat
                    ? social.ResolveAbout(action, request.InitiatorSeat, request.RecipientSeat, aboutSeat, draw, beforeEffects)
                    : social.ResolveNpcConversation(action, request.InitiatorSeat, request.RecipientSeat, context.Class, context.Period, draw, beforeEffects);
        }
    }
}
