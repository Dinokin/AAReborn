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
    internal bool CanBeginManualIntervention(
        int action,
        int observer,
        int selected,
        int other)
    {
        if (action is not (64 or 65) || observer == selected || observer == other || selected == other ||
            observer == _playerSeat || selected != _playerSeat && other != _playerSeat ||
            CampusSocialRules.AdditionalFlag("pc_auto_mode") || !_actors.ContainsKey(observer) ||
            !_actors.ContainsKey(selected) || !_actors.ContainsKey(other))
        {
            return false;
        }
        //Reuse the existing table owners. Manual43C220 skips the provisional
        //NPC43C610 Ignore888/tally path, so its history predicate does not apply.
        if (action == 65)
        {
            _ = CanResolveFightInterruption(observer, selected, other);

            return _fightStopMoods is not null && _fightStopTraits is not null &&
                LoadActivityRelationships() is not null && GetRules() is not null;
        }
        _ = CanResolveConversationInterruption(
            64,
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
        if (action == 65)
        {
            _actors[observer].RecordEvent(
                31,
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
        if (task.Action != 64 || task.Completed || task.Cancelled)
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
        if (task.Action == 64)
        {
            int row = task.SelectedResponse is >= 0 and <= 2 && task.OtherResponse is >= 0 and <= 2
                ? task.SelectedResponse * 3 + task.OtherResponse : -1;
            ApplyRelation(0, 0, 1);
            ApplyRelation(1, 0, 2);
            ApplyRelation(2, 1, 0);
            ApplyRelation(3, 2, 0);
            ApplyMood(0, !IsNeutral(task.Observer, task.Selected) || !IsNeutral(task.Observer, task.Other) ? 0 : 1, [1, 2]);
            ApplyMood(1, task.SelectedResponse == 0 ? 2 : task.SelectedResponse == 1 ? 3 : 4, [0, 2]);
            ApplyMood(2, task.OtherResponse == 0 ? 2 : task.OtherResponse == 1 ? 3 : 4, [0, 1]);

            void ApplyRelation(int block, int owner, int recipient)
            {
                if ((uint)row >= _conversationInterruptRelations!.Length)
                {
                    return;
                }

                int[] points = _conversationInterruptRelations[row].Skip(block * 4)
                    .Take(4)
                    .Select(
                        value => (int)value)
                    .ToArray();
                if (points.Sum() != 0)
                {
                    rules.ApplyRelationshipValues(
                        points,
                        roles[owner],
                        roles[recipient],
                        _relationships[(roles[owner].Seat, roles[recipient].Seat)],
                        draw,
                        requireTransformedSum: false);
                }
            }
        }
        else
        {
            int[] points = LoadActivityRelationships()![34];
            rules.ApplyRelationshipValues(
                points,
                roles[1],
                roles[2],
                _relationships[(task.Selected, task.Other)],
                draw);
            rules.ApplyRelationshipValues(
                points,
                roles[2],
                roles[1],
                _relationships[(task.Other, task.Selected)],
                draw);
            ApplyMood(0, 35, [1]);
            ApplyMood(0, 35, [2]);
            ApplyMood(1, 34, [0]);
            ApplyMood(2, 34, [0]);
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

        void ApplyMood(int role, int row, int[] recipients)
        {
            var owner = roles[role];
            int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                task.Action == 64 ? _conversationInterruptMoods![row] : _fightStopMoods![row],
                task.Action == 64 ? _conversationInterruptTraits! : _fightStopTraits!, owner.HasTrait);
            if (points.Sum() == 0)
            {
                return;
            }

            owner.Mood.Apply(points, draw);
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
