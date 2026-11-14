internal sealed class CampusManualIntervention(
    int action,
    int observer,
    int selected,
    int other)
{
    internal int Action
    {
        get;
    } = action;
    internal int Observer
    {
        get;
    } = observer;
    internal int Selected
    {
        get;
    } = selected;
    internal int Other
    {
        get;
    } = other;
    internal int SelectedResponse
    {
        get; set;
    }
    internal int OtherResponse
    {
        get; set;
    }
    internal bool Completed
    {
        get; set;
    }
    internal bool Cancelled
    {
        get; set;
    }
}

internal sealed partial class CampusSocialState
{
    private enum ManualInterventionRole
    {
        Observer = 0,
        Selected = 1,
        Other = 2,
    }

    private const int ManualInterventionResponseCount = (int)CampusResponse.Pardon + 1;
    private const int ManualInterventionRelationshipWidth = 4;
    private const int ManualFightInterventionHistoryType = 31;
    private const int ManualFightRelationshipRow = 34;
    private const int ManualFightObserverMoodRow = 35;
    private const int ManualFightParticipantMoodRow = 34;

    internal bool CanBeginManualIntervention(
        int action,
        int observer,
        int selected,
        int other)
    {
        if (action is not ((int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention) || observer == selected || observer == other || selected == other ||
            observer == _playerSeat || selected != _playerSeat && other != _playerSeat ||
            CampusSocialRules.AdditionalFlag("pc_auto_mode") || !_actors.ContainsKey(observer) ||
            !_actors.ContainsKey(selected) || !_actors.ContainsKey(other))
        {
            return false;
        }
        //Reuse the existing table owners. Manual43C220 skips the provisional
        //NPC43C610 Ignore888/tally path, so its history predicate does not apply.
        if (action == (int)CampusAction.FightIntervention)
        {
            _ = CanResolveFightInterruption(observer, selected, other);

            return _fightStopMoods is not null && _fightStopTraits is not null &&
                LoadActivityRelationships() is not null && GetRules() is not null;
        }
        _ = CanResolveConversationInterruption(
            (int)CampusAction.ConversationIntervention,
            observer,
            selected,
            other);

        return _conversationInterruptResponses is not null && _conversationInterruptRelations is not null &&
            _conversationInterruptMoods is not null && _conversationInterruptTraits is not null && GetRules() is not null;
    }

    internal CampusManualIntervention? BeginManualIntervention(
        int action,
        int observer,
        int selected,
        int other,
        Action<CampusManualIntervention>? beforeEntry = null)
    {
        if (!CanBeginManualIntervention(
            action,
            observer,
            selected,
            other))
        {
            return null;
        }

        var task = new CampusManualIntervention(
            action,
            observer,
            selected,
            other);
        beforeEntry?.Invoke(task);
        //43C280 emits31 before43C220 redirects a manual fight interruption.
        if (action == (int)CampusAction.FightIntervention)
        {
            _actors[observer].RecordEvent(
                ManualFightInterventionHistoryType,
                0,
                selected,
                other);
        }
        //456ED0 contacts all three unordered pairs once. No43DC30 second
        //contact and no ordinary response/action tally exist in this stream.
        foreach (var (first, second) in new[]
        {
            (observer, selected),
            (observer, other),
            (selected, other)
        })
        {
            RecordPublicPairContact(first, second);
            _actors[first].RefreshContactHistory(second);
            _actors[second].RefreshContactHistory(first);
        }

        return task;
    }

    internal void InitializeManualInterventionResponses(CampusManualIntervention task)
    {
        if (task.Action != (int)CampusAction.ConversationIntervention || task.Completed || task.Cancelled)
        {
            return;
        }
        //4571B0 invokes588840 when the observer's Act line records initialize.
        int row = (RelationshipLevel(task.Selected, task.Other, 0) == 0 ? 0 : 8) +
            (RelationshipLevel(task.Other, task.Selected, 0) == 0 ? 0 : 4) +
            (RelationshipLevel(task.Selected, task.Observer, 0) == 0 ? 0 : 2) +
            (RelationshipLevel(task.Other, task.Observer, 0) == 0 ? 0 : 1);
        task.SelectedResponse = (int)_conversationInterruptResponses![row][0] + (IsNeutral(task.Selected, task.Observer) ? 1 : 0);
        task.OtherResponse = (int)_conversationInterruptResponses[row][1] + (IsNeutral(task.Other, task.Observer) ? 1 : 0);
    }

    internal bool CompleteManualIntervention(CampusManualIntervention task, Func<int> draw)
    {
        if (task.Completed || task.Cancelled || !_actors.ContainsKey(task.Observer) ||
            !_actors.ContainsKey(task.Selected) || !_actors.ContainsKey(task.Other) || GetRules() is not { } rules)
        {
            return false;
        }

        task.Completed = true;
        Actor[] roles = [_actors[task.Observer], _actors[task.Selected], _actors[task.Other]];
        //4573F0→457A10 commits only after the final non-PC Psv phase.
        if (task.Action == (int)CampusAction.ConversationIntervention)
        {
            int row = task.SelectedResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon && task.OtherResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon
                ? task.SelectedResponse * ManualInterventionResponseCount + task.OtherResponse : -1;
            ApplyRelation(0, ManualInterventionRole.Observer, ManualInterventionRole.Selected);
            ApplyRelation(1, ManualInterventionRole.Observer, ManualInterventionRole.Other);
            ApplyRelation(2, ManualInterventionRole.Selected, ManualInterventionRole.Observer);
            ApplyRelation(3, ManualInterventionRole.Other, ManualInterventionRole.Observer);
            int computedRow = !IsNeutral(task.Observer, task.Selected) || !IsNeutral(task.Observer, task.Other) ? 0 : 1;
            int[] observerRecipients = [(int)ManualInterventionRole.Selected, (int)ManualInterventionRole.Other];
            ApplyMood(ManualInterventionRole.Observer, computedRow, observerRecipients);
            int computedRow2 = task.SelectedResponse switch
            {
                (int)CampusResponse.Refused => 2,
                (int)CampusResponse.Accepted => 3,
                (int)CampusResponse.Pardon => 4,
                _ => 4,
            };
            int[] selectedRecipients = [(int)ManualInterventionRole.Observer, (int)ManualInterventionRole.Other];
            ApplyMood(ManualInterventionRole.Selected, computedRow2, selectedRecipients);
            int computedRow3 = task.OtherResponse switch
            {
                (int)CampusResponse.Refused => 2,
                (int)CampusResponse.Accepted => 3,
                (int)CampusResponse.Pardon => 4,
                _ => 4,
            };
            int[] otherRecipients = [(int)ManualInterventionRole.Observer, (int)ManualInterventionRole.Selected];
            ApplyMood(ManualInterventionRole.Other, computedRow3, otherRecipients);

            void ApplyRelation(int block, ManualInterventionRole owner, ManualInterventionRole recipient)
            {
                if ((uint)row >= _conversationInterruptRelations!.Length)
                {
                    return;
                }

                var source = _conversationInterruptRelations[row];
                int offset = block * ManualInterventionRelationshipWidth;
                int[] points = source.Skip(offset)
                    .Take(ManualInterventionRelationshipWidth)
                    .Select(
                        value => (int)value)
                    .ToArray();
                if (points.Sum() != 0)
                {
                    var ownerActor = roles[(int)owner];
                    var recipientActor = roles[(int)recipient];
                    var relation = _relationships[(roles[(int)owner].Seat, roles[(int)recipient].Seat)];
                    rules.ApplyRelationshipValues(
                        points,
                        ownerActor,
                        recipientActor,
                        relation,
                        draw,
                        requireTransformedSum: false);
                }
            }
        }
        else
        {
            int[] points = LoadActivityRelationships()![ManualFightRelationshipRow];
            var selectedActor = roles[(int)ManualInterventionRole.Selected];
            var otherActor = roles[(int)ManualInterventionRole.Other];
            var selectedRelation = _relationships[(task.Selected, task.Other)];
            rules.ApplyRelationshipValues(
                points,
                selectedActor,
                otherActor,
                selectedRelation,
                draw);
            otherActor = roles[(int)ManualInterventionRole.Other];
            selectedActor = roles[(int)ManualInterventionRole.Selected];
            var otherRelation = _relationships[(task.Other, task.Selected)];
            rules.ApplyRelationshipValues(
                points,
                otherActor,
                selectedActor,
                otherRelation,
                draw);
            int[] selectedRecipient = [(int)ManualInterventionRole.Selected];
            ApplyMood(ManualInterventionRole.Observer, ManualFightObserverMoodRow, selectedRecipient);
            int[] otherRecipient = [(int)ManualInterventionRole.Other];
            ApplyMood(ManualInterventionRole.Observer, ManualFightObserverMoodRow, otherRecipient);
            int[] selectedObserverRecipient = [(int)ManualInterventionRole.Observer];
            ApplyMood(ManualInterventionRole.Selected, ManualFightParticipantMoodRow, selectedObserverRecipient);
            int[] otherObserverRecipient = [(int)ManualInterventionRole.Observer];
            ApplyMood(ManualInterventionRole.Other, ManualFightParticipantMoodRow, otherObserverRecipient);
        }
        foreach (var owner in roles)
        {
            foreach (var recipient in roles.Where(
                recipient => recipient != owner))
            {
                owner.RefreshContactHistory(recipient.Seat);
            }
        }

        return true;

        void ApplyMood(ManualInterventionRole role, int row, int[] recipients)
        {
            var owner = roles[(int)role];
            float[] computedSource = task.Action == (int)CampusAction.ConversationIntervention ? _conversationInterruptMoods![row] : _fightStopMoods![row];
            float[][] computedTraits = task.Action == (int)CampusAction.ConversationIntervention ? _conversationInterruptTraits! : _fightStopTraits!;
            int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                computedSource,
                computedTraits,
                owner.HasTrait);
            if (points.Sum() == 0)
            {
                return;
            }

            owner.Mood.Apply(
                points,
                draw);
            foreach (int recipient in recipients)
            {
                var other = roles[recipient];
                owner.RecordMoodSources(other, points);
            }
        }
    }

    internal void CancelManualIntervention(CampusManualIntervention task)
    {
        task.Cancelled = !task.Completed;
    }

    internal bool CancelManualPendingFight(CampusSocialOutcome fight)
    {
        return _pendingFights.Remove(fight);
    }
}
