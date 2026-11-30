namespace AAReborn.Gameplay.Class.Social;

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
        !GameSession.EffectiveAutoPlayer &&
        _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) &&
        !CampusSocialRules.AdditionalFlag("disable_violence") && GetRules() is not null;
    }

    internal CampusManualSlap? BeginManualPublicSlap(int initiator, int recipient)
    {
        if (!CanBeginManualPublicSlap(initiator, recipient))
        {
            return null;
        }

        const int firstContactHistorySlot = 0;
        const int secondContactHistorySlot = 1;
        const int publicSlapEvent = 28;
        var actor = _actors[initiator];
        var victim = _actors[recipient];
        //459B60:455610 once, then4561F0 writes28 to both owners. The manual
        //stream skips43C610, including its Ignore888 branch and action tally.
        actor.Status.RecordEvent(firstContactHistorySlot, 1, recipient);
        victim.Status.RecordEvent(firstContactHistorySlot, 1, initiator);
        actor.Status.RecordEvent(secondContactHistorySlot, 1, recipient);
        victim.Status.RecordEvent(secondContactHistorySlot, 1, initiator);
        actor.Status.RecordEvent(
            publicSlapEvent,
            0,
            initiator,
            recipient);
        victim.Status.RecordEvent(
            publicSlapEvent,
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

        const int masochistSlapTrait = 31;
        const int ordinarySlapRelationshipRow = 171;
        const int alternateSlapRelationshipRow = 172;
        const int ordinarySlapMoodRow = 176;
        const int alternateSlapMoodRow = 177;
        const int publicSlapOpinionOffset = 0x4e;
        slap.Completed = true;
        //459D40 completes after the NPC one-shot line: player-owned relation
        //first, NPC-owned relation second, then player mood and NPC mood.
        int actorRow = victim.HasTrait(masochistSlapTrait) ? alternateSlapRelationshipRow : ordinarySlapRelationshipRow;
        int victimRow = actor.HasTrait(masochistSlapTrait) ? alternateSlapRelationshipRow : ordinarySlapRelationshipRow;
        var victimRelation = _relationships[(slap.Recipient, slap.Initiator)];
        rules.ApplyRelationship(
            victimRow,
            RecipientRelationshipBlock,
            victim,
            actor,
            victimRelation,
            draw);
        var actorRelation = _relationships[(slap.Initiator, slap.Recipient)];
        rules.ApplyRelationship(
            actorRow,
            InitiatorRelationshipBlock,
            actor,
            victim,
            actorRelation,
            draw);
        int victimMoodRow = ordinarySlapMoodRow;
        if (victim.HasTrait(masochistSlapTrait))
        {
            victimMoodRow = alternateSlapMoodRow;
        }

        int actorMoodRow = ordinarySlapMoodRow;
        if (actor.HasTrait(masochistSlapTrait))
        {
            actorMoodRow = alternateSlapMoodRow;
        }

        rules.ApplyMood(
            victimMoodRow,
            RecipientMoodBlock,
            victim,
            draw,
            actor);
        rules.ApplyMood(
            actorMoodRow,
            InitiatorMoodBlock,
            actor,
            draw,
            victim);
        victim.SetOpinion(slap.Initiator, publicSlapOpinionOffset, true);
        actor.RefreshContactHistory(slap.Recipient);
        victim.RefreshContactHistory(slap.Initiator);
        victim.RefreshGrievance(slap.Initiator);

        return true;
    }
}
