using Godot;

public partial class EncounterScreen
{
    private enum EncounterEndingPhase
    {
        Initial = 0,
        Climax = 1,
        Completion = 2,
        Recovery = 3,
    }

    private const int ClimaxSlotIndex = 1;
    private const int CompletionSlotIndex = 2;
    private const int RecoverySlotIndex = 5;
    private const int EndingModeColumn = 22;
    private const int OutsideFinishVariantColumn = 29;
    private const int OutsideFinishHidePropColumn = 30;
    private const int OutsideFinishSlotsPerVariant = 2;
    private const float StandardPlaybackSpeed = 1;
    private const float PlaybackSpeedStep = 0.24f;
    private const float MinimumPlaybackSpeed = 0.5f;
    private const float MaximumPlaybackSpeed = 3.5f;
    private const float CameraRotationScale = 0.01f;
    private const float CameraDragScale = 0.1f;
    private const float MinimumCameraDolly = 1.5f;
    private const float MaximumCameraDolly = 200f;
    private float _speed = StandardPlaybackSpeed;
    private bool _paused;
    private bool _finishing;
    private int _endingPhase;
    private int[] _endingSlots = [];
    private readonly LoopAxis[] _variation = [new(), new()];
    private float _speedImpulse;
    private double _variationCooldown;
    private bool _wheelChanged;

    private sealed class LoopAxis
    {
        internal float Value;
        internal float Target;
        internal float Rate;
        internal double Remaining;
    }

