using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const int ClimaxSlotIndex = 1;
    private const int CompletionSlotIndex = 2;
    private const int RecoverySlotIndex = 5;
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
    private readonly CameraTouchGestures _cameraTouch = new();
    private float _speed = StandardPlaybackSpeed;
    private bool _paused;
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
        if (IsInterruptionActive)
        {
            return;
        }

        if (Session.Ending || !IsVisibleInTree())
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
        if (IsInterruptionActive)
        {
            return;
        }

        if (Session.Ending || inputEvent is not InputEventKey { Pressed: true } keyEvent || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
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
        if (IsInterruptionActive)
        {
            _cameraTouch.Reset();
            return;
        }

        if (Session.Ending)
        {
            _cameraTouch.Reset();
            return;
        }

        if (OS.HasFeature("android") && HandleCameraTouch(inputEvent))
            return;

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

    private bool HandleCameraTouch(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && motion.Device == InputEvent.DeviceIdEmulation)
            return true;

        if (_cameraTouch.Handle(input) is not { } gesture)
            return false;

        _cameraMarkerActive = _cameraTouch.Active;
        if (gesture.Orbit != Vector2.Zero)
            RotateCamera(gesture.Orbit);
        if (gesture.Pan != Vector2.Zero)
            PanCamera(gesture.Pan);
        if (gesture.Scale != 1f)
        {
            float dolly = Mathf.Clamp(_cameraPose.Dolly / gesture.Scale, MinimumCameraDolly, MaximumCameraDolly);
            ApplyCamera(_cameraPose with { Dolly = dolly });
        }
        RefreshCameraMarker();
        AcceptEvent();

        return true;
    }

    private bool HandlePlaybackMouse(InputEvent inputEvent)
    {
        if (Session.Ending || !CanAdjustPlayback || inputEvent is not InputEventMouseButton { Pressed: true } mouse)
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
            return !UsesEncounterAi && !Session.Finishing && _style is { Category: < (int)EncounterStyleCategory.CaressClimax };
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
        if (_style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } || Session.EndingPhase != EncounterEndingPhase.Completion || OutsideFinishEffectActive || UseEndingMotionTiming)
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

        switch (Session.EndingPhase)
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
        bool offerOutsideFinish = Session.BeginRenderedEnding(_style!, Session.PlaybackRoles.InitiatorPrimary);
        _endingSlots = slots;
        _paused = false;
        _speed = InitialEndingPlaybackSpeed;
        RefreshPlayerEndButton();
        Func<bool>? outsideFinishChoice = offerOutsideFinish ? TryOutsideFinish : null;
        _setEncounterTerminalChoice?.Invoke(outsideFinishChoice);
    }

    private void UpdateEndingSequence(double delta)
    {
        if (_style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } style || OutsideFinishEffectActive)
        {
            return;
        }

        var phase = Session.EndingPhase;
        bool useMotionTiming = UseEndingMotionTiming;
        bool voicesFinished = phase == EncounterEndingPhase.Initial ? PreClimaxVoicesFinished(style, delta, useMotionTiming) : EncounterVoicesFinished(useMotionTiming);
        bool motionFinished = useMotionTiming ? _elapsed >= _motion.Duration : phase == EncounterEndingPhase.Climax && _motion.EndingMotionFinished;
        var advance = Session.ObserveEndingPlayback(style, voicesFinished, motionFinished, useMotionTiming);
        if (advance is null)
            return;

        var nextEndingPhase = advance.Current;
        if (nextEndingPhase == EncounterEndingPhase.Climax)
        {
            _speed = StandardPlaybackSpeed;
            ResetLoopVariation();
            _endingSpeed.Remaining = 0;
            _setEncounterTerminalChoice?.Invoke(null);
            if (Session.UsesAutomaticOutsideFinish(style))
            {
                if (!TryOutsideFinish())
                    SkipUnavailableFinish();

                return;
            }
        }
        if (advance.ClimaxRecorded)
        {
            _motion.RememberOralFinishes(Session.Initiator.Oral != 0, Session.Recipient.Oral != 0);
            EncounterEffectsClimaxCompleted();
        }

        int endingSlotIndex = nextEndingPhase switch
        {
            EncounterEndingPhase.Initial => -1,
            EncounterEndingPhase.Climax => ClimaxSlotIndex,
            EncounterEndingPhase.Completion => CompletionSlotIndex,
            EncounterEndingPhase.Recovery => RecoverySlotIndex,
            _ => throw new InvalidOperationException("Unknown encounter ending phase.")
        };
        bool motionLoaded = false;
        if (endingSlotIndex >= 0 && endingSlotIndex < _endingSlots.Length)
        {
            try
            {
                float fadeSeconds = nextEndingPhase == EncounterEndingPhase.Climax ? ClimaxTransitionSeconds : 0;
                var roles = Session.PlanPositionRoles(style, Session.RequestedRoleSwap);
                _motion.StartPosition(
                    style,
                    _endingSlots[endingSlotIndex],
                    new(roles, fadeSeconds));
                Session.MotionLoaded(roles);
                if (nextEndingPhase == EncounterEndingPhase.Climax)
                {
                    ShowEncounterMouthLiquid(style);
                    var mode = style.Ending == EncounterEndingOption.InternalOrOutside ? EncounterClimaxMode.Internal : EncounterClimaxMode.None;
                    Session.EnterRenderedFinish(style, mode);
                    RefreshPreferenceHearts();
                }

                _elapsed = 0;
                motionLoaded = true;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                string message = $"Could not load encounter phase {endingSlotIndex + 1} for '{style.Stem}'. {error.Message}";
                GD.PushWarning(message);
            }
        }

        if (nextEndingPhase == EncounterEndingPhase.Climax && !motionLoaded)
        {
            SkipUnavailableFinish();

            return;
        }

        EncounterAudioPhaseChanged((int)nextEndingPhase);
        if (nextEndingPhase == EncounterEndingPhase.Recovery)
        {
            _speed = StandardPlaybackSpeed;
            ResetLoopVariation();
        }

        // 4967D0 enables position changes at the motion boundary while speech can still play.
        if (nextEndingPhase != EncounterEndingPhase.Climax)
            ReleaseEndingControls();
    }

    private void SkipUnavailableFinish()
    {
        // DEVIATION: original enters the authored finish; now a missing finish reopens controls. Reason: the interrupted animation cannot produce a result.
        Session.SkipUnavailableFinish();
        StopEncounterLoopEffects();
        ReleaseEndingControls();
    }

    private void ShowEncounterMouthLiquid(EncounterStyle style)
    {
        string roles = style.ClimaxRoles;
        ShowForParticipant(Session.Initiator, initiator: true);
        ShowForParticipant(Session.Recipient, initiator: false);

        void ShowForParticipant(CampusEncounterSession.Participant participant, bool initiator)
        {
            if (participant.Gender != 1)
                return;

            bool primary = initiator == Session.PlaybackRoles.InitiatorPrimary;
            string mouthParts = style.Parts(primary);
            string partnerParts = style.Parts(!primary);
            // 4966D0 checks both contact parts and the partner's climax role.
            if (mouthParts.AsSpan().IndexOfAny('舐', '咥') >= 0 && partnerParts.Contains('チ') && (roles.Contains('両') || roles.Contains(primary ? '受' : '責')))
                _motion.ShowMouthLiquid(initiator);
        }
    }

    private bool TryOutsideFinish()
    {
        if (_style is not { } style || style.OutsideFinishVariant is not { } variant)
        {
            return false;
        }

        bool initiatorWasPrimary = Session.PlaybackRoles.InitiatorPrimary;
        try
        {
            int[] slots = OriginalEncounterCatalog.LoadMotionSlots("【ブッカケ】", Assets.Instance.ReadMember);
            if (variant > slots.Length / OutsideFinishSlotsPerVariant)
            {
                return false;
            }
            // 0x497130 and 0x497510 index the ordinary and alternate slots as pairs.
            int firstSlot = (variant - 1) * OutsideFinishSlotsPerVariant;
            var roles = Session.PlanOutsideFinishRoles();
            bool initiatorReceives = !roles.InitiatorPrimary;
            var receiver = initiatorReceives ? _actors.Initiator : _actors.Recipient;
            bool covered = receiver.Liquid.Covered;
            int slot = slots[firstSlot + (covered ? 1 : 0)];
            FormattableString cameraName = $"cam_bkk_{slot:00}.icf";
            string cameraMember = FormattableString.Invariant(cameraName);
            var camera = LoadCamera(cameraMember);
            var placement = EncounterProps.FinishPlacement(slot);
            var emitter = PrepareLiquidEmitter(condom: false);
            var condomEmitter = Session.Condom && style.Category == (int)EncounterStyleCategory.VaginalClimax ? PrepareLiquidEmitter(condom: true) : null;
            _motion.StartOutsideFinish(slot, roles);
            Session.MotionLoaded(roles);
            (initiatorReceives ? _motion.Recipient : _motion.Initiator).Hide();
            _liquidMember = receiver;
            _liquidTarget = initiatorReceives ? _motion.Initiator : _motion.Recipient;
            _outsideFinishCovered = covered;
            _outsideFinishAlternateSlot = slots[firstSlot + 1];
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
            if (style.HidesPropDuringOutsideFinish)
            {
                SetProp(null);
            }
            BeginOutsideFinishEffect(style, initiatorWasPrimary, emitter, condomEmitter);
            _speed = StandardPlaybackSpeed;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load the original ending for '{style.Stem}'. {error.Message}";
            GD.PushWarning(message);

            return false;
        }
        _elapsed = 0;

        return true;
    }

    private void ReleaseEndingControls()
    {
        _setEncounterTerminalChoice?.Invoke(null);
        Session.ReleaseEndingControls();
        RefreshPlayerEndButton();
        SetEncounterControlPhase(looping: true);
    }
}
