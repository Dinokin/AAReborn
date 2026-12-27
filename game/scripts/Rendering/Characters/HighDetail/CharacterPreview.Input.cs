using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private static readonly Vector2 CameraOrbitSensitivity = new(0.01f, 0.05f);
    private readonly CameraTouchGestures _cameraTouch = new();
    private Vector2 _cursorDragOrigin;
    private Input.MouseModeEnum? _mouseModeBeforeDrag;

    internal Rect2? CameraInputArea { get; init; }

    public override bool _HasPoint(Vector2 point) => (CameraInputArea ?? new Rect2(Vector2.Zero, Size)).HasPoint(point);

    internal bool HandlesCameraButton(InputEvent inputEvent) => _model is not null && IsVisibleInTree() && MakeInputLocal(inputEvent) is InputEventMouseButton mouse && _HasPoint(mouse.Position);

    public override void _Input(InputEvent inputEvent)
    {
        if (_mouseModeBeforeDrag.HasValue && inputEvent is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left or MouseButton.Right } release && (release.ButtonMask & CameraDragButtons) == 0)
            EndCursorCapture();

        if (EditorInput || _conversation || inputEvent is not InputEventKey keyEvent || !HandleViewShortcut(keyEvent))
            return;

        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent inputEvent)
    {
        if (_model is null && _secondParticipant?.ShowsActor != true)
            return;

        if (EditorInput)
        {
            bool handled = PickPhotoBone(inputEvent) || HandleRuleGizmo(inputEvent);

            if (inputEvent is InputEventMouse mouse && mouse.Device != InputEvent.DeviceIdEmulation)
            {
                if (mouse.ButtonMask == 0 && !_mouseModeBeforeDrag.HasValue && _HasPoint(mouse.Position))
                    HoverEditorHandles(mouse.Position);
                else
                    ClearEditorHover();
            }
            else if (inputEvent is InputEventScreenTouch { Pressed: true })
            {
                ClearEditorHover();
            }

            if (handled)
            {
                AcceptEvent();

                return;
            }
        }

        if (!_conversation && HandleCameraTouch(inputEvent))
            return;

        if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            int direction = wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            float wheelDistance = EditorInput ? _distance * Mathf.Pow(CreatorWheelDistanceFactor, direction * (wheel.Factor > 0f ? wheel.Factor : 1f)) : _distance - direction * CameraWheelStep;
            _distance = Mathf.Clamp(wheelDistance, MinimumCameraDistance, MaximumCameraDistance);
            UpdateCamera();
            AcceptEvent();

            return;
        }

        if (inputEvent is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            bool dragging = button.Pressed || (button.ButtonMask & CameraDragButtons) != 0;

            if (EditorInput && button.Device != InputEvent.DeviceIdEmulation)
            {
                if (button.Pressed && !_mouseModeBeforeDrag.HasValue)
                {
                    _cursorDragOrigin = button.Position;
                    _mouseModeBeforeDrag = Input.MouseMode;
                    GetWindow().FocusExited += EndCursorCapture;
                    Input.MouseMode = Input.MouseModeEnum.Captured;
                }
                else if (!dragging)
                {
                    EndCursorCapture();
                }
            }

            SetCameraMarkerVisible(dragging);

            return;
        }

        if (inputEvent is not InputEventMouseMotion motion)
            return;

        MouseButtonMask buttons = motion.ButtonMask & CameraDragButtons;
        SetCameraMarkerVisible(buttons != 0);

        switch (buttons)
        {
            case MouseButtonMask.Left:
                OrbitCamera(EditorInput ? motion.ScreenRelative * CreatorOrbitRadiansPerPixel : motion.Relative * CameraOrbitSensitivity);

                break;
            case MouseButtonMask.Right:
                TranslateCamera(MouseTranslation(motion));

                break;
            case MouseButtonMask.Left | MouseButtonMask.Right:
                TranslateFocus(MouseTranslation(motion));

                break;
            case 0:
                return;
            default:
                return;
        }

        UpdateCamera();
        AcceptEvent();
    }

    private Vector2 MouseTranslation(InputEventMouseMotion motion)
    {
        if (!EditorInput)
            return motion.Relative * CameraTranslationSensitivity;

        // Project the drag onto the depth of the orbit pivot using the Creator's off-center frustum.
        float spanAtPivot = _camera.Size * _distance / _camera.Near;

        return motion.ScreenRelative * (spanAtPivot / _viewport.Size.Y);
    }

    private void EndCursorCapture()
    {
        if (_mouseModeBeforeDrag is not { } previousMode)
            return;

        _mouseModeBeforeDrag = null;
        Window window = GetWindow();
        window.FocusExited -= EndCursorCapture;
        Input.MouseMode = previousMode;

        if (window.HasFocus())
            WarpMouse(_cursorDragOrigin);

        SetCameraMarkerVisible(false);
    }

    private bool HandleCameraTouch(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && motion.Device == InputEvent.DeviceIdEmulation)
            return true;

        if (_cameraTouch.Handle(input) is not { } gesture)
            return false;

        SetCameraMarkerVisible(_cameraTouch.Active);

        if (gesture.Orbit != Vector2.Zero)
            OrbitCamera(gesture.Rotation);

        if (gesture.Pan != Vector2.Zero)
        {
            Vector3 offset = gesture.PanOffset(_camera, _distance, Size.Y);
            Vector2 ground = new Vector2(_focus.X + offset.X, _focus.Z + offset.Z).LimitLength(EditorInput ? CreatorPanRadius : MaximumFocusRadius);
            float height = _focus.Y + offset.Y;
            _focus = new Vector3(ground.X, EditorInput ? Mathf.Clamp(height, CreatorMinimumFocusHeight, CreatorMaximumFocusHeight) : Mathf.Clamp(height, 0, MaximumFocusHeight), ground.Y);
        }

        if (gesture.Scale != 1f)
            _distance = Mathf.Clamp(_distance / Mathf.Sqrt(gesture.Scale), MinimumCameraDistance, MaximumCameraDistance);

        UpdateCamera();
        AcceptEvent();

        return true;
    }
}