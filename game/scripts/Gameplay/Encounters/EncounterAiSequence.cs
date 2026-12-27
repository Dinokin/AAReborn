using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;

namespace AAReborn.Gameplay.Encounters;

internal enum EncounterAiStage
{
    Intro,
    Opening,
    Main,
    Mixed,
    Finish,
    End
}

internal sealed record EncounterAiCommands(Action End, Action<EncounterStyle> Position, Func<EncounterWardrobeControl, bool> Wardrobe);

internal sealed class EncounterAiSequence
{
    private const double IntroMinimumSeconds = 8;
    private const double IntroMaximumSeconds = 15;
    private const double StageMinimumSeconds = 25;
    private const double StageMaximumSeconds = 35;
    private const double MixedRepeatMaximumSeconds = 30;
    private const double FinishSeconds = 30;
    private const double InitialRepeatChance = 1;
    private const double MainRepeatChance = 0.8;
    private const double RepeatDecay = 0.5;
    private const double FinishRepeatDecay = 0.1;
    private const double EarlyFinishPositionChance = 0.1;
    private const double OpeningFinishGroupChance = 0.5;
    private const int OpeningCategoryCount = 3;
    private const int LessLikelyCategory = 2;
    private const double OpeningSpeedRampSeconds = 10;
    private const float StandardSpeed = 1;
    private const float OpeningTargetSpeed = 2;
    private const float FastFinishSpeed = 2;
    private const double MainMinimumSpeed = 2;
    private const double MainMaximumSpeed = 3;
    private const double MixedMinimumSpeed = 2.5;
    private const double MixedMaximumSpeed = 3.5;
    private const double SlowestSpeedChange = 0.01;
    private const double FastestSpeedChange = 0.3;
    private readonly Random _random;

    private readonly IReadOnlyList<EncounterStyle> _styles;
    private double _finishRepeatChance = InitialRepeatChance;
    private double _nextStageAt;
    private bool _outfitAdjusted;
    private double _repeatChance;
    private SpeedTransition? _speedTransition;
    private double _stageStartedAt;
    private bool _underwearAdjusted;
    private bool _wardrobePending;

    internal EncounterAiSequence(IReadOnlyList<EncounterStyle> styles, Random random, double now)
    {
        _styles = styles;
        _random = random;
        _nextStageAt = now + DrawBetween(IntroMinimumSeconds, IntroMaximumSeconds);
    }

    private EncounterAiStage Stage { get; set; }

    private int Repetition { get; set; }

    private int FinishRepeats { get; set; }

    internal float? Tick(CampusEncounterSession session, double now, float speed, EncounterAiCommands commands)
    {
        ApplyPendingWardrobe(session.Finishing, commands.Wardrobe);
        EncounterAiStage previous = Stage;

        if (Advance(now))
        {
            if (Stage == EncounterAiStage.End)
            {
                commands.End();

                return null;
            }

            ApplyTransitionWardrobe(previous, commands.Wardrobe);

            if (ChoosePosition(session.CanSelectPosition) is { } style)
            {
                commands.Position(style);

                // The position-change event can return control to the player synchronously.
                if (session.InputMode() == EncounterInputMode.Manual)
                    return null;
            }
            else
            {
                ScheduleStageWardrobe(session.Finishing, commands.Wardrobe);
            }
        }

        if (session.Ending || session.Finishing || session.InterruptionPending)
            return null;

        return PlaybackSpeed(now, speed, session.HasViolentInitiator);
    }

    internal void CancelPendingWardrobe()
    {
        _wardrobePending = false;
    }

    private bool Advance(double now)
    {
        if (now < _nextStageAt || Stage == EncounterAiStage.End)
            return false;

        EncounterAiStage next = Stage switch
        {
            EncounterAiStage.Intro => EncounterAiStage.Opening,
            EncounterAiStage.Opening => RepeatStage() ? Stage : EncounterAiStage.Main,
            EncounterAiStage.Main => RepeatStage() ? Stage : EncounterAiStage.Mixed,
            EncounterAiStage.Mixed => RepeatStage() ? Stage : EncounterAiStage.Finish,
            EncounterAiStage.Finish => RepeatFinish() ? EncounterAiStage.Main : EncounterAiStage.End,
            EncounterAiStage.End => EncounterAiStage.End,
            _ => throw new InvalidOperationException("Unknown encounter AI stage.")
        };

        if (Stage == next)
        {
            Repetition++;
        }
        else
        {
            Repetition = 0;
            _repeatChance = next == EncounterAiStage.Main ? MainRepeatChance : InitialRepeatChance;
            _speedTransition = null;
        }

        Stage = next;
        _stageStartedAt = now;

        _nextStageAt = now +
            Stage switch
            {
                EncounterAiStage.Opening or EncounterAiStage.Main => DrawBetween(StageMinimumSeconds, StageMaximumSeconds),
                EncounterAiStage.Mixed => DrawBetween(StageMinimumSeconds, Repetition == 0 ? StageMaximumSeconds : MixedRepeatMaximumSeconds),
                EncounterAiStage.Finish => FinishSeconds,
                EncounterAiStage.End => 0,
                EncounterAiStage.Intro => throw new InvalidOperationException("The encounter AI intro only runs once."),
                _ => throw new InvalidOperationException("Unknown encounter AI stage.")
            };

        return true;
    }

    private void ApplyTransitionWardrobe(EncounterAiStage previous, Func<EncounterWardrobeControl, bool> apply)
    {
        if (previous == EncounterAiStage.Finish && FinishRepeats == 1)
            _outfitAdjusted |= apply(EncounterWardrobeControl.Outfit);
    }

