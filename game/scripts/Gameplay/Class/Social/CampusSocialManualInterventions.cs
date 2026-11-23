using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed class CampusManualIntervention(
    int actionId,
    int observer,
    int selected,
    int otherSeat)
{
    internal int ActionId
    {
        get;
    } = actionId;
    internal int Observer
    {
        get;
    } = observer;
    internal int Selected
    {
        get;
    } = selected;
    internal int OtherSeat
    {
        get;
    } = otherSeat;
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

    private const int ManualInterventionResponseStride = (int)CampusResponse.Pardon + 1;
    private const int ManualInterventionRelationshipWidth = 4;
    private const int ManualFightInterventionHistoryType = 31;
    private const int ManualFightRelationshipRow = 34;
    private const int ManualFightObserverMoodRow = 35;
    private const int ManualFightParticipantMoodRow = 34;

    internal bool CanBeginManualIntervention(
        int actionId,
        int observer,
        int selected,
        int otherSeat)
    {
        if (actionId is not (>= (int)CampusAction.ContestConversation and <= (int)CampusAction.FightIntervention) || observer == selected || observer == otherSeat || selected == otherSeat ||
            observer == _playerSeat || selected != _playerSeat && otherSeat != _playerSeat ||
            CampusSocialRules.AdditionalFlag("pc_auto_mode") || !_actors.ContainsKey(observer) ||
            !_actors.ContainsKey(selected) || !_actors.ContainsKey(otherSeat))
        {
            return false;
        }
        //Reuse the existing table owners. Manual43C220 skips the provisional
        //NPC43C610 Ignore888/tally path, so its history predicate does not apply.
        if (actionId == (int)CampusAction.FightIntervention)
        {
            _ = CanResolveFightInterruption(observer, selected, otherSeat);

            return _fightStopMoods is not null && _fightStopTraits is not null &&
                LoadActivityRelationships() is not null && GetRules() is not null;
        }
        _ = CanResolveConversationInterruption(
            actionId,
            observer,
            selected,
            otherSeat);

        if (actionId == (int)CampusAction.ContestConversation)
        {
            return _conversationContestResponse is not null && _conversationContestWeights is not null &&
                _conversationContestRelations is not null && _conversationInterruptMoods is not null &&
                _conversationInterruptTraits is not null && _conversationResponseMoods is not null && GetRules() is not null;
        }

        return _conversationInterruptResponses is not null && _conversationInterruptRelations is not null &&
            _conversationInterruptMoods is not null && _conversationInterruptTraits is not null && GetRules() is not null;
    }

    internal CampusManualIntervention? BeginManualIntervention(
        int actionId,
        int observer,
        int selected,
        int otherSeat,
        Action<CampusManualIntervention>? beforeEntry = null)
    {
        if (!CanBeginManualIntervention(
            actionId,
            observer,
            selected,
            otherSeat))
        {
            return null;
        }

        var task = new CampusManualIntervention(
            actionId,
            observer,
            selected,
            otherSeat);
        beforeEntry?.Invoke(task);
        //43C280 emits31 before43C220 redirects a manual fight interruption.
        if (actionId == (int)CampusAction.FightIntervention)
        {
            _actors[observer].RecordEvent(
                ManualFightInterventionHistoryType,
                0,
                selected,
                otherSeat);
        }
        //456ED0 contacts all three unordered pairs once. No43DC30 second
        //contact and no ordinary response/action tally exist in this stream.
        foreach (var (firstSeat, secondSeat) in new[]
        {
            (observer, selected),
            (observer, otherSeat),
            (selected, otherSeat)
        })
        {
            RecordPublicPairContact(firstSeat, secondSeat);
            _actors[firstSeat].RefreshContactHistory(secondSeat);
            _actors[secondSeat].RefreshContactHistory(firstSeat);
        }

        return task;
    }

    internal void InitializeManualInterventionResponses(CampusManualIntervention task)
    {
        if (task.ActionId != (int)CampusAction.ConversationIntervention || task.Completed || task.Cancelled)
        {
            return;
        }
        //4571B0 invokes588840 when the observer's Act line records initialize.
        int responseTableRow = (RelationshipLevel(task.Selected, task.OtherSeat, 0) == 0 ? 0 : 8) +
            (RelationshipLevel(task.OtherSeat, task.Selected, 0) == 0 ? 0 : 4) +
            (RelationshipLevel(task.Selected, task.Observer, 0) == 0 ? 0 : 2) +
            (RelationshipLevel(task.OtherSeat, task.Observer, 0) == 0 ? 0 : 1);
        task.SelectedResponse = (int)_conversationInterruptResponses![responseTableRow][0] + (IsNeutral(task.Selected, task.Observer) ? 1 : 0);
        task.OtherResponse = (int)_conversationInterruptResponses[responseTableRow][1] + (IsNeutral(task.OtherSeat, task.Observer) ? 1 : 0);
    }

    internal bool CompleteManualIntervention(CampusManualIntervention task, Func<int> draw)
    {
        if (task.Completed || task.Cancelled || !_actors.ContainsKey(task.Observer) ||
            !_actors.ContainsKey(task.Selected) || !_actors.ContainsKey(task.OtherSeat) || GetRules() is not { } rules)
        {
            return false;
        }

        task.Completed = true;
        Actor[] roles = [_actors[task.Observer], _actors[task.Selected], _actors[task.OtherSeat]];
        //4573F0→457A10 commits only after the final non-PC Psv phase.
        if (task.ActionId == (int)CampusAction.ConversationIntervention)
        {
            int relationshipEffectRow = task.SelectedResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon && task.OtherResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon
                ? task.SelectedResponse * ManualInterventionResponseStride + task.OtherResponse : -1;
            ApplyRelation(0, ManualInterventionRole.Observer, ManualInterventionRole.Selected);
            ApplyRelation(1, ManualInterventionRole.Observer, ManualInterventionRole.Other);
            ApplyRelation(2, ManualInterventionRole.Selected, ManualInterventionRole.Observer);
            ApplyRelation(3, ManualInterventionRole.Other, ManualInterventionRole.Observer);
            int observerMoodRow = !IsNeutral(task.Observer, task.Selected) || !IsNeutral(task.Observer, task.OtherSeat) ? 0 : 1;
            int[] observerMoodSourceRoles = [(int)ManualInterventionRole.Selected, (int)ManualInterventionRole.Other];
            ApplyMood(ManualInterventionRole.Observer, observerMoodRow, observerMoodSourceRoles);
            int selectedMoodRow = task.SelectedResponse switch
            {
                (int)CampusResponse.Refused => 2,
                (int)CampusResponse.Accepted => 3,
                (int)CampusResponse.Pardon => 4,
                _ => 4,
            };
            int[] selectedMoodSourceRoles = [(int)ManualInterventionRole.Observer, (int)ManualInterventionRole.Other];
            ApplyMood(ManualInterventionRole.Selected, selectedMoodRow, selectedMoodSourceRoles);
            int otherMoodRow = task.OtherResponse switch
            {
                (int)CampusResponse.Refused => 2,
                (int)CampusResponse.Accepted => 3,
                (int)CampusResponse.Pardon => 4,
                _ => 4,
            };
            int[] otherMoodSourceRoles = [(int)ManualInterventionRole.Observer, (int)ManualInterventionRole.Selected];
            ApplyMood(ManualInterventionRole.Other, otherMoodRow, otherMoodSourceRoles);

            void ApplyRelation(int block, ManualInterventionRole relationshipOwnerRole, ManualInterventionRole recipient)
            {
                if ((uint)relationshipEffectRow >= _conversationInterruptRelations!.Length)
                {
                    return;
                }

                var relationshipRowValues = _conversationInterruptRelations[relationshipEffectRow];
                int relationshipBlockOffset = block * ManualInterventionRelationshipWidth;
                int[] points = relationshipRowValues.Skip(relationshipBlockOffset)
                    .Take(ManualInterventionRelationshipWidth)
                    .Select(
                        relationshipPoint => (int)relationshipPoint)
                    .ToArray();
                if (points.Sum() != 0)
                {
                    var ownerActor = roles[(int)relationshipOwnerRole];
                    var recipientActor = roles[(int)recipient];
                    var relation = _relationships[(roles[(int)relationshipOwnerRole].Seat, roles[(int)recipient].Seat)];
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
            var selectedRelation = _relationships[(task.Selected, task.OtherSeat)];
            rules.ApplyRelationshipValues(
                points,
                selectedActor,
                otherActor,
                selectedRelation,
                draw);
            otherActor = roles[(int)ManualInterventionRole.Other];
            selectedActor = roles[(int)ManualInterventionRole.Selected];
            var otherRelation = _relationships[(task.OtherSeat, task.Selected)];
            rules.ApplyRelationshipValues(
                points,
                otherActor,
                selectedActor,
                otherRelation,
                draw);
            int[] selectedMoodSourceRoles = [(int)ManualInterventionRole.Selected];
            ApplyMood(ManualInterventionRole.Observer, ManualFightObserverMoodRow, selectedMoodSourceRoles);
            int[] otherMoodSourceRoles = [(int)ManualInterventionRole.Other];
            ApplyMood(ManualInterventionRole.Observer, ManualFightObserverMoodRow, otherMoodSourceRoles);
            int[] observerSourcesForSelected = [(int)ManualInterventionRole.Observer];
            ApplyMood(ManualInterventionRole.Selected, ManualFightParticipantMoodRow, observerSourcesForSelected);
            int[] observerSourcesForOther = [(int)ManualInterventionRole.Observer];
            ApplyMood(ManualInterventionRole.Other, ManualFightParticipantMoodRow, observerSourcesForOther);
        }
        foreach (var contactOwner in roles)
        {
            foreach (var recipient in roles.Where(
                recipient => recipient != contactOwner))
            {
                contactOwner.RefreshContactHistory(recipient.Seat);
            }
        }

        return true;

        void ApplyMood(ManualInterventionRole role, int moodRow, int[] recipients)
        {
            var moodOwner = roles[(int)role];
            float[] moodRowValues = task.ActionId == (int)CampusAction.ConversationIntervention ? _conversationInterruptMoods![moodRow] : _fightStopMoods![moodRow];
            float[][] moodTraitTable = task.ActionId == (int)CampusAction.ConversationIntervention ? _conversationInterruptTraits! : _fightStopTraits!;
            int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                moodRowValues,
                moodTraitTable,
                moodOwner.HasTrait);
            if (points.Sum() == 0)
            {
                return;
            }

            moodOwner.Mood.Apply(
                points,
                draw);
            foreach (int recipient in recipients)
            {
                var moodSourceActor = roles[recipient];
                moodOwner.RecordMoodSources(moodSourceActor, points);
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
