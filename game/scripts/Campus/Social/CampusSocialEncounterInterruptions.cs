internal sealed partial class CampusSocialState
{
    internal enum EncounterInterruptionRole
    {
        Observer = 0,
        Target = 1,
        Other = 2,
    }

    private const int EncounterInterruptionAction67 = 67;
    private const int EncounterFirstContactHistoryType = 0;
    private const int EncounterSecondContactHistoryType = 1;

    internal void RecordEncounterInterruptionContacts(int observer, int selected, int other)
    {
        foreach (var (first, second) in new[]
        {
            (observer, selected),
            (observer, other),
            (selected, other)
        })
        {
            foreach (int type in new[]
            {
                EncounterFirstContactHistoryType,
                EncounterSecondContactHistoryType
            })
            {
                _actors[first].RecordEvent(type, 1, second);
                _actors[second].RecordEvent(type, 1, first);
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
        const int agreementHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        const int contestOtherOpinionOffset = 0x45;
        const int contestWinnerOpinionOffset = 0x46;
        const int contestResultCounter = 2;
        int action = interruption.Action;
        int observer = interruption.ObserverSeat;
        int selected = interruption.TargetSeat;
        int other = interruption.OtherSeat;
        if (!CanResolveConversationInterruption(
            action,
            observer,
            selected,
            other))
        {
            return null;
        }

        Actor[] roles = [_actors[observer], _actors[selected], _actors[other]];
        int response = action == (int)CampusAction.ContestEncounter ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        bool ignored = roles[(int)EncounterInterruptionRole.Target].Events(agreementHistoryType).Any(
            entry => entry.Class < maximumHistoryClassExclusive && entry.Value == 1 && entry.Matches(-1, selected, observer));
        if (!ignored)
        {
            Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
            roles[(int)EncounterInterruptionRole.Observer].Status.RecordAction(
                selected,
                action,
                response,
                sent: true);
            roles[(int)EncounterInterruptionRole.Target].Status.RecordAction(
                observer,
                action,
                response,
                sent: false);
            var key = (observer, selected, action);
            _recent[key] = _recent.GetValueOrDefault(key).Add(response);
            _daily[key] = _daily.GetValueOrDefault(key).Add(response);
            roles[(int)EncounterInterruptionRole.Observer].RefreshContactHistory(selected);
            roles[(int)EncounterInterruptionRole.Target].RefreshContactHistory(observer);
            roles[(int)EncounterInterruptionRole.Target].RefreshGrievance(observer);
        }

        int result = -1;
        int? winner = null;
        if (action == EncounterInterruptionAction67)
        {
            ApplyEffects();
        }

        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Other);
        Contact((int)EncounterInterruptionRole.Target, (int)EncounterInterruptionRole.Other);
        if (action == (int)CampusAction.ContestEncounter)
        {
            //43CE70 keeps5882E0's provisional effects and draws, then forces acceptance.
            ResolveConversationChallenge(
                observer,
                selected,
                other,
                draw,
                action);
            result = ConversationContestResult(
                observer,
                selected,
                other,
                draw);
            if (result is (int)EncounterInterruptionRole.Observer or (int)EncounterInterruptionRole.Target)
            {
                winner = result == (int)EncounterInterruptionRole.Observer ? observer : selected;
                var loser = result == (int)EncounterInterruptionRole.Observer ? roles[(int)EncounterInterruptionRole.Target] : roles[(int)EncounterInterruptionRole.Observer];
                loser.SetOpinion(other, contestOtherOpinionOffset, true);
                loser.RefreshGrievance(other);
                loser.SetOpinion(winner.Value, contestWinnerOpinionOffset, true);
                loser.RefreshGrievance(winner.Value);
            }

            ApplyEffects();
            roles[(int)EncounterInterruptionRole.Other].RecordEvent(
                contestedHistory,
                winner ?? -1,
                selected,
                observer);
            roles[(int)EncounterInterruptionRole.Target].RecordEvent(
                contestHistory,
                winner == observer ? 0 : winner == selected ? 1 : -1,
                other,
                selected);
            roles[(int)EncounterInterruptionRole.Observer].RecordEvent(
                contestHistory,
                winner == selected ? 0 : winner == observer ? 1 : -1,
                other,
                observer);
            if (winner is { } victor)
            {
                _actors[victor].Status.IncrementFixedCounter(contestResultCounter);
            }

            foreach (var owner in roles)
            {
                foreach (var recipient in roles)
                {
                    if (recipient != owner)
                    {
                        owner.RefreshContactHistory(recipient.Seat);
                    }
                }
            }
        }

        return new(
            action,
            observer,
            selected,
            other,
            response,
            0,
            response,
            result,
            winner);

        void Contact(int first, int second)
        {
            foreach (int type in new[]
            {
                EncounterFirstContactHistoryType,
                EncounterSecondContactHistoryType
            })
            {
                roles[first].RecordEvent(type, 1, roles[second].Seat);
                roles[second].RecordEvent(type, 1, roles[first].Seat);
            }
        }

        void ApplyEffects()
        {
            int choice = result switch
            {
                (int)EncounterInterruptionRole.Observer => (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Target => (int)EncounterInterruptionRole.Observer,
                _ => result,
            };
            var outcome = new CampusEncounterInterruptionResult(
                interruption,
                response,
                choice,
                winner,
                false);
            ApplyEncounterInterruption(
                outcome,
                original,
                draw);
        }
    }
}
