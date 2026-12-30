namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal CampusResponse ResolveManualContestChallenge(CampusManualIntervention task, Func<int> draw) =>
        // 44CD80 supplies the approached NPC as 5882E0's responder.
        (CampusResponse?)ResolveConversationChallenge(task.Observer, task.OtherSeat, task.Selected, draw) ?? CampusResponse.Refused;

    internal CampusConversationContestResult SelectManualContestResult(CampusManualIntervention task, Func<int> draw)
    {
        var result = (CampusConversationContestResult)ConversationContestResult(task.Observer, task.Selected, task.OtherSeat, draw);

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
            Actor losingActor = _actors[chosen == task.Observer ? task.Selected : task.Observer];
            losingActor.SetOpinion(task.OtherSeat, contestOtherOpinionOffset, true);
            losingActor.RefreshGrievance(task.OtherSeat);
            losingActor.SetOpinion(chosen, contestWinnerOpinionOffset, true);
            losingActor.RefreshGrievance(chosen);
        }

        RecordConversationContestDecision(task.Observer, task.Selected, task.OtherSeat, winner);
    }

    internal bool CompleteManualContest(CampusManualIntervention task, CampusConversationContestResult result, Func<int> draw)
    {
        if (task.Completed || task.Cancelled)
            return false;

        task.Completed = true;

        ApplyConversationContestEffects([
            _actors[task.Observer],
            _actors[task.Selected],
            _actors[task.OtherSeat]
        ], result, draw);

        return true;
    }
}