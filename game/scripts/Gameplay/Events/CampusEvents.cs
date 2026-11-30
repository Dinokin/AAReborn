using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Events;

internal enum CampusEventPhase
{
    FadingOut = 0,
    Revealing = 1,
    Effort = 2,
    Result = 3
}

internal sealed record CampusEventResult(CampusHomeroomSelection? Announcement, int? TextRow, int? SoundSlot);
internal sealed record CampusCalendarEnding(CampusEndingKind Kind, int? Subject = null);

internal enum CampusEndingKind
{
    PregnancyExpulsion = 12,
    TeacherAbsence = 13,
    TeacherWitness = 14,
}

internal sealed class CampusEvents
{
    internal const double RevealSeconds = 0.8;
    internal const double PreparationSeconds = 1;
    internal const double AutomaticResultSeconds = 1;
    private const double ManualResultSeconds = 5;
    private const double AutomaticEffortSeconds = 1;
    private const int TeacherRemovedAnnouncementRow = 81;
    private const int OutingAbsenceResultRow = 213;

    private int _lifetime;
    private double _phaseElapsed;
    private int? _effort;
    private bool _resultCommitted;
    internal CampusEventPhase Phase
    {
        get; private set;
    }
    internal double TransitionElapsed
    {
        get; private set;
    }
    internal bool ManualAdvance
    {
        get; private set;
    }
    internal CampusPeriod? PreparedPeriod
    {
        get; private set;
    }
    internal bool Prepared => PreparedPeriod.HasValue;
    internal bool DayAdvanced
    {
        get; private set;
    }
    internal bool HasEffortChoice => _effort.HasValue;
    internal bool NeedsPeriodPreparation => TransitionElapsed >= PreparationSeconds && !Prepared;
    internal bool PregnancyExpulsionPending { get; set; } = true;

    internal bool CanReveal(double bellRemaining)
    {
        return TransitionElapsed >= PreparationSeconds && bellRemaining <= RevealSeconds;
    }

    internal static bool CanAdvance(CampusPeriod period, bool manual, bool blocked)
    {
        return !blocked && (!manual || CampusSchedule.IsFreeTime(period));
    }

    internal CampusCalendarEnding? TakeCalendarEnding(CampusSocialState social, CampusPeriod period, int? initialPregnancyExpulsion)
    {
        if (PregnancyExpulsionPending)
        {
            PregnancyExpulsionPending = false;
            if ((initialPregnancyExpulsion ?? social.PregnancyExpulsionSubject()) is { } subject)
                return new(CampusEndingKind.PregnancyExpulsion, subject);
        }

        return social.TeacherAbsenceEnding(period) ? new(CampusEndingKind.TeacherAbsence) : null;
    }

    internal void BeginPeriod(bool manual)
    {
        ManualAdvance = manual;
        PreparedPeriod = null;
        TransitionElapsed = 0;
        Phase = CampusEventPhase.FadingOut;
        _resultCommitted = false;
    }

    internal void Fade(double delta)
    {
        TransitionElapsed += delta;
    }

    internal void MarkPrepared(CampusPeriod period)
    {
        PreparedPeriod = period;
    }

    internal void BeginReveal()
    {
        _effort = null;
        _phaseElapsed = 0;
        TransitionElapsed = 0;
        Phase = CampusEventPhase.Revealing;
    }

    internal void Reveal(double delta, double? bellRemaining)
    {
        TransitionElapsed += delta;
        if (bellRemaining is { } remaining)
            TransitionElapsed = Math.Max(TransitionElapsed, RevealSeconds - remaining);
    }

    internal void AwaitEffort()
    {
        Phase = CampusEventPhase.Effort;
    }

    internal static bool OffersEffort(CampusPeriod period)
    {
        return period is CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or CampusPeriod.ClubActivity;
    }

    internal CampusEffortChoice? AutoChooseEffort(double delta, bool automatic)
    {
        _phaseElapsed += delta;

        return _phaseElapsed >= (automatic ? AutomaticEffortSeconds : CampusPlayerActivities.EffortChoiceTimeoutSeconds) ? CampusEffortChoice.WorkNormally : null;
    }

    internal bool ChooseEffort(int choice)
    {
        if (_effort.HasValue || Phase is not (CampusEventPhase.Revealing or CampusEventPhase.Effort))
            return false;

        _effort = choice;

        return true;
    }

    internal void PresentResult()
    {
        _phaseElapsed = 0;
        Phase = CampusEventPhase.Result;
    }

    internal bool ResultExpired(double delta, bool automatic)
    {
        _phaseElapsed += delta;

        return _phaseElapsed >= (automatic ? AutomaticResultSeconds : ManualResultSeconds);
    }

    internal CampusEventResult? ResolveResult(GameSession session, ClassData details, CampusPeriod period, int newcomerSeat)
    {
        if (_resultCommitted)
            return null;

        _resultCommitted = true;
        switch (period)
        {
            case CampusPeriod.Homeroom:
                var selection = session.Social.SelectHomeroomAnnouncement(details.Weekday, details.CycleDay, CampusSocialState.Draw, newcomerSeat);
                if ((selection.Row == TeacherRemovedAnnouncementRow || selection.AdditionalRows.Contains(TeacherRemovedAnnouncementRow)) &&
                    session.RemovedMemberName(GameSession.TeacherSeat) is { } removedTeacher)
                    selection = selection with
                    {
                        ReplacementName = removedTeacher
                    };

                return new(selection, null, null);
            case CampusPeriod.Exam:
                return session.Social.ApplyAssessment(details.CycleDay) is { } assessment ? new(null, assessment.ResultRow, assessment.SoundSlot) : null;
            default:
                int choice = _effort ?? (int)CampusEffortChoice.WorkNormally;
                var absentSeats = session.Social.SchoolDay?.TakeOutingAbsences();
                if (session.Social.ApplyScheduledActivity(period, choice, absentSeats) is not { } activity)
                    return null;

                int resultRow = absentSeats?.Contains(details.PlayerSeat) == true ? OutingAbsenceResultRow : activity.ResultRow;

                return new(null, resultRow, activity.PlayerOutcome >= 0 ? OriginalActivityResults.ResultEffect(activity.PlayerOutcome) : null);
        }
    }

    internal CampusSpecialAttackResolution ResolvePlayerEnding(GameSession session, CampusSpecialAttackRequest request)
    {
        var resolution = session.Social.ResolvePlayerSpecialAttack(request);
        if (resolution.Removal is not null)
        {
            session.ReturnFromCampus();
            DayAdvanced = session.TrySleep();
        }

        return resolution;
    }

    internal Action AwaitCue(Action completion)
    {
        int lifetime = _lifetime;
        bool finished = false;

        return () =>
        {
            if (finished || lifetime != _lifetime)
                return;

            finished = true;
            completion();
        };
    }

    internal void Cancel()
    {
        _lifetime++;
        _resultCommitted = true;
    }
}
