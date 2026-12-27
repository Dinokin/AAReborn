using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private IEnumerable<Action> TryTargeted(TargetedAttempt attempt, int sociability, PlanningWork work)
    {
        work.Result = null;
        PlanningInputs inputs = work.Inputs;
        (NpcCandidate[] targets, IReadOnlyList<NpcCandidate> subjects, int moodAxis) = attempt;
        (NpcCandidate actor, _, ClassData details, CampusSocialState social) = inputs;
        int actorSeat = actor.Seat;
        int actorRoom = actor.Room;
        // 579A30 draws a group, an action, and a recipient. Action and recipient have separate acceptance rolls.
        NpcCandidate[] availableTargets = attempt.TargetsWithoutPursuit;
        // 57A090 weighs every group before57A3E0 filters its actions. An empty
        // selected group fails its action draw and participates in the retry loop.
        ChoiceWeight[]? weightedGroups = work.GroupWeights;

        if (weightedGroups is null)
        {
            yield return CalculateGroups;

            work.GroupWeights = weightedGroups;
        }

        int group = Pick(weightedGroups!, true, true, 0);

        if ((uint)group >= _groups.Length)
            yield break;

        if (!work.ActionWeights.TryGetValue(group, out ChoiceWeight[]? actionWeights))
        {
            var count = 0;

            foreach (int action in _groups[group])
            {
                if (IsEnabled(action))
                    count++;
            }

            actionWeights = new ChoiceWeight[count];
            var slot = 0;

            foreach (int action in _groups[group])
            {
                if (IsEnabled(action))
                    actionWeights[slot++] = new ChoiceWeight(action, 0);
            }

            if (count != 0)
                yield return CalculateActions;

            work.ActionWeights.Add(group, actionWeights);

            void CalculateActions()
            {
                for (var index = 0; index < actionWeights.Length; index++)
                    actionWeights[index] = WeighAction(actionWeights[index].Id);
            }
        }

        WeightedSelection actionSelection = PickWeighted(actionWeights, drawWhenEmpty: true);
        int actionId = actionSelection.Id;
        float actionWidth = actionSelection.Width;

        if (actionId < 0 || !Accepted(actionWidth))
            yield break;

        OriginalActionColumns columns = _columns[actionId];
        bool groupAction = CampusGroupRules.Supports(actionId);
        bool stalkAction = actionId is (int)CampusAction.Stalk or (int)CampusAction.StalkFromAfar;
        NpcCandidate[] recipientTargets = stalkAction ? attempt.StalkTargets ??= subjects.Where(CanObserveTarget).OrderBy(candidate => candidate.Seat).ToArray() : CampusAutonomy.IsPublicContactPursuitAction(actionId) ? targets : availableTargets;

        if (!work.RecipientWeights.TryGetValue(actionId, out ChoiceWeight[]? recipientWeights))
        {
            NpcCandidate[] eligible = groupAction || stalkAction ? recipientTargets : Array.FindAll(recipientTargets, CanTarget);
            recipientWeights = new ChoiceWeight[eligible.Length];

            if (eligible.Length != 0)
                yield return CalculateRecipients;

            work.RecipientWeights.Add(actionId, recipientWeights);

            void CalculateRecipients()
            {
                for (var index = 0; index < eligible.Length; index++)
                    recipientWeights[index] = WeighRecipient(eligible[index]);
            }
        }

        WeightedSelection recipientSelection = PickWeighted(recipientWeights, drawWhenEmpty: true);
        int recipient = recipientSelection.Id;
        float recipientWidth = recipientSelection.Width;

        if (recipient < 0 || !Accepted(recipientWidth))
            yield break;

        // 517DD0 clears the selected recipient for action 117, which builds a local proposal.
        if (actionId == (int)CampusAction.GroupEncounter)
        {
            work.Result = new NpcPlan(actionId, null, actorRoom);

            yield break;
        }

        if (groupAction && actionId != (int)CampusAction.GroupBefriend)
        {
            int destination = CampusGroupRules.Destination(actionId, actorSeat, details);

            work.Result = destination is >= 0 and < PlannerPublicRoomCount &&
                recipientTargets.Any(groupCandidate =>
                {
                    bool includeManualPlayer = !AutoPlayer;

                    return CampusGroupRules.CanInvite(actionId, actorSeat, actorRoom, groupCandidate, details, includeManualPlayer: includeManualPlayer);
                })
                    ? new NpcPlan(actionId, null, destination)
                    : null;

            yield break;
        }

        int? about = null;

        if (columns.About is not null)
        {
            if (!work.TopicWeights.TryGetValue((actionId, recipient), out ChoiceWeight[]? weightedTopicSubjects))
            {
                NpcCandidate[] topics = attempt.Topics ??= subjects.Where(candidate => candidate.Seat != actorSeat && candidate.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(candidate.Seat)).Append(new NpcCandidate(actorSeat, actorRoom)).OrderBy(candidate => candidate.Seat).ToArray();
                var count = 0;

                foreach (NpcCandidate candidate in topics)
                {
                    if (IncludeTopic(candidate.Seat))
                        count++;
                }

                weightedTopicSubjects = new ChoiceWeight[count];

                if (count != 0)
                    yield return CalculateTopics;

                work.TopicWeights.Add((actionId, recipient), weightedTopicSubjects);

                bool IncludeTopic(int seat) => seat == actorSeat ? columns.AboutSelf is not null : seat != recipient;

                void CalculateTopics()
                {
                    var index = 0;

                    foreach (NpcCandidate candidate in topics)
                    {
                        if (IncludeTopic(candidate.Seat))
                            weightedTopicSubjects[index++] = WeighTopic(candidate);
                    }
                }
            }

            int chosen = Pick(weightedTopicSubjects, true, true);

            if (chosen < 0 || (!groupAction && !CanSelectAbout(chosen)))
                yield break;

            about = chosen;
        }

        // 517F10 writes the second selector output into A.38 for the introduction task.
        if (actionId == (int)CampusAction.GroupBefriend)
        {
            work.Result = new NpcPlan(actionId, null, actorRoom, about);

            yield break;
        }

        int? selectedTargetSeat = recipient;
        int selectedTargetRoom = recipientTargets.First(candidate => candidate.Seat == recipient).Room;

        work.Result = new NpcPlan(actionId, selectedTargetSeat, selectedTargetRoom, about)
        {
            OrdinaryGroup = group
        };

        void CalculateGroups()
        {
            weightedGroups = new ChoiceWeight[_groups.Length];

            if (weightedGroups.Length == 0)
                return;

            CoefficientRows rows = GroupCoefficientRows(inputs, moodAxis, sociability);

            for (var index = 0; index < weightedGroups.Length; index++)
                weightedGroups[index] = new ChoiceWeight(index, CoefficientProduct(_groupFactors, index, rows));
        }

        ChoiceWeight WeighAction(int candidateAction) => new(candidateAction, ActionWeight(candidateAction, attempt, inputs, work.HasEligibleTriad ??= social.OrdinaryHasEligibleTriad(actorSeat, details.CycleDay)));

        ChoiceWeight WeighRecipient(NpcCandidate candidate) => new(candidate.Seat, RecipientWeightInWorld(new RecipientEvaluation(actionId, candidate, null, columns.Recipient), inputs, attempt));

        ChoiceWeight WeighTopic(NpcCandidate candidate)
        {
            int column = candidate.Seat == actorSeat ? columns.AboutSelf!.Value : columns.About!.Value;

            return new ChoiceWeight(candidate.Seat, RecipientWeightInWorld(new RecipientEvaluation(actionId, candidate, recipient, column), inputs, attempt));
        }

        bool CanObserveTarget(NpcCandidate candidate) => candidate.Seat != actorSeat && candidate.Room is >= 0 and < PlannerPublicRoomCount && details.Roster.ContainsKey(candidate.Seat) && MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details);

        bool CanSelectAbout(int chosen) => _eligibility?.AllowsTopic(actionId, recipient, chosen) ?? NpcPlanner.CanSelectAbout(actionId, recipient, chosen, inputs);

        bool CanTarget(NpcCandidate candidate) => _eligibility?.AllowsTarget(actionId, candidate.Seat) ?? this.CanTarget(actionId, candidate, inputs);

        bool IsEnabled(int candidateAction) => _eligibility?.Actions.Contains(candidateAction) ?? this.IsEnabled(candidateAction, availableTargets, inputs);
    }

    private sealed record TargetedAttempt(NpcCandidate[] Targets, IReadOnlyList<NpcCandidate> Subjects, int MoodAxis)
    {
        internal NpcCandidate[] TargetsWithoutPursuit { get; } = FilterPursuitTargets(Targets);
        internal int RoomPeers { get; set; }
        internal int[]? Roster { get; set; }
        internal CoefficientRows? HistoryRows { get; set; }
        internal NpcCandidate[]? Topics { get; set; }
        internal NpcCandidate[]? StalkTargets { get; set; }
    }
}