using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal enum EncounterInterruptionRole
    {
        Observer = 0,
        Target = 1,
        Other = 2,
    }

    private const int StopEncounterAction = 67;
    private const int EncounterFirstContactHistoryType = 0;
    private const int EncounterSecondContactHistoryType = 1;

    internal void RecordEncounterInterruptionContacts(int observer, int selected, int otherSeat)
    {
        foreach (var (firstSeat, secondSeat) in new[]
        {
            (observer, selected),
            (observer, otherSeat),
            (selected, otherSeat)
        })
        {
            foreach (int contactHistoryType in new[]
            {
                EncounterFirstContactHistoryType,
                EncounterSecondContactHistoryType
            })
            {
                _actors[firstSeat].Status.RecordEvent(contactHistoryType, 1, secondSeat);
                _actors[secondSeat].Status.RecordEvent(contactHistoryType, 1, firstSeat);
            }
        }
    }

    internal CampusConversationInterruptionOutcome? ResolveNpcEncounterInterruption(
        CampusEncounterInterruption interruption,
        CampusEncounterRequest original,
        Func<int> draw)
    {
        const int contestHistory = 25;
        const int contestedHistory = 26;
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        const int contestOtherOpinionOffset = 0x45;
        const int contestWinnerOpinionOffset = 0x46;
        const int contestResultCounter = 2;
        int actionId = interruption.ActionId;
        int observer = interruption.ObserverSeat;
        int selected = interruption.TargetSeat;
        int otherSeat = interruption.OtherSeat;
        if (!CanResolveConversationInterruption(
            actionId,
            observer,
            selected,
            otherSeat))
        {
            return null;
        }

        Actor[] roles = [_actors[observer], _actors[selected], _actors[otherSeat]];
        int controllerResponse = actionId == (int)CampusAction.ContestEncounter ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        bool targetHasAcceptedIgnoreRequest = roles[(int)EncounterInterruptionRole.Target].Events(ignoreRequestHistoryType).Any(
            ignoreRequestEvent => ignoreRequestEvent.Class < maximumHistoryClassExclusive && ignoreRequestEvent.Payload == 1 && ignoreRequestEvent.Matches(-1, selected, observer));
        if (!targetHasAcceptedIgnoreRequest)
        {
            Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
            roles[(int)EncounterInterruptionRole.Observer].Status.RecordAction(
                selected,
                actionId,
                controllerResponse,
                sent: true);
            roles[(int)EncounterInterruptionRole.Target].Status.RecordAction(
                observer,
                actionId,
                controllerResponse,
                sent: false);
            var interruptionHistoryKey = (observer, selected, actionId);
            _recent[interruptionHistoryKey] = _recent.GetValueOrDefault(interruptionHistoryKey).Add(controllerResponse);
            _daily[interruptionHistoryKey] = _daily.GetValueOrDefault(interruptionHistoryKey).Add(controllerResponse);
            roles[(int)EncounterInterruptionRole.Observer].RefreshContactHistory(selected);
            roles[(int)EncounterInterruptionRole.Target].RefreshContactHistory(observer);
            roles[(int)EncounterInterruptionRole.Target].RefreshGrievance(observer);
        }

        int contestResult = -1;
        int? winner = null;
        if (actionId == StopEncounterAction)
        {
            ApplyEffects();
        }

        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Other);
        Contact((int)EncounterInterruptionRole.Target, (int)EncounterInterruptionRole.Other);
        if (actionId == (int)CampusAction.ContestEncounter)
        {
            //43CE70 keeps5882E0's provisional effects and draws, then forces acceptance.
            if (ResolveConversationChallenge(
                observer,
                selected,
                otherSeat,
                draw,
                actionId) is null)
                return null;

            contestResult = ConversationContestResult(
                observer,
                selected,
                otherSeat,
                draw);
            if (contestResult is (int)EncounterInterruptionRole.Observer or (int)EncounterInterruptionRole.Target)
            {
                winner = contestResult == (int)EncounterInterruptionRole.Observer ? observer : selected;
                var losingActor = contestResult == (int)EncounterInterruptionRole.Observer ? roles[(int)EncounterInterruptionRole.Target] : roles[(int)EncounterInterruptionRole.Observer];
                losingActor.SetOpinion(otherSeat, contestOtherOpinionOffset, true);
                losingActor.RefreshGrievance(otherSeat);
                losingActor.SetOpinion(winner.Value, contestWinnerOpinionOffset, true);
                losingActor.RefreshGrievance(winner.Value);
            }

            ApplyEffects();
            roles[(int)EncounterInterruptionRole.Other].Status.RecordEvent(
                contestedHistory,
                winner ?? -1,
                selected,
                observer);
            roles[(int)EncounterInterruptionRole.Target].Status.RecordEvent(
                contestHistory,
                winner == observer ? 0 : winner == selected ? 1 : -1,
                otherSeat,
                selected);
            roles[(int)EncounterInterruptionRole.Observer].Status.RecordEvent(
                contestHistory,
                winner == selected ? 0 : winner == observer ? 1 : -1,
                otherSeat,
                observer);
            if (winner is { } victor)
            {
                _actors[victor].Status.IncrementFixedCounter(contestResultCounter);
            }

            foreach (var contactOwner in roles)
            {
                foreach (var recipient in roles)
                {
                    if (recipient != contactOwner)
                    {
                        contactOwner.RefreshContactHistory(recipient.Seat);
                    }
                }
            }
        }

        return new(
            actionId,
            observer,
            selected,
            otherSeat,
            controllerResponse,
            0,
            controllerResponse,
            contestResult,
            winner);

        void Contact(int firstRole, int secondRole)
        {
            foreach (int contactHistoryType in new[]
            {
                EncounterFirstContactHistoryType,
                EncounterSecondContactHistoryType
            })
            {
                roles[firstRole].Status.RecordEvent(contactHistoryType, 1, roles[secondRole].Seat);
                roles[secondRole].Status.RecordEvent(contactHistoryType, 1, roles[firstRole].Seat);
            }
        }

        void ApplyEffects()
        {
            int partnerSelection = contestResult switch
            {
                (int)EncounterInterruptionRole.Observer => (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Target => (int)EncounterInterruptionRole.Observer,
                _ => contestResult,
            };
            var outcome = new CampusEncounterInterruptionResult(
                interruption,
                controllerResponse,
                partnerSelection,
                winner,
                false);
            ApplyEncounterInterruption(
                outcome,
                original,
                draw);
        }
    }
}
