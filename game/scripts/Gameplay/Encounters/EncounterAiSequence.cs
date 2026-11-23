using AAReborn.Content.Original;
using AAReborn.Characters.Rendering.HighDetail;

namespace AAReborn.Gameplay.Encounters;

internal enum EncounterAiStage
{
    Intro,
    Opening,
    Main,
    Mixed,
    Finish,
    End,
}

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

    private readonly IReadOnlyList<EncounterStyle> _styles;
    private readonly Random _random;
    private double _stageStartedAt;
    private double _nextStageAt;
    private double _repeatChance;
    private double _finishRepeatChance = InitialRepeatChance;
    private SpeedTransition? _speedTransition;
    private bool _wardrobePending;
    private bool _outfitAdjusted;
    private bool _underwearAdjusted;

    private readonly record struct SpeedTransition(float Start, float Target, double StartedAt, double EndsAt);

    internal EncounterAiStage Stage
    {
        get; private set;
    }
    internal int Repetition
    {
        get; private set;
    }
    internal int FinishRepeats
    {
        get; private set;
    }

    internal EncounterAiSequence(IReadOnlyList<EncounterStyle> styles, Random random, double now)
    {
        _styles = styles;
        _random = random;
        _nextStageAt = now + DrawBetween(IntroMinimumSeconds, IntroMaximumSeconds);
    }

    internal bool Advance(double now)
    {
        if (now < _nextStageAt || Stage == EncounterAiStage.End)
            return false;

        var next = Stage switch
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
        _nextStageAt = now + (Stage switch
        {
            EncounterAiStage.Opening or EncounterAiStage.Main => DrawBetween(StageMinimumSeconds, StageMaximumSeconds),
            EncounterAiStage.Mixed => DrawBetween(StageMinimumSeconds, Repetition == 0 ? StageMaximumSeconds : MixedRepeatMaximumSeconds),
            EncounterAiStage.Finish => FinishSeconds,
            EncounterAiStage.End => 0,
            EncounterAiStage.Intro => throw new InvalidOperationException("The encounter AI intro only runs once."),
            _ => throw new InvalidOperationException("Unknown encounter AI stage.")
        });

        return true;
    }

    internal void ApplyTransitionWardrobe(EncounterAiStage previous, Func<EncounterWardrobeControl, bool> apply)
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

    internal void ApplyPendingWardrobe(bool playbackLocked, Func<EncounterWardrobeControl, bool> apply)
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

    internal EncounterStyle? ChoosePosition(Func<EncounterStyle, bool> canSelect)
    {
        if (Stage is EncounterAiStage.Intro or EncounterAiStage.End)
            return null;

        bool mixed = Stage is EncounterAiStage.Mixed or EncounterAiStage.Finish;
        bool opening = Stage == EncounterAiStage.Opening || mixed && DrawOneInThree();
        var ordinary = opening
            ? (EncounterStyleCategory)_random.Next(OpeningCategoryCount)
            : DrawOneInThree() ? EncounterStyleCategory.Anal : EncounterStyleCategory.Vaginal;
        if (Stage == EncounterAiStage.Opening || Stage != EncounterAiStage.Finish && _random.NextDouble() > EarlyFinishPositionChance)
            return Pick(ordinary);

        bool openingFinish = mixed && _random.NextDouble() < OpeningFinishGroupChance;
        var finish = openingFinish
            ? EncounterStyleCategory.CaressClimax
            : EncounterStyleCategory.VaginalClimax;
        if (DrawOneInThree())
            finish = openingFinish ? EncounterStyleCategory.OralClimax : EncounterStyleCategory.AnalClimax;

        return Pick(finish) ?? Pick(ordinary);

        EncounterStyle? Pick(EncounterStyleCategory category)
        {
            var candidates = _styles.Where(Matches).ToArray();

            return candidates.Length == 0 ? null : candidates[_random.Next(candidates.Length)];

            bool Matches(EncounterStyle style)
            {
                return style.Category == (int)category && canSelect(style);
            }
        }
    }

    internal float PlaybackSpeed(double now, float current, bool violentInitiator)
    {
        return Stage switch
        {
            EncounterAiStage.Intro or EncounterAiStage.End => current,
            EncounterAiStage.Opening => Repetition == 0
                ? Interpolate(StandardSpeed, OpeningTargetSpeed, Math.Min((now - _stageStartedAt) / OpeningSpeedRampSeconds, 1))
                : OpeningTargetSpeed,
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
        float target = (float)DrawBetween(minimum, maximum);
        double rate = DrawBetween(SlowestSpeedChange, FastestSpeedChange);
        _speedTransition = new(start, target, now, now + Math.Abs(target - start) / rate);

        return start;
    }

    private bool DrawOneInThree()
    {
        return _random.Next(OpeningCategoryCount) == LessLikelyCategory;
    }

    private double DrawBetween(double minimum, double maximum)
    {
        return minimum + (maximum - minimum) * _random.NextDouble();
    }

    private static float Interpolate(float from, float to, double progress)
    {
        return from + (to - from) * (float)progress;
    }
}
