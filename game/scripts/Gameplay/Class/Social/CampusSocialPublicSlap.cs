using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal bool CanResolvePublicSlap(int initiator, int recipient) => initiator != recipient &&
        _actors.ContainsKey(initiator) &&
        _actors.TryGetValue(recipient, out Actor? responder) &&
        !CampusSocialRules.AdditionalFlag("disable_violence") &&
        GetRules() is not null &&
        // 43C610's matching Ignore history takes a separate888 continuation.
        // That branch must not be converted into an automatically completed slap.
        !responder.HasAcceptedIgnoreRequest(initiator);

    internal CampusSocialOutcome? ResolvePublicSlap(int initiator, int recipient, Func<int> draw)
    {
        if (!CanResolvePublicSlap(initiator, recipient))
            return null;

        Actor actor = _actors[initiator];
        Actor recipientActor = _actors[recipient];
        CampusSocialRules rules = _rules!;
        // 43C610 calls455610 before the forced-response effect stage.
        RecordPublicPairContact(actor, recipientActor);
        int actorRow = recipientActor.HasTrait(31) ? 172 : 171;
        int otherRow = actor.HasTrait(31) ? 172 : 171;
        // 43C827..43C84A: initiator-owned relation first, then recipient-owned.
        rules.ApplyRelationship(actorRow, 0, actor, recipientActor, _relationships[(initiator, recipient)], draw);
        rules.ApplyRelationship(otherRow, 4, recipientActor, actor, _relationships[(recipient, initiator)], draw);
        // 53C7A0 tests the mood OWNER's Masochist flag, independently per role.
        var actorMoodRow = 176;

        if (actor.HasTrait(31))
            actorMoodRow = 177;

        var otherMoodRow = 176;

        if (recipientActor.HasTrait(31))
            otherMoodRow = 177;

        rules.ApplyMood(actorMoodRow, 0, actor, draw, recipientActor);
        rules.ApplyMood(otherMoodRow, 9, recipientActor, draw, actor);
        // 43DC30 performs a second455610, then4561F0 emits28 to both owners.
        RecordPublicPairContact(actor, recipientActor);
        actor.Status.RecordEvent(28, 0, initiator, recipient);
        recipientActor.Status.RecordEvent(28, 0, initiator, recipient);
        RecordPairAction(actor, recipientActor, (int)CampusAction.PublicSlap, 1);
        // 521560 writes the victim's4E opinion toward the initiating actor.
        recipientActor.SetOpinion(initiator, 0x4e, true);
        actor.RefreshContactHistory(recipient);
        recipientActor.RefreshContactHistory(initiator);
        recipientActor.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(actor, recipientActor, (int)CampusResponse.Accepted);

        // 43C610 bypasses587C00 for83: no response or ignore lottery.
        return new CampusSocialOutcome((int)CampusAction.PublicSlap, initiator, recipient, 1, 100, actorRow);
    }
}