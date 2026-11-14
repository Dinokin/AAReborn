using Godot;

public partial class EncounterScreen
{
    private float _speed = 1;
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

        if (key.PhysicalKeycode == Key.Space)
        {
            RotateLighting();
        }
        else if (key.PhysicalKeycode == Key.R)
        {
            ApplyCamera(_resetCamera);
        }
        else if (CanAdjustPlayback && key.PhysicalKeycode is Key.A or Key.S)
        {
            ChangeSpeed(key.PhysicalKeycode == Key.S ? 0.24f : -0.24f);
        }
        else
        {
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
                ChangeSpeed(0.24f);
                break;
            case MouseButton.WheelDown:
                ChangeSpeed(-0.24f);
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
            return !_finishing && _style is { Category: < 5 };
        }
    }

    private bool MoveCamera(InputEventMouseMotion motion)
    {
        // The encounter's CCameraEditCard uses 0x5B3500 and 0x5B3A00 for the drag modes.
        var delta = motion.Relative;
        switch (motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right))
        {
            case MouseButtonMask.Left:
                var change = new Vector3(-delta.Y, -delta.X, 0) * 0.01f;
                ApplyCamera(_cameraPose with
                {
                    Angles = _cameraPose.Angles + change
                });

                return true;
            case MouseButtonMask.Right:
                ApplyCamera(_cameraPose with
                {
                    Dolly = Mathf.Clamp(_cameraPose.Dolly + delta.X * 0.1f, 1.5f, 200f),
                    Target = _cameraPose.Target + Vector3.Up * (-delta.Y * 0.1f),
                });

                return true;
            case MouseButtonMask.Left | MouseButtonMask.Right:
                var pan = _camera.Transform.Basis * new Vector3(delta.X, 0, delta.Y) * 0.1f;
                ApplyCamera(_cameraPose with
                {
                    Target = _cameraPose.Target + pan
                });

                return true;
            default:
                return false;
        }
    }

    private void ChangeSpeed(float difference)
    {
        float newSpeed = Mathf.Clamp(_speed + difference, 0.5f, 3.5f);
        _speedImpulse += Math.Max(0, newSpeed - _speed);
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
        // 0x4953E0 detects a quick speed increase, then 0x495AA0 resamples both variation axes.
        if (!_wheelChanged)
        {
            _speedImpulse = Math.Max(0, _speedImpulse - (float)delta * 10);
        }

        _wheelChanged = false;
        _variationCooldown -= delta;
        bool sudden = _variationCooldown <= 0 && _speedImpulse >= 0.75f;
        if (sudden)
        {
            _speedImpulse = 0;
            _variationCooldown = 3;
        }
        float normalizedSpeed = (_speed - 0.5f) / 3;
        var random = Random.Shared;
        for (int index = 0; index < _variation.Length; index++)
        {
            var axis = _variation[index];
            if (sudden || axis.Remaining <= 0)
            {
                axis.Remaining = (random.Next(500, 3001) + random.Next(1000, 3001) * (1 - normalizedSpeed)) / 1000.0;
                float draw = random.NextSingle();
                if (index == 0)
                {
                    float target = sudden ? draw * 0.2f : Mathf.Pow(draw, 4) * 0.5f;
                    axis.Target = (sudden ? axis.Value <= 0.5f : random.Next(2) != 0) ? 1 - target : target;
                }
                else
                {
                    axis.Target = sudden ? draw * 0.3f + 0.7f : 1 - Mathf.Pow(draw, 4);
                    if (!sudden && axis.Target < 0.5f && random.Next(3) != 0)
                    {
                        axis.Target += 0.5f;
                    }
                }
                float difference = axis.Target - axis.Value;
                float minimum = sudden ? 3 : 0.5f;
                float maximum = sudden ? 5 : (2 + normalizedSpeed * 3) * (1 - difference * difference);
                axis.Rate = Mathf.Lerp(minimum, maximum, random.NextSingle());
            }
            else
            {
                axis.Remaining -= delta;
            }

            axis.Value = Mathf.Lerp(axis.Value, axis.Target, Math.Min(1, axis.Rate * (float)delta));
        }
        _motion.SampleLoop(_elapsed, _variation[1].Value, _variation[0].Value);
    }

    private void BeginEndingSequence(int[] slots)
    {
        _endingSlots = slots;
        _endingPhase = 0;
        _finishing = true;
        _paused = false;
        _speed = 1;
        _endButton.Disabled = true;
        SetEncounterTerminalChoice(_style?.Fields[22] == "3" && Session.PairMode == 0 ? TryOutsideFinish : null);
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
        if (phase == 1)
        {
            SetEncounterTerminalChoice(null);
            if (style.Fields[22] == "2" && Session.PairMode == 0 && TryOutsideFinish())
            {
                return;
            }
        }
        if (phase == 2)
        {
            Session.CompleteClimax(style, _motion.InitiatorIsPrimary);
        }

        int index = phase switch
        {
            1 => 1,
            2 => 2,
            3 => 5,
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
                GD.PushWarning($"Could not load encounter phase {index + 1} for '{style.Stem}'. {error.Message}");
            }
        }

        ReleaseEndingControls();
    }

    private bool TryOutsideFinish()
    {
        if (_style is not { } style || !int.TryParse(style.Fields[29], out int variant) || variant < 1)
        {
            return false;
        }

        bool initiatorWasPrimary = _motion.InitiatorIsPrimary;
        try
        {
            int[] slots = EncounterStyle.LoadMotionSlots("【ブッカケ】");
            if (variant > slots.Length / 2)
            {
                return false;
            }
            // 0x497130 and 0x497510 index the ordinary and alternate slots as pairs.
            int slot = slots[(variant - 1) * 2];
            var camera = LoadCamera(FormattableString.Invariant($"cam_bkk_{slot:00}.icf"));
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
            if (style.Fields[30] != "0")
            {
                SetProp(null);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"Could not load the original ending for '{style.Stem}'. {error.Message}");

            return false;
        }
        Session.CompleteClimax(style, initiatorWasPrimary, climaxMode: 2);
        _elapsed = 0;
        ReleaseEndingControls();

        return true;
    }

    private void ReleaseEndingControls()
    {
        SetEncounterTerminalChoice(null);
        _finishing = false;
        _endButton.Disabled = false;
        SetEncounterControlPhase(looping: true);
    }
}
