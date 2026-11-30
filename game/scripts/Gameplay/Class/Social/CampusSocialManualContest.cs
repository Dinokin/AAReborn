using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusConversationContestResult
{
    ChallengeAvoided = -1,
    Observer = 0,
    ApproachedParticipant = 1,
    Neither = 2,
    Pardon = 3,
    Unresolved = 4,
}

internal sealed partial class CampusSocialState
{
    internal CampusResponse ResolveManualContestChallenge(CampusManualIntervention task, Func<int> draw)
    {
        // 44CD80 supplies the approached NPC as 5882E0's responder.
        return (CampusResponse?)ResolveConversationChallenge(task.Observer, task.OtherSeat, task.Selected, draw) ?? CampusResponse.Refused;
    }

    internal CampusConversationContestResult SelectManualContestResult(CampusManualIntervention task, Func<int> draw)
    {
        var result = (CampusConversationContestResult)ConversationContestResult(
            task.Observer,
            task.Selected,
            task.OtherSeat,
            draw);
        if (result == CampusConversationContestResult.Neither && _actors[task.OtherSeat].HasTrait(PardonTraitIndex))
            return CampusConversationContestResult.Pardon;

        return result;
    }

    internal void RecordManualContestDecision(CampusManualIntervention task, int? winner)
    {
        if (task.OtherSeat != _playerSeat && winner is { } chosen)
        {
            const int contestOtherOpinionOffset = 0x45;
            const int contestWinnerOpinionOffset = 0x46;
            var losingActor = _actors[chosen == task.Observer ? task.Selected : task.Observer];
            losingActor.SetOpinion(task.OtherSeat, contestOtherOpinionOffset, true);
            losingActor.RefreshGrievance(task.OtherSeat);
            losingActor.SetOpinion(chosen, contestWinnerOpinionOffset, true);
            losingActor.RefreshGrievance(chosen);
        }
        RecordConversationContestDecision(task.Observer, task.Selected, task.OtherSeat, winner);
    }

    private void RecordConversationContestDecision(int observer, int selected, int other, int? winner)
    {
        // 456530 records the decision independently of the later settlement.
        const int contestParticipantHistoryType = 23;
        const int contestedActorHistoryType = 24;
        const int contestResultCounter = 2;
        _actors[other].Status.RecordEvent(contestedActorHistoryType, winner ?? -1, selected, observer);
        _actors[selected].Status.RecordEvent(contestParticipantHistoryType, winner == observer ? 0 : winner == selected ? 1 : -1, other, selected);
        _actors[observer].Status.RecordEvent(contestParticipantHistoryType, winner == selected ? 0 : winner == observer ? 1 : -1, other, observer);
        if (winner is { } victor)
            _actors[victor].Status.IncrementFixedCounter(contestResultCounter);
    }

    internal bool CompleteManualContest(CampusManualIntervention task, CampusConversationContestResult result, Func<int> draw)
    {
        if (task.Completed || task.Cancelled)
            return false;

        task.Completed = true;
        ApplyConversationContestEffects([_actors[task.Observer], _actors[task.Selected], _actors[task.OtherSeat]], result, draw);

        return true;
    }

    private void ApplyConversationContestEffects(Actor[] roles, CampusConversationContestResult result, Func<int> draw)
    {
        const int relationshipWidth = 4;
        // 44DC90/44DAB0 apply mood before the relationship blocks.
        ApplyMood(ManualInterventionRole.Observer, ManualInterventionRole.Selected, ManualInterventionRole.Other);
        ApplyMood(ManualInterventionRole.Selected, ManualInterventionRole.Observer, ManualInterventionRole.Other);
        ApplyMood(ManualInterventionRole.Other, ManualInterventionRole.Observer, ManualInterventionRole.Selected);
        ApplyRelationship(0, ManualInterventionRole.Observer, ManualInterventionRole.Other);
        ApplyRelationship(1, ManualInterventionRole.Observer, ManualInterventionRole.Selected);
        ApplyRelationship(4, ManualInterventionRole.Selected, ManualInterventionRole.Other);
        ApplyRelationship(5, ManualInterventionRole.Selected, ManualInterventionRole.Observer);
        ApplyRelationship(2, ManualInterventionRole.Other, ManualInterventionRole.Observer);
        ApplyRelationship(3, ManualInterventionRole.Other, ManualInterventionRole.Selected);

        void ApplyMood(ManualInterventionRole owner, ManualInterventionRole firstSource, ManualInterventionRole secondSource)
        {
            // 53E2D0 uses the loser and undecided-partner rows for raw result 4.
            int moodRow = result switch
            {
                CampusConversationContestResult.ChallengeAvoided => owner == ManualInterventionRole.Selected ? 9 : owner == ManualInterventionRole.Observer ? 10 : 11,
                CampusConversationContestResult.Neither => owner == ManualInterventionRole.Other ? 16 : 15,
                CampusConversationContestResult.Pardon => owner == ManualInterventionRole.Other ? 17 : 18,
                CampusConversationContestResult.Observer or CampusConversationContestResult.ApproachedParticipant or CampusConversationContestResult.Unresolved =>
                    owner == ManualInterventionRole.Other ? 14 : (int)owner == (int)result ? 12 : 13,
                _ => throw new ArgumentOutOfRangeException(nameof(result)),
            };
            var actor = roles[(int)owner];
            var points = CampusEncounterInterruptionEffects.MoodPoints(_conversationInterruptMoods![moodRow], _conversationInterruptTraits!, actor.HasTrait);
            if (points.Sum() == 0)
                return;

            actor.Mood.Apply(points, draw);
            actor.RecordMoodSources(roles[(int)firstSource], points);
            actor.RecordMoodSources(roles[(int)secondSource], points);
        }

        void ApplyRelationship(int block, ManualInterventionRole owner, ManualInterventionRole recipient)
        {
            int row = (int)result + 1;
            var table = _conversationContestRelations!;
            if ((uint)row >= table.Length)
                return;

            var points = table[row].Skip(block * relationshipWidth).Take(relationshipWidth).Select(
                point => (int)point).ToArray();
            if (points.Sum() != 0)
            {
                var ownerActor = roles[(int)owner];
                var recipientActor = roles[(int)recipient];
                _rules!.ApplyRelationshipValues(points, ownerActor, recipientActor, _relationships[(ownerActor.Seat, recipientActor.Seat)], draw, requireTransformedSum: false);
            }
        }
    }
}
