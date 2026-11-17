internal sealed partial class CampusSocialState
{
    private const int ConcernReportNoEffectRow = -1;

    internal bool CanPlanConcernReport(int action, int reporter, int listener)
    {
        if (reporter == listener || !_actors.ContainsKey(reporter) || !_actors.ContainsKey(listener))
        {
            return false;
        }

        switch (action)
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

    internal bool CanResolveConcernReport(int action, int reporter, int listener, int subject)
    {
        return action is (int)CampusAction.ReportSeeingDate or (int)CampusAction.ReportSeeingSex &&
            subject != reporter && subject != listener && _actors.ContainsKey(subject) &&
            CanPlanConcernReport(action, reporter, listener);
    }

    internal CampusSocialOutcome? ResolveConcernReport(
        int action,
        int reporter,
        int listener,
        int subject,
        Action<CampusSocialOutcome> startController)
    {
        if (!CanResolveConcernReport(
            action,
            reporter,
            listener,
            subject))
        {
            return null;
        }

        var outcome = new CampusSocialOutcome(
            action,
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
            action,
            AutomaticAcceptedResponse,
            sent: true);
        receiver.Status.RecordAction(
            reporter,
            action,
            AutomaticAcceptedResponse,
            sent: false);
        var key = (reporter, listener, action);
        _recent[key] = _recent.GetValueOrDefault(key).Add(AutomaticAcceptedResponse);
        _daily[key] = _daily.GetValueOrDefault(key).Add(AutomaticAcceptedResponse);
        ApplyConcernReportSource(outcome);
        receiver.RefreshGrievance(reporter);
        RefreshAcceptedAgreementOpinions(sender, receiver, outcome.Response);

        return outcome;
    }

    private CampusSocialOutcome? ResolveManualConcernReport(int action, int reporter, int listener, int? subject)
    {
        if (subject is not { } about || !CanResolveConcernReport(
            action,
            reporter,
            listener,
            about))
        {
            return null;
        }

        var outcome = new CampusSocialOutcome(
            action,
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
        bool retainedSource = outcome.Action == (int)CampusAction.ReportSeeingSex;
        _actors[outcome.RecipientSeat].RecordReportedConcern(outcome.AboutSeat!.Value, retainedSource);
    }
}