    internal void ScheduleStageWardrobe(bool playbackLocked, Func<EncounterWardrobeControl, bool> apply)
    {
        if (Stage is not (EncounterAiStage.Opening or EncounterAiStage.Main))
            return;

        _wardrobePending = true;
        ApplyPendingWardrobe(playbackLocked, apply);
    }

    private void ApplyPendingWardrobe(bool playbackLocked, Func<EncounterWardrobeControl, bool> apply)
    {
        if (!_wardrobePending || playbackLocked)
            return;

        _wardrobePending = false;

        switch (Stage)
        {
            case EncounterAiStage.Opening:
                if (Repetition == 0)
                    apply(EncounterWardrobeControl.Shoes);
                else if (Repetition == 1)
                    AdjustUnderwear(apply);

                break;
            case EncounterAiStage.Main:
                if (Repetition != 0)
                    break;

                if (!_outfitAdjusted)
                    _outfitAdjusted = apply(EncounterWardrobeControl.Outfit);

                AdjustUnderwear(apply);

                break;
            case EncounterAiStage.Intro or EncounterAiStage.Mixed or EncounterAiStage.Finish or EncounterAiStage.End:
                break;
            default:
                throw new InvalidOperationException("Unknown encounter AI wardrobe stage.");
        }
    }

    private void AdjustUnderwear(Func<EncounterWardrobeControl, bool> apply)
    {
        if (!_underwearAdjusted)
            _underwearAdjusted = apply(EncounterWardrobeControl.Underwear);
    }

    private EncounterStyle? ChoosePosition(Func<EncounterStyle, bool> canSelect)
    {
        if (Stage is EncounterAiStage.Intro or EncounterAiStage.End)
            return null;

        bool mixed = Stage is EncounterAiStage.Mixed or EncounterAiStage.Finish;
        bool opening = Stage == EncounterAiStage.Opening || (mixed && DrawOneInThree());
        EncounterStyleCategory ordinary = opening ? (EncounterStyleCategory)_random.Next(OpeningCategoryCount) : DrawOneInThree() ? EncounterStyleCategory.Anal : EncounterStyleCategory.Vaginal;

        if (Stage == EncounterAiStage.Opening || (Stage != EncounterAiStage.Finish && _random.NextDouble() > EarlyFinishPositionChance))
            return Pick(ordinary);

        bool openingFinish = mixed && _random.NextDouble() < OpeningFinishGroupChance;
        EncounterStyleCategory finish = openingFinish ? EncounterStyleCategory.CaressClimax : EncounterStyleCategory.VaginalClimax;

        if (DrawOneInThree())
            finish = openingFinish ? EncounterStyleCategory.OralClimax : EncounterStyleCategory.AnalClimax;

        return Pick(finish) ?? Pick(ordinary);

        EncounterStyle? Pick(EncounterStyleCategory category)
        {
            const int stackCandidateLimit = 256;
            Span<int> candidates = _styles.Count <= stackCandidateLimit ? stackalloc int[_styles.Count] : new int[_styles.Count];
            var count = 0;

            for (var index = 0; index < _styles.Count; index++)
            {
                EncounterStyle style = _styles[index];

                if (style.Category == (int)category && canSelect(style))
                    candidates[count++] = index;
            }

            return count == 0 ? null : _styles[candidates[_random.Next(count)]];
        }
    }

    private float PlaybackSpeed(double now, float current, bool violentInitiator)
    {
        return Stage switch
        {
            EncounterAiStage.Intro or EncounterAiStage.End => current,
            EncounterAiStage.Opening => Repetition == 0 ? Interpolate(StandardSpeed, OpeningTargetSpeed, Math.Min((now - _stageStartedAt) / OpeningSpeedRampSeconds, 1)) : OpeningTargetSpeed,
            EncounterAiStage.Main => Fluctuate(now, current, MainMinimumSpeed, MainMaximumSpeed),
            EncounterAiStage.Mixed => Fluctuate(now, current, MixedMinimumSpeed, MixedMaximumSpeed),
            EncounterAiStage.Finish => violentInitiator ? FastFinishSpeed : StandardSpeed,
            _ => throw new InvalidOperationException("Unknown encounter AI stage.")
        };
    }

    private bool RepeatStage()
    {
        bool repeat = _random.NextDouble() <= _repeatChance;
        _repeatChance *= RepeatDecay;

        return repeat;
    }

    private bool RepeatFinish()
    {
        bool repeat = _random.NextDouble() <= _finishRepeatChance;
        _finishRepeatChance *= FinishRepeatDecay;

        if (repeat)
            FinishRepeats++;

        return repeat;
    }

    private float Fluctuate(double now, float current, double minimum, double maximum)
    {
        if (_speedTransition is { } transition && now < transition.EndsAt)
            return Interpolate(transition.Start, transition.Target, (now - transition.StartedAt) / (transition.EndsAt - transition.StartedAt));

        float start = _speedTransition?.Target ?? current;
        var target = (float)DrawBetween(minimum, maximum);
        double rate = DrawBetween(SlowestSpeedChange, FastestSpeedChange);
        _speedTransition = new SpeedTransition(start, target, now, now + Math.Abs(target - start) / rate);

        return start;
    }

    private bool DrawOneInThree() => _random.Next(OpeningCategoryCount) == LessLikelyCategory;

    private double DrawBetween(double minimum, double maximum) => minimum + (maximum - minimum) * _random.NextDouble();

    private static float Interpolate(float from, float to, double progress) => from + (to - from) * (float)progress;

    private readonly record struct SpeedTransition(float Start, float Target, double StartedAt, double EndsAt);
}