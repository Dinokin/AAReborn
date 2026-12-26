using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering;
using AAReborn.Settings;
using Godot;
using MotionPhase = AAReborn.Characters.Rendering.Shared.NativePlayback.EncounterPhase;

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
    private const float CameraRotationScale = 0.01f;
    private const float CameraDragScale = 0.1f;
    private const float MinimumCameraDolly = 1.5f;
    private const float MaximumCameraDolly = 200f;
    private readonly CameraTouchGestures _cameraTouch = new();
    private int? _aimFinger;
    private Vector2 _aimOffset;

    private NativePlayback.EncounterClock _clock = new()
    {
        Speed = StandardPlaybackSpeed
    };

    private int[] _endingSlots = [];
    private bool _paused;
    private Vector2? _touchAim;
    private TouchMode _touchMode;
    private Vector2 _touchOrigin;
    private bool CanAdjustPlayback => !UsesEncounterAi && IsSpeedAdjustable;
    private bool IsSpeedAdjustable => !Session.Finishing && _style is { Category: < (int)EncounterStyleCategory.CaressClimax };

    public override void _Input(InputEvent inputEvent)
    {
        if (IsInterruptionActive)
            return;

        if (Session.Ending || !IsVisibleInTree())
            return;

        if (inputEvent is InputEventMouseButton { ButtonIndex: MouseButton.Left } click && HandleFocusClick(click))
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (inputEvent is InputEventMouseMotion motion)
            EmitPreferenceHearts(motion);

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

        if (HandlePlaybackMouse(inputEvent))
            GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledKeyInput(InputEvent inputEvent)
    {
        if (IsInterruptionActive)
            return;

        if (Session.Ending || inputEvent is not InputEventKey { Pressed: true } keyEvent || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return;

        if (keyEvent.Echo)
            return;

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
            ResetEncounterTouch();

            return;
        }

        if (Session.Ending)
        {
            ResetEncounterTouch();

            return;
        }

        if (_touchAim is { } aim && HandleAimTouch(inputEvent, aim))
        {
            AcceptEvent();

            return;
        }

        if (HandleCameraTouch(inputEvent))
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
            AcceptEvent();
    }

    private bool HandleAimTouch(InputEvent input, Vector2 aim)
    {
        const float grabRadius = 56;

        switch (input)
        {
            case InputEventMouseButton button when button.Device == InputEvent.DeviceIdEmulation:
                return true;
            case InputEventScreenTouch { Pressed: true, Canceled: false } touch when !_aimFinger.HasValue:
                Vector2 offset = aim * Size - touch.Position;

                if (offset.LengthSquared() > grabRadius * grabRadius)
                    return false;

                _aimFinger = touch.Index;
                _aimOffset = offset;

                return true;
            case InputEventScreenDrag drag when drag.Index == _aimFinger:
                Vector2 size = Size;
                Vector2 position = (drag.Position + _aimOffset).Clamp(Vector2.Zero, size);
                _touchAim = position / size;
                _aimIndicator!.Position = position;

                return true;
            case InputEventScreenTouch released when released.Index == _aimFinger:
                _aimFinger = null;

                return true;
            default:
                return false;
        }
    }

    private void ResetEncounterTouch()
    {
        _aimFinger = null;
        _touchMode = TouchMode.Camera;
        _cameraTouch.Reset();
    }

    private bool HandleSpeedDrag(Vector2 position)
    {
        const float threshold = 8;
        const float stepFraction = .06f;
        Vector2 delta = position - _touchOrigin;

        if (_touchMode == TouchMode.Pending)
        {
            if (delta.LengthSquared() < threshold * threshold)
                return true;

            _touchMode = Math.Abs(delta.Y) > Math.Abs(delta.X) ? TouchMode.Speed : TouchMode.Camera;
        }

        if (_touchMode != TouchMode.Speed)
            return false;

        int step = Mathf.RoundToInt(Size.Y * stepFraction);
        var ticks = (int)(delta.Y / step);

        if (ticks != 0)
        {
            _touchOrigin.Y += ticks * step;

            if (CanAdjustPlayback && !Session.InterruptionPending)
                ChangeSpeed(-ticks * PlaybackSpeedStep);
        }

        return true;
    }

    private bool HandleCameraTouch(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && motion.Device == InputEvent.DeviceIdEmulation)
            return true;

        if (input is InputEventScreenTouch touch)
        {
            const float speedStrip = .15f;
            _touchMode = TouchMode.Camera;

            if (touch.Pressed && !touch.Canceled && !_cameraTouch.Active && CanAdjustPlayback && !Session.InterruptionPending && touch.Position.X < Size.X * speedStrip)
            {
                _touchMode = TouchMode.Pending;
                _touchOrigin = touch.Position;
            }
        }

        if (_cameraTouch.Handle(input) is not { } gesture)
            return false;

        if (_touchMode != TouchMode.Camera && input is InputEventScreenDrag drag && HandleSpeedDrag(drag.Position))
        {
            AcceptEvent();

            return true;
        }

        _cameraMarkerActive = _cameraTouch.Active && _touchMode == TouchMode.Camera;

        if (gesture.Orbit != Vector2.Zero)
        {
            Vector2 rotation = gesture.Rotation;

            ApplyCamera(_cameraPose with
            {
                Angles = _cameraPose.Angles - new Vector3(rotation.Y, rotation.X, 0)
            });
        }
        else if (gesture.Pan != Vector2.Zero || gesture.Scale != 1f)
        {
            Vector3 offset = gesture.PanOffset(_camera, _cameraPose.Dolly, Size.Y);
            float dolly = Mathf.Clamp(_cameraPose.Dolly / Mathf.Sqrt(gesture.Scale), MinimumCameraDolly, MaximumCameraDolly);

            ApplyCamera(_cameraPose with
            {
                Target = _cameraPose.Target + offset,
                Dolly = dolly
            });
        }

        RefreshCameraMarker();
        AcceptEvent();

        return true;
    }

    private bool HandlePlaybackMouse(InputEvent inputEvent)
    {
        if (Session.Ending || !CanAdjustPlayback || inputEvent is not InputEventMouseButton { Pressed: true } mouse)
            return false;

        // The wheel is otherwise global, including over controls and at scroll limits.
        if (_positionScroll is not null && mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && _positionScroll.GetGlobalRect().HasPoint(mouse.Position))
            return false;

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

    private bool MoveCamera(InputEventMouseMotion motion)
    {
        // The encounter's CCameraEditCard uses 0x5B3500 and 0x5B3A00 for the drag modes.
        Vector2 delta = motion.Relative;
        MouseButtonMask buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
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
        Vector3 change = new Vector3(pitch, yaw, 0) * CameraRotationScale;

        GameCameraPose pose = _cameraPose with
        {
            Angles = _cameraPose.Angles + change
        };

        ApplyCamera(pose);
    }

    private void MoveCameraTarget(Vector2 delta)
    {
        float requestedDolly = _cameraPose.Dolly + delta.X * CameraDragScale;

        GameCameraPose pose = _cameraPose with
        {
            Dolly = Mathf.Clamp(requestedDolly, MinimumCameraDolly, MaximumCameraDolly),
            Target = _cameraPose.Target + Vector3.Up * (-delta.Y * CameraDragScale)
        };

        ApplyCamera(pose);
    }

    private void PanCamera(Vector2 delta)
    {
        Vector3 pan = _camera.Transform.Basis * new Vector3(delta.X, 0, delta.Y) * CameraDragScale;

        GameCameraPose pose = _cameraPose with
        {
            Target = _cameraPose.Target + pan
        };

        ApplyCamera(pose);
    }

    private void ChangeSpeed(float difference)
    {
        _clock.ChangeSpeed(difference);
        _paused = false;
    }

    private MotionPhase CurrentMotionPhase()
    {
        if (OutsideFinishEffectActive || _style is null)
            return MotionPhase.Plain;

        if (_style.Category < (int)EncounterStyleCategory.CaressClimax)
            return MotionPhase.Loop;

        return Session.EndingPhase switch
        {
            EncounterEndingPhase.Initial or EncounterEndingPhase.Climax => MotionPhase.Plain,
            EncounterEndingPhase.Completion => MotionPhase.Completion,
            EncounterEndingPhase.Recovery => _motion.HasRecoveryVariations ? MotionPhase.Recovery : MotionPhase.Plain,
            _ => throw new InvalidOperationException("Unknown encounter ending phase.")
        };
    }

    private void AdvanceMotion(double delta)
    {
        MotionPhase phase = CurrentMotionPhase();
        Vector2 durations = phase == MotionPhase.Recovery ? new Vector2(_motion.RecoveryVariationDuration(false), _motion.RecoveryVariationDuration(true)) : default;
        _motion.Advance(ref _clock, delta, phase, durations);

        switch (phase)
        {
            case MotionPhase.Plain:
                _motion.Sample(_clock.Elapsed, false);

                break;
            case MotionPhase.Loop:
            case MotionPhase.Completion:
                _motion.SampleLoop(_clock.Elapsed, _clock.Direction.CurrentCoordinate, _clock.Amplitude.CurrentCoordinate);

                if (phase == MotionPhase.Loop)
                    EncounterAudioMotionBoundary();

                break;
            case MotionPhase.Recovery:
                _motion.SampleRecovery(_clock.Elapsed, _clock.Amplitude.CurrentCoordinate, _clock.Second, _clock.Weight);

                break;
            default:
                throw new InvalidOperationException("Unknown encounter motion phase.");
        }
    }

    private void BeginEndingSequence(int[] slots)
    {
        bool offerOutsideFinish = Session.BeginRenderedEnding(_style!, Session.PlaybackRoles.InitiatorPrimary);
        _endingSlots = slots;
        _paused = false;
        _clock.Speed = InitialEndingPlaybackSpeed;
        RefreshPlayerEndButton();
        Func<bool>? outsideFinishChoice = offerOutsideFinish ? TryOutsideFinish : null;
        _setEncounterTerminalChoice?.Invoke(outsideFinishChoice);
    }

    private void UpdateEndingSequence(double delta)
    {
        if (_style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } style || OutsideFinishEffectActive)
            return;

        EncounterEndingPhase phase = Session.EndingPhase;
        bool voicesFinished = phase == EncounterEndingPhase.Initial ? PreClimaxVoicesFinished(style, delta) : EncounterVoicesFinished();
        bool motionFinished = phase == EncounterEndingPhase.Climax && _motion.EndingMotionFinished;
        EncounterEndingAdvance? advance = Session.ObserveEndingPlayback(style, voicesFinished, motionFinished);

        if (advance is null)
            return;

        EncounterEndingPhase nextEndingPhase = advance.Current;

        if (nextEndingPhase == EncounterEndingPhase.Climax)
        {
            _clock.Speed = StandardPlaybackSpeed;
            _clock.ResetVariation();
            _clock.Ending.Remaining = 0;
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

        var motionLoaded = false;

        if (endingSlotIndex >= 0 && endingSlotIndex < _endingSlots.Length)
            try
            {
                float fadeSeconds = nextEndingPhase == EncounterEndingPhase.Climax ? ClimaxTransitionSeconds : 0;
                EncounterPlaybackRoles roles = Session.PlanPositionRoles(style, Session.RequestedRoleSwap);
                _motion.StartPosition(style, _endingSlots[endingSlotIndex], new EncounterMotion.PositionPlayback(roles, fadeSeconds));
                Session.MotionLoaded(roles);

                if (nextEndingPhase == EncounterEndingPhase.Climax)
                {
                    ShowEncounterMouthLiquid(style);
                    EncounterClimaxMode mode = style.Ending == EncounterEndingOption.InternalOrOutside ? EncounterClimaxMode.Internal : EncounterClimaxMode.None;
                    Session.EnterRenderedFinish(style, mode);
                    RefreshPreferenceHearts();
                }

                _clock.Elapsed = 0;
                motionLoaded = true;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                var message = $"Could not load encounter phase {endingSlotIndex + 1} for '{style.Stem}'. {error.Message}";
                Assets.Log?.Warn(message);
            }

        if (nextEndingPhase == EncounterEndingPhase.Climax && !motionLoaded)
        {
            SkipUnavailableFinish();

            return;
        }

        EncounterAudioPhaseChanged((int)nextEndingPhase);

        if (nextEndingPhase == EncounterEndingPhase.Recovery)
        {
            _clock.Speed = StandardPlaybackSpeed;
            _clock.ResetVariation();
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
        ShowForParticipant(Session.Initiator, true);
        ShowForParticipant(Session.Recipient, false);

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
            return false;

        bool initiatorWasPrimary = Session.PlaybackRoles.InitiatorPrimary;

        try
        {
            int[] slots = OriginalEncounterCatalog.LoadMotionSlots("【ブッカケ】", Assets.Instance.ReadMember);

            if (variant > slots.Length / OutsideFinishSlotsPerVariant)
                return false;

            // 0x497130 and 0x497510 index the ordinary and alternate slots as pairs.
            int firstSlot = (variant - 1) * OutsideFinishSlotsPerVariant;
            EncounterPlaybackRoles roles = Session.PlanOutsideFinishRoles();
            bool initiatorReceives = !roles.InitiatorPrimary;
            RosterMember receiver = initiatorReceives ? _actors.Initiator : _actors.Recipient;
            bool covered = receiver.Liquid.Covered;
            int slot = slots[firstSlot + (covered ? 1 : 0)];
            FormattableString cameraName = $"cam_bkk_{slot:00}.icf";
            string cameraMember = FormattableString.Invariant(cameraName);
            GameCameraPose? camera = LoadCamera(cameraMember);
            Transform3D? placement = EncounterProps.FinishPlacement(slot);
            LiquidEmitter emitter = PrepareLiquidEmitter(false);
            LiquidEmitter? condomEmitter = Session.Condom && style.Category == (int)EncounterStyleCategory.VaginalClimax ? PrepareLiquidEmitter(true) : null;
            _motion.StartOutsideFinish(slot, roles);
            Session.MotionLoaded(roles);
            (initiatorReceives ? _motion.Recipient : _motion.Initiator).Hide();
            _liquidMember = receiver;
            _liquidTarget = initiatorReceives ? _motion.Initiator : _motion.Recipient;
            _outsideFinishCovered = covered;
            _outsideFinishAlternateSlot = slots[firstSlot + 1];

            if (placement is { } position)
                _stage.Transform = position;

            if (camera is { } pose)
            {
                _resetCamera = pose;

                if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                    ApplyCamera(pose);
            }

            if (style.HidesPropDuringOutsideFinish)
                SetProp(null);

            BeginOutsideFinishEffect(style, initiatorWasPrimary, emitter, condomEmitter);
            _clock.Speed = StandardPlaybackSpeed;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            var message = $"Could not load the original ending for '{style.Stem}'. {error.Message}";
            Assets.Log?.Warn(message);

            return false;
        }

        _clock.Elapsed = 0;

        return true;
    }

    private void ReleaseEndingControls()
    {
        _setEncounterTerminalChoice?.Invoke(null);
        Session.ReleaseEndingControls();
        RefreshPlayerEndButton();
        SetEncounterControlPhase(true);
    }

    private enum TouchMode
    {
        Camera,
        Pending,
        Speed
    }
}