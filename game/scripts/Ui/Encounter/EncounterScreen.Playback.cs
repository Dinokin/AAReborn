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
    private const float InitialEndingPlaybackSpeed = 4;
    private const float ClimaxTransitionSeconds = 0.1f;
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
    private readonly LoopAxis _endingSpeed = new();
    private bool _recoverySecond;

    private sealed class LoopAxis
    {
        internal float CurrentCoordinate;
        internal float Target;
        internal float Rate;
        internal double Remaining;
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (HandleInterruptionInput(inputEvent))
        {
            return;
        }

        if (_ending || !IsVisibleInTree())
        {
            return;
        }

        if (inputEvent is InputEventMouseButton { ButtonIndex: MouseButton.Left } click && HandleFocusClick(click))
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (inputEvent is InputEventMouseMotion motion)
        {
            EmitPreferenceHearts(motion);
        }
        if (inputEvent is InputEventKey { Pressed: true } keyEvent && GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit) && HandleCameraShortcut(keyEvent))
        {
            GetViewport().SetInputAsHandled();

            return;
        }
        if (inputEvent is InputEventKey { Pressed: false } released)
        {
            Key releasedCode = GameCameraShortcuts.Code(released);
            if (GameCameraShortcuts.Command(releasedCode) != CameraShortcut.None || releasedCode is Key.Q or Key.W or Key.E)
            {
                _cameraMarkerActive = false;
                RefreshCameraMarker();
            }
        }
        // The original wheel state is global, including while the pointer is
        // over a control. Do not depend on the root control receiving GUI input.
        if (HandlePlaybackMouse(inputEvent))
        {
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent inputEvent)
    {
        if (HandleInterruptionInput(inputEvent))
        {
            return;
        }

        if (_ending || inputEvent is not InputEventKey { Pressed: true } keyEvent || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
        {
            return;
        }

        if (keyEvent.Echo)
        {
            return;
        }

        Key code = GameCameraShortcuts.Code(keyEvent);
        switch (code)
        {
            case Key.Space:
                RotateLighting();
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

    public override void _GuiInput(InputEvent inputEvent)
    {
        if (HandleInterruptionInput(inputEvent))
        {
            return;
        }

        if (_ending)
        {
            return;
        }

        if (inputEvent is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            _cameraMarkerActive = button.Pressed || (button.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0;
            RefreshCameraMarker();
        }

        if (inputEvent is InputEventMouseMotion motion && MoveCamera(motion))
        {
            AcceptEvent();

            return;
        }
        if (HandlePlaybackMouse(inputEvent))
        {
            AcceptEvent();
        }
    }

    private bool HandlePlaybackMouse(InputEvent inputEvent)
    {
        if (_ending || !CanAdjustPlayback || inputEvent is not InputEventMouseButton { Pressed: true } mouse)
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
            return !Session.UsesEncounterAi && !_finishing && _style is { Category: < (int)EncounterStyleCategory.CaressClimax };
        }
    }

    private bool MoveCamera(InputEventMouseMotion motion)
    {
        // The encounter's CCameraEditCard uses 0x5B3500 and 0x5B3A00 for the drag modes.
        var delta = motion.Relative;
        var buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
        _cameraMarkerActive = buttons != 0;
        RefreshCameraMarker();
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
            axis.CurrentCoordinate = 0;
            axis.Target = 0;
            axis.Rate = 0;
            axis.Remaining = 0;
        }
        _speedImpulse = 0;
        _variationCooldown = 0;
        _wheelChanged = false;
    }

    private void SampleLoop(double delta, bool completion = false)
    {
        const float impulseDecay = 10;
        const float suddenImpulse = 0.75f;
        const double cooldownSeconds = 3;
        const int minimumDurationMs = 500;
        const int minimumSpeedDurationMs = 1000;
        const int maximumDurationMsExclusive = 3001;
        const int completionMinimumDurationMs = 100;
        const int completionMaximumDurationMsExclusive = 501;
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
        bool sudden = !completion && _variationCooldown <= 0 && _speedImpulse >= suddenImpulse;
        if (sudden)
        {
            _speedImpulse = 0;
            _variationCooldown = cooldownSeconds;
        }
        float normalizedSpeed = (_speed - MinimumPlaybackSpeed) / (MaximumPlaybackSpeed - MinimumPlaybackSpeed);
        var random = Random.Shared;
        for (int axisIndex = 0; axisIndex < _variation.Length; axisIndex++)
        {
            var axis = _variation[axisIndex];
            if (sudden || axis.Remaining <= 0)
            {
                int minimumDuration = completion ? completionMinimumDurationMs : minimumDurationMs;
                int minimumSpeedDuration = completion ? completionMinimumDurationMs : minimumSpeedDurationMs;
                int maximumDuration = completion ? completionMaximumDurationMsExclusive : maximumDurationMsExclusive;
                int durationMs = random.Next(minimumDuration, maximumDuration);
                int speedDurationMs = random.Next(minimumSpeedDuration, maximumDuration);
                axis.Remaining = (durationMs + speedDurationMs * (1 - normalizedSpeed)) / millisecondsPerSecond;
                float draw = random.NextSingle();
                if (axisIndex == 0)
                {
                    float targetOffset = sudden ? draw * suddenVariationScale : Mathf.Pow(draw, regularTargetExponent) * regularVariationScale;
                    axis.Target = (sudden ? axis.CurrentCoordinate <= targetMidpoint : random.Next(binaryChoices) != 0) ? 1 - targetOffset : targetOffset;
                }
                else
                {
                    axis.Target = sudden ? draw * suddenAxisScale + suddenAxisOffset : 1 - Mathf.Pow(draw, regularTargetExponent);
                    if (!sudden && axis.Target < targetMidpoint && random.Next(axisBiasChoices) != 0)
                    {
                        axis.Target += targetMidpoint;
                    }
                }
                float difference = axis.Target - axis.CurrentCoordinate;
                float minimumRate = sudden ? minimumSuddenRate : minimumRegularRate;
                float maximumRate = sudden ? maximumSuddenRate : (regularBaseRate + normalizedSpeed * regularSpeedRate) * (1 - difference * difference);
                float rateDraw = random.NextSingle();
                axis.Rate = Mathf.Lerp(minimumRate, maximumRate, rateDraw);
            }
            else
            {
                axis.Remaining -= delta;
            }

            float change = axis.Rate * (float)delta;
            float blendWeight = Math.Min(1, change);
            axis.CurrentCoordinate = Mathf.Lerp(axis.CurrentCoordinate, axis.Target, blendWeight);
        }
        _motion.SampleLoop(_elapsed, _variation[1].CurrentCoordinate, _variation[0].CurrentCoordinate);
    }

    private void UpdateEndingPlaybackSpeed(double delta)
    {
        if (_style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } || _endingPhase != (int)EncounterEndingPhase.Completion || OutsideFinishEffectActive)
        {
            return;
        }

        const float speedOffset = 0.75f;
        const float randomSpeedRange = 2.25f;
        const float speedWrap = 1.5f;
        const float minimumRate = 2;
        const float rateRange = 3;
        const int minimumDurationMs = 500;
        const int maximumDurationMsExclusive = 2001;
        const double millisecondsPerSecond = 1000;
        if (_endingSpeed.Remaining <= 0)
        {
            _endingSpeed.Target = (_speed + speedOffset + Random.Shared.NextSingle() * randomSpeedRange) % speedWrap + speedOffset;
            _endingSpeed.Remaining = Random.Shared.Next(minimumDurationMs, maximumDurationMsExclusive) / millisecondsPerSecond;
            _endingSpeed.Rate = minimumRate + Random.Shared.NextSingle() * rateRange;
        }
        else
        {
            _endingSpeed.Remaining -= delta;
        }

        float speedBlendWeight = Math.Min(1, _endingSpeed.Rate * (float)delta);
        _speed = Mathf.Lerp(_speed, _endingSpeed.Target, speedBlendWeight);
    }

    private void SampleEndingMotion(double delta)
    {
        if (_style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } || OutsideFinishEffectActive)
        {
            _motion.Sample(_elapsed);

            return;
        }

        switch ((EncounterEndingPhase)_endingPhase)
        {
            case EncounterEndingPhase.Initial:
            case EncounterEndingPhase.Climax:
                _motion.Sample(_elapsed);
                break;
            case EncounterEndingPhase.Completion:
                SampleLoop(delta, completion: true);
                break;
            case EncounterEndingPhase.Recovery:
                SampleRecoveryMotion(delta);
                break;
            default:
                throw new InvalidOperationException("Unknown encounter ending phase.");
        }
    }

    private void SampleRecoveryMotion(double delta)
    {
        if (!_motion.HasRecoveryVariations)
        {
            _motion.Sample(_elapsed);

            return;
        }

        const double recoveryDecaySeconds = 60;
        const float minimumAmplitudeScale = 0.5f;
        const float maximumAmplitudeOffset = 0.3f;
        const float minimumSpeedScale = 0.75f;
        const float maximumSpeedScale = 1.5f;
        const double millisecondsPerSecond = 1000;
        const int minimumWaitMs = 500;
        const int waitDecayRangeMs = 1000;
        const int maximumWaitVariationMs = 3000;
        const int durationRoundingMs = 1;
        const int binaryChoices = 2;
        const float fadeStart = 0.5f;
        float recovery = 1 - (float)Math.Min(_elapsed / recoveryDecaySeconds, 1);
        float decay = recovery * recovery;
        var variation = _variation[0];
        if (variation.Remaining <= 0 && decay > 0)
        {
            _recoverySecond = Random.Shared.Next(binaryChoices) != 0;
            float minimumAmplitude = minimumAmplitudeScale * decay;
            float maximumAmplitude = Math.Min(1, maximumAmplitudeOffset + decay);
            float amplitudeDraw = Random.Shared.NextSingle();
            variation.Target = Mathf.Lerp(minimumAmplitude, maximumAmplitude, amplitudeDraw);
            float minimumSpeed = minimumSpeedScale * (1 + decay);
            float maximumSpeed = minimumSpeedScale + maximumSpeedScale * decay;
            float speedDraw = Random.Shared.NextSingle();
            variation.Rate = Mathf.Lerp(minimumSpeed, maximumSpeed, speedDraw);
            float duration = _motion.RecoveryVariationDuration(_recoverySecond);
            int cycleMs = (int)(duration / variation.Rate * millisecondsPerSecond + durationRoundingMs);
            float waitDecay = 1 - decay;
            int waitMs = (int)(waitDecay * waitDecayRangeMs + minimumWaitMs);
            int maximumWaitMs = (int)(waitDecay * maximumWaitVariationMs);
            int maximumWaitMsExclusive = maximumWaitMs + 1;
            int randomWaitMs = Random.Shared.Next(maximumWaitMsExclusive);
            variation.Remaining = (cycleMs + waitMs + randomWaitMs) / millisecondsPerSecond;
            variation.CurrentCoordinate = 0;
        }

        variation.Remaining -= delta;
        variation.CurrentCoordinate += variation.Rate * (float)delta;
        float clipDuration = _motion.RecoveryVariationDuration(_recoverySecond);
        variation.CurrentCoordinate = Math.Min(variation.CurrentCoordinate, clipDuration);
        float progress = variation.CurrentCoordinate / clipDuration;
        float envelope = progress <= fadeStart ? 1 : (1 - progress) / (1 - fadeStart);
        float amplitudeWeight = variation.Target * envelope;
        _motion.SampleRecovery(
            _elapsed,
            variation.CurrentCoordinate,
            _recoverySecond,
            amplitudeWeight);
    }

    private void BeginEndingSequence(int[] slots)
    {
        int preferenceRoleMask = CurrentClimaxRoleMask(_style!);
        Session.EnterPreClimax(_style!, _motion.InitiatorIsPrimary, preferenceRoleMask);
        _endingSlots = slots;
        _endingPhase = (int)EncounterEndingPhase.Initial;
        _finishing = true;
        _paused = false;
        // 495D60 uses 4x for the pre-climax clip until its dialogue ends.
        _speed = InitialEndingPlaybackSpeed;
        _endButton.Disabled = true;
        Func<bool>? outsideFinishChoice = _style?.Fields[EndingModeColumn] == "3" && Session.PairMode == (int)EncounterPairMode.Mixed ? TryOutsideFinish : null;
        SetEncounterTerminalChoice(
            outsideFinishChoice);
    }

    private int CurrentClimaxRoleMask(EncounterStyle style)
    {
        var matches = Session.CurrentPreferenceMatches(style);
        int primary = _motion.InitiatorIsPrimary ? matches.Initiator : matches.Recipient;
        int secondary = _motion.InitiatorIsPrimary ? matches.Recipient : matches.Initiator;

        return (primary > 0 ? 1 : 0) | (secondary > 0 ? 2 : 0);
    }

    private void UpdateEndingSequence()
    {
        if (_style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } style || OutsideFinishEffectActive)
        {
            return;
        }

        bool voicesFinished = EncounterVoicesFinished();
        int nextEndingPhase;
        switch ((EncounterEndingPhase)_endingPhase)
        {
            case EncounterEndingPhase.Initial:
                if (!voicesFinished)
                {
                    return;
                }

                nextEndingPhase = (int)EncounterEndingPhase.Climax;
                break;
            case EncounterEndingPhase.Climax:
                if (voicesFinished)
                {
                    nextEndingPhase = (int)EncounterEndingPhase.Recovery;
                }
                else if (_elapsed >= _motion.Duration)
                {
                    nextEndingPhase = (int)EncounterEndingPhase.Completion;
                }
                else
                {
                    return;
                }

                break;
            case EncounterEndingPhase.Completion:
                if (!voicesFinished)
                {
                    return;
                }

                nextEndingPhase = (int)EncounterEndingPhase.Recovery;
                break;
            case EncounterEndingPhase.Recovery:
                return;
            default:
                throw new InvalidOperationException("Unknown encounter ending phase.");
        }

        // 496190 waits for voices; 4967D0 starts the completion clip at the
        // animation endpoint and enters recovery when the climax voices end.
        int previousEndingPhase = _endingPhase;
        if (previousEndingPhase == (int)EncounterEndingPhase.Completion)
        {
            int preferenceRoleMask = CurrentClimaxRoleMask(style);
            Session.LeaveCompletion(
                style,
                _motion.InitiatorIsPrimary,
                preferenceRoleMask,
                completed: true);
        }
        _endingPhase = nextEndingPhase;
        EncounterAudioPhaseChanged(nextEndingPhase);
        if (nextEndingPhase == (int)EncounterEndingPhase.Climax)
        {
            _speed = StandardPlaybackSpeed;
            ResetLoopVariation();
            _endingSpeed.Remaining = 0;
            SetEncounterTerminalChoice(
                null);
            if (style.Fields[EndingModeColumn] == "2" && Session.PairMode == (int)EncounterPairMode.Mixed && TryOutsideFinish())
            {
                return;
            }
        }
        if (previousEndingPhase == (int)EncounterEndingPhase.Climax && _elapsed >= _motion.Duration)
        {
            Session.CompleteClimax(style, _motion.InitiatorIsPrimary);
            _motion.RememberOralFinishes(Session);
            EncounterEffectsClimaxCompleted();
        }

        int endingSlotIndex = (EncounterEndingPhase)nextEndingPhase switch
        {
            EncounterEndingPhase.Initial => -1,
            EncounterEndingPhase.Climax => ClimaxSlotIndex,
            EncounterEndingPhase.Completion => CompletionSlotIndex,
            EncounterEndingPhase.Recovery => RecoverySlotIndex,
            _ => throw new InvalidOperationException("Unknown encounter ending phase.")
        };
        if (endingSlotIndex >= 0 && endingSlotIndex < _endingSlots.Length)
        {
            try
            {
                float fadeSeconds = nextEndingPhase == (int)EncounterEndingPhase.Climax ? ClimaxTransitionSeconds : 0;
                _motion.StartPosition(
                    style,
                    _endingSlots[endingSlotIndex],
                    swapRoles: _swapped,
                    fadeSeconds: fadeSeconds);
                if (nextEndingPhase == (int)EncounterEndingPhase.Climax)
                    ShowEncounterMouthLiquid(style);

                _elapsed = 0;
                if (nextEndingPhase == (int)EncounterEndingPhase.Recovery)
                {
                    _speed = StandardPlaybackSpeed;
                    ResetLoopVariation();
                    ReleaseEndingControls();
                }
                else if (nextEndingPhase == (int)EncounterEndingPhase.Completion)
                {
                    // 4967D0 -> 497A90 enables position changes before speech ends.
                    ReleaseEndingControls();
                }

                return;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                string message = $"Could not load encounter phase {endingSlotIndex + 1} for '{style.Stem}'. {error.Message}";
                GD.PushWarning(message);
            }
        }

        ReleaseEndingControls();
    }

    private void ShowEncounterMouthLiquid(EncounterStyle style)
    {
        string roles = style.Fields[VoiceRoleColumn];
        ShowForParticipant(Session.Initiator, initiator: true);
        ShowForParticipant(Session.Recipient, initiator: false);

        void ShowForParticipant(CampusEncounterSession.Participant participant, bool initiator)
        {
            if (participant.Gender != 1)
                return;

            bool primary = initiator == _motion.InitiatorIsPrimary;
            string mouthParts = style.Fields[primary ? PrimaryVoicePartsColumn : PartnerVoicePartsColumn];
            string partnerParts = style.Fields[primary ? PartnerVoicePartsColumn : PrimaryVoicePartsColumn];
            // 4966D0 checks both contact parts and the partner's climax role.
            if (mouthParts.AsSpan().IndexOfAny('舐', '咥') >= 0 && partnerParts.Contains('チ') && (roles.Contains('両') || roles.Contains(primary ? '受' : '責')))
                _motion.ShowMouthLiquid(initiator);
        }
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
            int[] slots = OriginalEncounterCatalog.LoadMotionSlots("【ブッカケ】");
            if (variant > slots.Length / OutsideFinishSlotsPerVariant)
            {
                return false;
            }
            // 0x497130 and 0x497510 index the ordinary and alternate slots as pairs.
            int firstSlot = (variant - 1) * OutsideFinishSlotsPerVariant;
            _outsideFinishCovered = _liquidMember.Liquid.Covered;
            _outsideFinishAlternateSlot = slots[firstSlot + 1];
            int slot = slots[firstSlot + (_outsideFinishCovered ? 1 : 0)];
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
            BeginOutsideFinishEffect();
            _speed = StandardPlaybackSpeed;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load the original ending for '{style.Stem}'. {error.Message}";
            GD.PushWarning(message);

            return false;
        }
        Session.CompleteClimax(style, initiatorWasPrimary, climaxMode: (int)EncounterClimaxMode.Outside);
        _elapsed = 0;

        return true;
    }

    private void ReleaseEndingControls()
    {
        SetEncounterTerminalChoice(
            null);
        _finishing = false;
        _endButton.Disabled = Session.UsesEncounterAi;
        SetEncounterControlPhase(looping: true);
    }
}
