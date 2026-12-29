using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const double FadeSeconds = 0.5;
    private const float CoveredAlpha = 0.999f;
    private static readonly FadeTiming MenuFade = new(0.25, 0.25);
    private ColorRect _fade = null!;
    private Tween? _reveal;

    private void FadeTo(Action swap, AudioStream? cue, Color? tint = null, FadeTiming? timing = null)
    {
        if (_fade.Visible)
            return;

        PlayClick(cue);
        Tween tween = CoverScene(swap, tint ?? Colors.Black, timing?.Cover ?? FadeSeconds);
        Reveal(tween, timing?.Reveal ?? FadeSeconds);
    }

    private Tween CoverScene(Action swap, Color tint, double duration)
    {
        Tween tween = BeginFade(tint, 0);
        tween.TweenProperty(_fade, "color:a", 1.0, duration);
        tween.TweenCallback(Callable.From(swap));

        return tween;
    }

    private void FadeWhenReady(Action swap, AudioStream? cue, Color tint, FadeTiming timing)
    {
        if (!_fade.Visible)
            FadeTo(swap, cue, tint, timing);
        else if (_fade.Color.A >= CoveredAlpha)
            swap();
        else
            WaitForReveal(swap, cue, tint, timing);
    }

    private void WaitForReveal(Action swap, AudioStream? cue, Color tint, FadeTiming timing)
    {
        // Empty dialogue can complete during a reveal. Starting a nested fade would drop the swap.
        _fade.VisibilityChanged += WhenRevealed;

        void WhenRevealed()
        {
            if (_fade.Visible)
                return;

            _fade.VisibilityChanged -= WhenRevealed;
            FadeTo(swap, cue, tint, timing);
        }
    }

    private Tween BeginFade(Color tint, float alpha)
    {
        _fade.MouseFilter = MouseFilterEnum.Stop;
        _fade.Color = new Color(tint, alpha);
        _fade.Show();

        return CreateTween();
    }

    private void Reveal(Tween tween, double duration)
    {
        tween.TweenCallback(Callable.From(StartReveal));
        tween.TweenProperty(_fade, "color:a", 0.0, duration);
        tween.TweenCallback(Callable.From(CompleteSceneReveal));

        void StartReveal()
        {
            if (_departingCampus is { Resuming: true })
            {
                tween.Kill();
                RevealDeparture();

                return;
            }

            if (_campusAwaitingReveal is not null)
                return;

            _reveal = tween;
            _fade.MouseFilter = MouseFilterEnum.Ignore;
        }
    }

    private void CompleteSceneReveal()
    {
        _reveal = null;
        _fade.Hide();

        if (_campusAwaitingReveal is not { } campus)
            return;

        _campusAwaitingReveal = null;
        campus.ProcessMode = ProcessModeEnum.Inherit;
        campus.ResumeRestoredPresentation();
    }

    private readonly record struct FadeTiming(double Cover, double Reveal);
}