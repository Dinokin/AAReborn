using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int ConcernReportNoEffectRow = -1;

    internal bool CanPlanConcernReport(int actionId, int reporter, int listener)
    {
        if (reporter == listener || !_actors.ContainsKey(reporter) || !_actors.ContainsKey(listener))
        {
            return false;
        }

        switch (actionId)
        {
            case (int)CampusAction.AskAboutSexWithSomeone:
                return GetConflictRules() is not null && GetRules() is not null;
            case (int)CampusAction.ReportSeeingDate:
            case (int)CampusAction.ReportSeeingSex:
                return !HasFightIgnoreHistory(listener, reporter) && GetRules() is not null;
            default:
                return false;
        }
    }

    internal bool CanResolveConcernReport(int actionId, int reporter, int listener, int subject)
    {
        return actionId is (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex &&
            subject != reporter && subject != listener && _actors.ContainsKey(subject) &&
            CanPlanConcernReport(actionId, reporter, listener);
    }

    internal CampusSocialOutcome? ResolveConcernReport(
        int actionId,
        int reporter,
        int listener,
        int subject,
        Action<CampusSocialOutcome> startController)
    {
        if (!CanResolveConcernReport(
            actionId,
            reporter,
            listener,
            subject))
        {
            return null;
        }

        var outcome = new CampusSocialOutcome(
            actionId,
            reporter,
            listener,
            AutomaticAcceptedResponse,
            AutomaticAcceptedScore,
            ConcernReportNoEffectRow,
            subject);
        startController(outcome);
        RecordPublicPairContact(reporter, listener);
        var sender = _actors[reporter];
        var receiver = _actors[listener];
        sender.Status.RecordAction(
            listener,
            actionId,
            AutomaticAcceptedResponse,
            sent: true);
        receiver.Status.RecordAction(
            reporter,
            actionId,
            AutomaticAcceptedResponse,
            sent: false);
        var reportHistoryKey = (reporter, listener, actionId);
        _recent[reportHistoryKey] = _recent.GetValueOrDefault(reportHistoryKey).Add(AutomaticAcceptedResponse);
        _daily[reportHistoryKey] = _daily.GetValueOrDefault(reportHistoryKey).Add(AutomaticAcceptedResponse);
        ApplyConcernReportSource(outcome);
        receiver.RefreshGrievance(reporter);
        RefreshAcceptedAgreementOpinions(sender, receiver, outcome.Response);

        return outcome;
    }

    private CampusSocialOutcome? ResolveManualConcernReport(int actionId, int reporter, int listener, int? subject)
    {
        if (subject is not { } about || !CanResolveConcernReport(
            actionId,
            reporter,
            listener,
            about))
        {
            return null;
        }

        var outcome = new CampusSocialOutcome(
            actionId,
            reporter,
            listener,
            AutomaticAcceptedResponse,
            AutomaticAcceptedScore,
            ConcernReportNoEffectRow,
            about);
        ApplyConcernReportSource(outcome);

        return outcome;
    }

    private void ApplyConcernReportSource(CampusSocialOutcome outcome)
    {
        bool isSexReport = outcome.Action == (int)CampusAction.ReportSeeingSex;
        _actors[outcome.RecipientSeat].RecordReportedConcern(outcome.AboutSeat!.Value, isSexReport);
    }
}
