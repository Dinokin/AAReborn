using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal CampusSocialOutcome? ResolvePublicConflict(
        int actionId,
        int initiator,
        int recipient,
        Func<int> draw,
        int conversationRoom,
        int cycleDay,
        int roomOccupants,
        Action<CampusSocialOutcome>? beforeEffects = null,
        int? subject = null)
    {
        if (actionId is not ((int)CampusAction.Insult or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or (int)CampusAction.GoAway) || !CanResolveConflict(
            actionId,
            initiator,
            recipient,
            subject) ||
            HasFightIgnoreHistory(recipient, initiator))
        {
            return null;
        }

        RecordPublicPairContact(initiator, recipient); //43C610→455610.
        var outcome = ResolveConflict(
            actionId,
            initiator,
            recipient,
            subject,
            draw: draw,
            conversationRoom: conversationRoom,
            cycleDay: cycleDay,
            roomOccupants: roomOccupants,
            beforeOutcomeHistory: preHistoryOutcome =>
        {
            //587C00 applies relationship/mood effects before43E600 selects
            //the voices.43DC30 then contacts the pairs before455760 tallies.
            beforeEffects?.Invoke(preHistoryOutcome);
            RecordConversationContact(initiator, recipient); // 43CC2F and 43CC54 refresh both contact opinions.
            if (subject is { } subjectSeat)
            {
                //43DC30 also contacts the named subject with both speakers.
                foreach (int speaker in new[]
                {
                    initiator,
                    recipient
                })
                {
                    RecordPublicPairContact(speaker, subjectSeat);
                    _actors[speaker].RefreshContactHistory(subjectSeat);
                    _actors[subjectSeat].RefreshContactHistory(speaker);
                }
            }
        });

        if (outcome is not null)
            RefreshEncounterOpinions(_actors[initiator], _actors[recipient]);

        return outcome;
    }

    private void RecordPublicPairContact(int initiator, int recipient)
    {
        _actors[initiator].Status.RecordEvent(0, 1, recipient);
        _actors[recipient].Status.RecordEvent(0, 1, initiator);
        _actors[initiator].Status.RecordEvent(1, 1, recipient);
        _actors[recipient].Status.RecordEvent(1, 1, initiator);
    }
}
