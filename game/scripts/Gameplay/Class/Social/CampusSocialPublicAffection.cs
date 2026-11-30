using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int PublicHugWitnessHistory = 10;
    private const int PublicKissWitnessHistory = 9;
    private const int PublicTouchWitnessHistory = 11;
    internal const int MassageWitnessHistoryType = 12;
    private const int KissHistory = 4;

    internal void RecordManualKiss(int initiator, int recipient)
    {
        _actors[initiator].Status.RecordEvent(KissHistory, 0, recipient);
        _actors[recipient].Status.RecordEvent(KissHistory, 0, initiator);
    }

    internal bool CanResolvePublicAffection(int action, int initiator, int recipient)
    {
        return action is >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug && !CampusSocialRules.AdditionalFlag("disable_close_contact") &&
        CanResolveConflict(action, initiator, recipient) && !HasFightIgnoreHistory(recipient, initiator);
    }

    internal CampusSocialOutcome? ResolvePublicAffection(
        int action,
        int initiator,
        int recipient,
        Func<int> draw,
        int conversationRoom,
        int cycleDay,
        int roomOccupants,
        Action<CampusSocialOutcome> beforeOutcomeHistory,
        ClassData? details = null,
        CampusPeriod period = CampusPeriod.Home)
    {
        if (!CanResolvePublicAffection(action, initiator, recipient))
        {
            return null;
        }

        RecordPublicPairContact(_actors[initiator], _actors[recipient]);

        var outcome = ResolveConflict(
            action,
            initiator,
            recipient,
            draw: draw,
            beforeOutcomeHistory: preHistoryOutcome =>
            {
                beforeOutcomeHistory(preHistoryOutcome);
                RecordConversationContact(initiator, recipient); // 43CC2F and 43CC54 follow the public contact history.
            },
            conversationRoom: conversationRoom,
            cycleDay: cycleDay,
            roomOccupants: roomOccupants,
            details: details,
            period: period);

        if (outcome is not null)
            RefreshEncounterOpinions(_actors[initiator], _actors[recipient]);

        return outcome;
    }

    internal void RecordPublicAffectionWitness(
        int observer,
        int action,
        int visible,
        int partner)
    {
        if (action is (int)CampusAction.Hug or (int)CampusAction.Kiss or (int)CampusAction.Touch or (int)CampusAction.RequestHug or (int)CampusAction.RequestKiss && observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            int witnessHistoryType = action switch
            {
                (int)CampusAction.Hug or (int)CampusAction.RequestHug => PublicHugWitnessHistory,
                (int)CampusAction.Kiss or (int)CampusAction.RequestKiss => PublicKissWitnessHistory,
                (int)CampusAction.Touch => PublicTouchWitnessHistory,
                _ => throw new InvalidOperationException()
            };
            actor.Status.RecordEvent(
                witnessHistoryType,
                0,
                visible,
                partner);
        }
    }

    internal void RecordMassageWitness(int observer, int visible, int partner)
    {
        _actors[observer].Status.RecordEvent(MassageWitnessHistoryType, 0, visible, partner);
    }
}
