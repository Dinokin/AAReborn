internal sealed class CampusManualSlap(int initiator, int recipient)
{
    internal int Initiator
    {
        get;
    } = initiator;
    internal int Recipient
    {
        get;
    } = recipient;
    internal bool Completed
    {
        get; set;
    }
}

internal sealed partial class CampusSocialState
{
    internal bool CanBeginManualPublicSlap(int initiator, int recipient)
    {
        return recipient == _playerSeat && initiator != recipient &&
        !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
        _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) &&
        !CampusSocialRules.AdditionalFlag("disable_violence") && GetRules() is not null;
    }

    internal CampusManualSlap? BeginManualPublicSlap(int initiator, int recipient)
    {
        if (!CanBeginManualPublicSlap(initiator, recipient))
        {
            return null;
        }

        var actor = _actors[initiator];
        var victim = _actors[recipient];
        //459B60:455610 once, then4561F0 writes28 to both owners. The manual
        //stream skips43C610, including its Ignore888 branch and action tally.
        actor.RecordEvent(0, 1, recipient);
        victim.RecordEvent(0, 1, initiator);
        actor.RecordEvent(1, 1, recipient);
        victim.RecordEvent(1, 1, initiator);
        actor.RecordEvent(
            28,
            0,
            initiator,
            recipient);
        victim.RecordEvent(
            28,
            0,
            initiator,
            recipient);
        actor.RefreshContactHistory(recipient);
        victim.RefreshContactHistory(initiator);

        return new(initiator, recipient);
    }

    internal bool CompleteManualPublicSlap(CampusManualSlap slap, Func<int> draw)
    {
        if (slap.Completed || !_actors.TryGetValue(slap.Initiator, out var actor) ||
            !_actors.TryGetValue(slap.Recipient, out var victim) || GetRules() is not { } rules)
        {
            return false;
        }

        slap.Completed = true;
        //459D40 completes after the NPC one-shot line: player-owned relation
        //first, NPC-owned relation second, then player mood and NPC mood.
        int actorRow = victim.HasTrait(31) ? 172 : 171;
        int victimRow = actor.HasTrait(31) ? 172 : 171;
        rules.ApplyRelationship(
            victimRow,
            4,
            victim,
            actor,
            _relationships[(slap.Recipient, slap.Initiator)],
            draw);
        rules.ApplyRelationship(
            actorRow,
            0,
            actor,
            victim,
            _relationships[(slap.Initiator, slap.Recipient)],
            draw);
        int victimMoodRow = 176;
        if (victim.HasTrait(31))
        {
            victimMoodRow = 177;
        }

        int actorMoodRow = 176;
        if (actor.HasTrait(31))
        {
            actorMoodRow = 177;
        }

        rules.ApplyMood(
            victimMoodRow,
            9,
            victim,
            draw,
            actor);
        rules.ApplyMood(
            actorMoodRow,
            0,
            actor,
            draw,
            victim);
        victim.SetOpinion(slap.Initiator, 0x4e, true);
        actor.RefreshContactHistory(slap.Recipient);
        victim.RefreshContactHistory(slap.Initiator);
        victim.RefreshGrievance(slap.Initiator);

        return true;
    }
}
