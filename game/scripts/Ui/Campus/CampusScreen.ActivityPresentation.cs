using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double ActivityFadeSeconds = 0.6;
    private static readonly Rect2 ActivityCaptionBounds = new(
        0,
        624,
        1280,
        96);
    private static readonly Rect2 ActivitySpeakerBounds = new(
        0,
        592,
        320,
        32);
    private ColorRect? _activityPresentation;
    private Control? _activityChrome;
    private double _activityFadeElapsed;
    private bool _activityRevealing;
    private bool _groupArrivalPresentation;
    private Action? _activityCovered;
    private Action? _activityRevealFinished;
    private Action? _releasePresentedActivity;

    private void PresentPlayerActivityResult(int action, int initiator, Func<int?> resolve, Action release)
    {
        BeginActivityPresentation(groupArrival: CampusGroupRules.UsesRoomArrival(action));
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

    private void BeginActivityPresentation(bool showDialogueChrome = true, bool groupArrival = false)
    {
        if (_activityPresentation is not null)
        {
            return;
        }
        // 59C940 creates the black view and the original caption sprites;
        // 59D6D0 / 59D810 require a 600 ms fade to full opacity.
        _playerActivity = true;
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
        if (!showDialogueChrome)
            return;

        _activityChrome = new Control
        {
            Name = "DialogueChrome",
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _activityPresentation.AddChild(_activityChrome);
        foreach (var (name, file, bounds) in new (string, string, Rect2)[]
        {
            ("CaptionBand", "sp_06_01_02.tga", ActivityCaptionBounds),
            ("SpeakerPlate", "sp_06_01_01.tga", ActivitySpeakerBounds),
        })
        {
            global::Godot.Control dialogueChrome = _activityChrome;
            global::Godot.Node chromeImage = new TextureRect
            {
                Name = name,
                Texture = Assets.Instance.Texture(file),
                Position = bounds.Position,
                Size = bounds.Size,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            dialogueChrome.AddChild(chromeImage);
        }
    }

    private bool ActivityBlack
    {
        get
        {
            return _activityPresentation is { } view && !_activityRevealing && view.Color.A >= 1;
        }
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
        _activityChrome?.Hide();
    }

    private bool ProcessActivityPresentation(double delta)
    {
        if (_activityPresentation is not { } view || ActivityBlack)
        {
            return false;
        }

        if (_groupArrivalPresentation && CanAdvanceManualTravel)
            AdvanceManualTravel(Math.Min(delta, ActivityFadeSeconds - _activityFadeElapsed));

        double elapsed = _activityFadeElapsed + delta;
        _activityFadeElapsed = Math.Min(ActivityFadeSeconds, elapsed);
        float blend = (float)(_activityFadeElapsed / ActivityFadeSeconds);
        var fadeTarget = view;
        float alpha = _activityRevealing ? 1 - blend : blend;
        fadeTarget.Color = new Color(
            0,
            0,
            0,
            alpha);
        if (blend < 1)
        {
            return true;
        }

        if (!_activityRevealing)
        {
            if (_groupArrivalPresentation)
                HoldGroupAtCover();

            _activityChrome?.Show();
            var covered = _activityCovered;
            _activityCovered = null;
            covered?.Invoke();

            return true;
        }
        view.Hide();
        RemoveChild(view);
        view.QueueFree();
        _activityPresentation = null;
        _activityChrome = null;
        var finished = _activityRevealFinished;
        var release = _releasePresentedActivity;
        _activityRevealFinished = null;
        _releasePresentedActivity = null;
        release?.Invoke();
        if (finished is not null)
        {
            finished();
        }
        else
        {
            _playerActivity = false;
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
