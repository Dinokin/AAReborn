using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double ActivityFadeSeconds = 0.6;

    private Action? _activityCovered;
    private double _activityFadeElapsed;
    private ColorRect? _activityPresentation;
    private Action? _activityRevealFinished;
    private bool _activityRevealing;
    private bool _groupArrivalPresentation;
    private Action? _releasePresentedActivity;

    private bool ActivityBlack => _activityPresentation is { } view && !_activityRevealing && view.Color.A >= 1;

    private void PresentPlayerActivityResult(int action, int initiator, Func<int?> resolve, Action release)
    {
        BeginActivityPresentation(CampusGroupRules.UsesRoomArrival(action));
        _releasePresentedActivity = release;

        if (ActivityBlack)
            ResolveResult();
        else
            _activityCovered = ResolveResult;

        void ResolveResult()
        {
            if (resolve() is not { } score || !ShowActivityResult(action, initiator, score))
                RevealActivity();
        }
    }

    private void BeginActivityPresentation(bool groupArrival = false)
    {
        if (_activityPresentation is not null)
            return;

        // 59D6D0 / 59D810 require a 600 ms fade to full opacity.
        _simulation.HoldPlayerForPresentation();
        _hud.Hide();
        ClearPlayerGroupLine();
        _activityFadeElapsed = 0;
        _activityRevealing = false;
        _groupArrivalPresentation = groupArrival;

        _activityPresentation = new ColorRect
        {
            Name = "ActivityPresentation",
            Color = Colors.Transparent
        };

        AddChild(_activityPresentation);
        _activityPresentation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void RevealActivity(Action? finished = null)
    {
        // 59D790 reverses the fade only after the result/message gates finish.
        if (_groupArrivalPresentation && ActivityBlack)
            HoldGroupAtCover();

        if (_effortPrompt is { } effort)
        {
            _effortPrompt = null;
            effort.Hide();
            effort.QueueFree();
            _activities.CancelEffort();
            StopPairedGesture();
        }

        if (_activityResult is { } result)
        {
            _activityResult = null;
            _activityResultCue = null;
            result.Hide();
            result.QueueFree();
        }

        _activityRevealing = true;
        _groupArrivalPresentation = false;
        _activityFadeElapsed = ActivityFadeSeconds * (1 - (_activityPresentation?.Color.A ?? 0));
        _activityCovered = null;
        _activityRevealFinished = finished;
    }

    private bool ProcessActivityPresentation(double delta)
    {
        if (_activityPresentation is not { } view || ActivityBlack)
            return false;

        if (_groupArrivalPresentation && CanAdvanceManualTravel)
            AdvanceManualTravel(Math.Min(delta, ActivityFadeSeconds - _activityFadeElapsed));

        double elapsed = _activityFadeElapsed + delta;
        _activityFadeElapsed = Math.Min(ActivityFadeSeconds, elapsed);
        var blend = (float)(_activityFadeElapsed / ActivityFadeSeconds);
        float alpha = _activityRevealing ? 1 - blend : blend;
        view.Color = new Color(0, 0, 0, alpha);

        if (blend < 1)
            return true;

        if (!_activityRevealing)
        {
            if (_groupArrivalPresentation)
                HoldGroupAtCover();

            Action? covered = _activityCovered;
            _activityCovered = null;
            covered?.Invoke();

            return true;
        }

        view.Hide();
        RemoveChild(view);
        view.QueueFree();
        _activityPresentation = null;
        Action? finished = _activityRevealFinished;
        Action? release = _releasePresentedActivity;
        _activityRevealFinished = null;
        _releasePresentedActivity = null;
        release?.Invoke();

        if (finished is not null)
        {
            finished();
        }
        else
        {
            _simulation.ReleasePlayer();
            _hud.Show();
            RefreshHud();
        }

        return true;
    }

    private void HoldGroupAtCover()
    {
        _autonomy?.StopGroupArrival();
        StopWalking();
        ClearPlayerGroupCall();
        _actor.Transform = _world.PlayerLocation.Pose;
    }
}