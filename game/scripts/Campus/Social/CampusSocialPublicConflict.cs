internal sealed partial class CampusSocialState
{
    internal CampusSocialOutcome? ResolvePublicConflict(
        int action,
        int initiator,
        int recipient,
        Func<int> draw,
        int room,
        int cycleDay,
        int roomOccupants,
        Action<CampusSocialOutcome>? beforeEffects = null,
        int? subject = null)
    {
        if (action is not ((int)CampusAction.Insult or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or (int)CampusAction.GoAway) || !CanResolveConflict(
            action,
            initiator,
            recipient,
            subject) ||
            HasFightIgnoreHistory(recipient, initiator))
        {
            return null;
        }

        RecordPublicPairContact(initiator, recipient); //43C610→455610.
        var outcome = ResolveConflict(
            action,
            initiator,
            recipient,
            subject,
            draw: draw,
            conversationRoom: room,
            cycleDay: cycleDay,
            roomOccupants: roomOccupants,
            beforeOutcomeHistory: result =>
        {
            //587C00 applies relationship/mood effects before43E600 selects
            //the voices.43DC30 then contacts the pairs before455760 tallies.
            beforeEffects?.Invoke(result);
            RecordPublicPairContact(initiator, recipient); //43DC30→455610.
            if (subject is { } third)
            {
                //43DC30 also contacts the named subject with both speakers.
                foreach (int speaker in new[]
                {
                    initiator,
                    recipient
                })
                {
                    RecordPublicPairContact(speaker, third);
                    _actors[speaker].RefreshContactHistory(third);
                    _actors[third].RefreshContactHistory(speaker);
                }
            }
        });

        return outcome;
    }

    private void RecordPublicPairContact(int initiator, int recipient)
    {
        _actors[initiator].RecordEvent(0, 1, recipient);
        _actors[recipient].RecordEvent(0, 1, initiator);
        _actors[initiator].RecordEvent(1, 1, recipient);
        _actors[recipient].RecordEvent(1, 1, initiator);
    }
}
