using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal int? ModulePursuitTarget => _world.PlayerTravel.PursuitSeat;

    internal int? ModuleTalkAbout(int seat) => _routines.GetValueOrDefault(seat)?.Plan.AboutSeat;

    internal int? ModuleDestination(int seat) => _routines.TryGetValue(seat, out Routine? routine) ? routine.Plan.Room : null;

    internal bool RequestModuleRoutineCancellation(CampusSocialState.Actor actor)
    {
        if (!_routines.TryGetValue(actor.Seat, out Routine? routine))
            return false;

        // DEVIATION: the original clears the NPC status immediately; defer cleanup so a room-entry trigger cannot tear down a routine while it is moving.
        routine.ModuleCancellation = actor.CharacterId;

        return true;
    }

    private bool FinishModuleCancellation(Routine routine)
    {
        if (routine.ModuleCancellation is not { } character)
            return false;

        routine.ModuleCancellation = null;

        if (_routines.GetValueOrDefault(routine.Seat) != routine)
            return true;

        if (_social.ActorAt(routine.Seat)?.CharacterId != character)
            return false;

        Finish(routine);

        return true;
    }

    private void EndModuleConversation(Routine routine)
    {
        if (routine.ActiveModuleConversation is not { } conversation)
            return;

        routine.ActiveModuleConversation = null;

        if (routine.EncounterOutcome is { Response: (int)CampusResponse.Accepted } outcome)
            _social.Modules?.EndConversationPair(routine.Seat, conversation.Recipient, conversation.Action, outcome);
        else
            _social.Modules?.EndConversationPair(routine.Seat, conversation.Recipient, conversation.Action);

        if (conversation.Third is { } third)
            _social.Modules?.EndConversation(third, -1, conversation.Action);
    }

    private sealed record ActiveTalk(int Recipient, int Action, int? Third);
}