    public override void _Input(InputEvent input)
    {
        if (HandleInterruptionInput(input))
        {
            return;
        }

        if (_ending || !IsVisibleInTree())
        {
            return;
        }

        if (input is InputEventMouseMotion motion)
        {
            EmitPreferenceHearts(motion);
        }
        // The original wheel state is global, including while the pointer is
        // over a control. Do not depend on the root control receiving GUI input.
        if (HandlePlaybackMouse(input))
        {
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (HandleInterruptionInput(input))
        {
            return;
        }

        if (_ending || input is not InputEventKey { Pressed: true, Echo: false } key)
        {
            return;
        }

        switch (key.PhysicalKeycode)
        {
            case Key.Space:
                RotateLighting();
                break;
            case Key.R:
                ApplyCamera(_resetCamera);
                break;
            case Key.A when CanAdjustPlayback:
                ChangeSpeed(-PlaybackSpeedStep);
                break;
            case Key.S when CanAdjustPlayback:
                ChangeSpeed(PlaybackSpeedStep);
                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (HandleInterruptionInput(input))
        {
            return;
        }

        if (_ending)
        {
            return;
        }

        if (input is InputEventMouseMotion motion && MoveCamera(motion))
        {
            AcceptEvent();

            return;
        }
        if (HandlePlaybackMouse(input))
        {
            AcceptEvent();
        }
    }

    private bool HandlePlaybackMouse(InputEvent input)
    {
        if (_ending || !CanAdjustPlayback || input is not InputEventMouseButton { Pressed: true } mouse)
        {
            return false;
        }

        // 0x4ED5F0 and 0x4953E0 map a 120-unit wheel detent to 0.24x speed.
        switch (mouse.ButtonIndex)
        {
            case MouseButton.Middle:
                _paused = !_paused;
                break;
            case MouseButton.WheelUp:
                ChangeSpeed(PlaybackSpeedStep);
                break;
            case MouseButton.WheelDown:
                ChangeSpeed(-PlaybackSpeedStep);
                break;
            default:
                return false;
        }

        return true;
    }

    private bool CanAdjustPlayback
    {
        get
        {
            return !_finishing && _style is { Category: < (int)EncounterStyleCategory.CaressClimax };
        }
    }

    private bool MoveCamera(InputEventMouseMotion motion)
    {
        // The encounter's CCameraEditCard uses 0x5B3500 and 0x5B3A00 for the drag modes.
        var delta = motion.Relative;
        var buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
        switch (buttons)
        {
            case MouseButtonMask.Left:
                RotateCamera(delta);

                return true;
            case MouseButtonMask.Right:
                MoveCameraTarget(delta);

                return true;
            case MouseButtonMask.Left | MouseButtonMask.Right:
                PanCamera(delta);

                return true;
            default:
                return false;
        }
    }

    private void RotateCamera(Vector2 delta)
    {
        float pitch = -delta.Y;
        float yaw = -delta.X;
        var change = new Vector3(pitch, yaw, 0) * CameraRotationScale;
        var pose = _cameraPose with
        {
            Angles = _cameraPose.Angles + change
        };
        ApplyCamera(pose);
    }

    private void MoveCameraTarget(Vector2 delta)
    {
        float requestedDolly = _cameraPose.Dolly + delta.X * CameraDragScale;
        var pose = _cameraPose with
        {
            Dolly = Mathf.Clamp(requestedDolly, MinimumCameraDolly, MaximumCameraDolly),
            Target = _cameraPose.Target + Vector3.Up * (-delta.Y * CameraDragScale),
        };
        ApplyCamera(pose);
    }

    private void PanCamera(Vector2 delta)
    {
        var pan = _camera.Transform.Basis * new Vector3(delta.X, 0, delta.Y) * CameraDragScale;
        var pose = _cameraPose with
        {
            Target = _cameraPose.Target + pan
        };
        ApplyCamera(pose);
    }

    private void ChangeSpeed(float difference)
    {
        float requestedSpeed = _speed + difference;
        float newSpeed = Mathf.Clamp(requestedSpeed, MinimumPlaybackSpeed, MaximumPlaybackSpeed);
        float increase = newSpeed - _speed;
        _speedImpulse += Math.Max(0, increase);
        _wheelChanged = true;
        _speed = newSpeed;
        _paused = false;
    }

    private void ResetLoopVariation()
    {
        foreach (var axis in _variation)
        {
            axis.Value = 0;
            axis.Target = 0;
            axis.Rate = 0;
            axis.Remaining = 0;
        }
        _speedImpulse = 0;
        _variationCooldown = 0;
        _wheelChanged = false;
    }

    private void SampleLoop(double delta)
    {
        const float impulseDecay = 10;
        const float suddenImpulse = 0.75f;
        const double cooldownSeconds = 3;
        const int minimumDurationMs = 500;
        const int minimumSpeedDurationMs = 1000;
        const int maximumDurationMsExclusive = 3001;
        const double millisecondsPerSecond = 1000.0;
        const float regularTargetExponent = 4;
        const float suddenVariationScale = 0.2f;
        const float regularVariationScale = 0.5f;
        const float suddenAxisScale = 0.3f;
        const float suddenAxisOffset = 0.7f;
        const float targetMidpoint = 0.5f;
        const int binaryChoices = 2;
        const int axisBiasChoices = 3;
        const float minimumSuddenRate = 3;
        const float maximumSuddenRate = 5;
        const float minimumRegularRate = 0.5f;
        const float regularBaseRate = 2;
        const float regularSpeedRate = 3;

        // 0x4953E0 detects a quick speed increase, then 0x495AA0 resamples both variation axes.
        if (!_wheelChanged)
        {
            float remainingImpulse = _speedImpulse - (float)delta * impulseDecay;
            _speedImpulse = Math.Max(0, remainingImpulse);
        }

        _wheelChanged = false;
        _variationCooldown -= delta;
        bool sudden = _variationCooldown <= 0 && _speedImpulse >= suddenImpulse;
        if (sudden)
        {
            _speedImpulse = 0;
            _variationCooldown = cooldownSeconds;
        }
        float normalizedSpeed = (_speed - MinimumPlaybackSpeed) / (MaximumPlaybackSpeed - MinimumPlaybackSpeed);
        var random = Random.Shared;
        for (int index = 0; index < _variation.Length; index++)
        {
            var axis = _variation[index];
            if (sudden || axis.Remaining <= 0)
            {
                int durationMs = random.Next(minimumDurationMs, maximumDurationMsExclusive);
                int speedDurationMs = random.Next(minimumSpeedDurationMs, maximumDurationMsExclusive);
                axis.Remaining = (durationMs + speedDurationMs * (1 - normalizedSpeed)) / millisecondsPerSecond;
                float draw = random.NextSingle();
                if (index == 0)
                {
                    float target = sudden ? draw * suddenVariationScale : Mathf.Pow(draw, regularTargetExponent) * regularVariationScale;
                    axis.Target = (sudden ? axis.Value <= targetMidpoint : random.Next(binaryChoices) != 0) ? 1 - target : target;
                }
                else
                {
                    axis.Target = sudden ? draw * suddenAxisScale + suddenAxisOffset : 1 - Mathf.Pow(draw, regularTargetExponent);
                    if (!sudden && axis.Target < targetMidpoint && random.Next(axisBiasChoices) != 0)
                    {
                        axis.Target += targetMidpoint;
                    }
                }
                float difference = axis.Target - axis.Value;
                float minimum = sudden ? minimumSuddenRate : minimumRegularRate;
                float maximum = sudden ? maximumSuddenRate : (regularBaseRate + normalizedSpeed * regularSpeedRate) * (1 - difference * difference);
                float rateDraw = random.NextSingle();
                axis.Rate = Mathf.Lerp(minimum, maximum, rateDraw);
            }
            else
            {
                axis.Remaining -= delta;
            }

            float change = axis.Rate * (float)delta;
            float weight = Math.Min(1, change);
            axis.Value = Mathf.Lerp(axis.Value, axis.Target, weight);
        }
        _motion.SampleLoop(_elapsed, _variation[1].Value, _variation[0].Value);
    }

    private void BeginEndingSequence(int[] slots)
    {
        _endingSlots = slots;
        _endingPhase = (int)EncounterEndingPhase.Initial;
        _finishing = true;
        _paused = false;
        _speed = StandardPlaybackSpeed;
        _endButton.Disabled = true;
        Func<bool>? finish = _style?.Fields[EndingModeColumn] == "3" && Session.PairMode == (int)EncounterPairMode.Mixed ? TryOutsideFinish : null;
        SetEncounterTerminalChoice(
            finish);
    }

    private void UpdateEndingSequence()
    {
        if (!_finishing || _style is not { } style || _elapsed < _motion.Duration)
        {
            return;
        }

        // 0x495D60, 0x496490, 0x4967D0 and 0x496CA0 advance the original phase clips.
        int phase = ++_endingPhase;
        EncounterAudioPhaseChanged(phase);
        if (phase == (int)EncounterEndingPhase.Climax)
        {
            SetEncounterTerminalChoice(
                null);
            if (style.Fields[EndingModeColumn] == "2" && Session.PairMode == (int)EncounterPairMode.Mixed && TryOutsideFinish())
            {
                return;
            }
        }
        if (phase == (int)EncounterEndingPhase.Completion)
        {
            Session.CompleteClimax(style, _motion.InitiatorIsPrimary);
        }

        int index = (EncounterEndingPhase)phase switch
        {
            EncounterEndingPhase.Initial => -1,
            EncounterEndingPhase.Climax => ClimaxSlotIndex,
            EncounterEndingPhase.Completion => CompletionSlotIndex,
            EncounterEndingPhase.Recovery => RecoverySlotIndex,
            _ => -1
        };
        if (index >= 0 && index < _endingSlots.Length)
        {
            try
            {
                _motion.StartPosition(style, _endingSlots[index], swapRoles: _swapped);
                _elapsed = 0;

                return;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                string message = $"Could not load encounter phase {index + 1} for '{style.Stem}'. {error.Message}";
                GD.PushWarning(message);
            }
        }

        ReleaseEndingControls();
    }

    private bool TryOutsideFinish()
    {
        if (_style is not { } style || !int.TryParse(style.Fields[OutsideFinishVariantColumn], out int variant) || variant < 1)
        {
            return false;
        }

        bool initiatorWasPrimary = _motion.InitiatorIsPrimary;
        try
        {
            int[] slots = EncounterStyle.LoadMotionSlots("【ブッカケ】");
            if (variant > slots.Length / OutsideFinishSlotsPerVariant)
            {
                return false;
            }
            // 0x497130 and 0x497510 index the ordinary and alternate slots as pairs.
            int slot = slots[(variant - 1) * OutsideFinishSlotsPerVariant];
            FormattableString cameraName = $"cam_bkk_{slot:00}.icf";
            string cameraMember = FormattableString.Invariant(cameraName);
            var camera = LoadCamera(cameraMember);
            var placement = EncounterProps.FinishPlacement(slot);
            _motion.StartOutsideFinish(slot);
            _male?.Hide();
            if (placement is { } position)
            {
                _stage.Transform = position;
            }

            if (camera is { } pose)
            {
                _resetCamera = pose;
                if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                {
                    ApplyCamera(pose);
                }
            }
            if (style.Fields[OutsideFinishHidePropColumn] != "0")
            {
                SetProp(null);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load the original ending for '{style.Stem}'. {error.Message}";
            GD.PushWarning(message);

            return false;
        }
        Session.CompleteClimax(style, initiatorWasPrimary, climaxMode: (int)EncounterClimaxMode.Outside);
        _elapsed = 0;
        ReleaseEndingControls();

        return true;
    }

    private void ReleaseEndingControls()
    {
        SetEncounterTerminalChoice(
            null);
        _finishing = false;
        _endButton.Disabled = false;
        SetEncounterControlPhase(looping: true);
    }
}
