using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Rendering;
using AAReborn.Rendering.Poser;
using Godot;
using Godot.Collections;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const float LookSpeed = 0.003f;
    private const float PitchLimit = Mathf.Pi * 0.495f;
    private const float SpeedStep = 1.4f;
    private const int TapSlop = 8;
    private const float HierarchyHoldSeconds = 0.5f;
    private readonly CameraTouchGestures _touchView = new();
    private PoserItem? _beforeDrag;
    private PoserItem? _dragStart;
    private float _flightSpeed = 18;
    private int _gestureStep = -1;
    private int _heldFinger = -1;
    private Vector2 _holdPosition;
    private double _holdTime;
    private Vector3 _jointDragDelta;
    private Vector3 _jointDragStart;
    private bool _jointDragging;
    private int? _jointTouch;
    private Vector2 _mouseOrigin;
    private Input.MouseModeEnum? _previousMouse;
    private bool _tap;
    private Vector2 _tapOrigin;

    public override void _Process(double delta)
    {
        AdvancePerformance(delta);

        if (_cleanControls.Visible)
            FadeCleanControls(delta);

        bool twinkling = _environment.Sky == PoserSkyKind.Night && _environment.StarTwinkle > 0;

        if (twinkling)
        {
            _starPhase += delta;
            RenderingServer.GlobalShaderParameterSet(PoserStarPhase, (float)_starPhase);
        }

        if ((_playing || twinkling) && _previewImage is not null)
        {
            _previewElapsed += delta;

            if (_previewElapsed >= AnimatedPreviewInterval)
            {
                _previewElapsed = 0;
                _previewPending = true;
            }
        }

        if (_heldFinger >= 0)
        {
            _holdTime += delta;

            if (_holdTime >= HierarchyHoldSeconds)
                OpenHierarchyMenu(_holdPosition);
        }

        if (_previousMouse.HasValue)
        {
            var direction = new Vector3(Axis(Key.D, Key.A), Axis(Key.E, Key.Q), Axis(Key.S, Key.W));

            if (!direction.IsZeroApprox())
            {
                Vector3 movement = _editor.Basis.X * direction.X + Vector3.Up * direction.Y + _editor.Basis.Z * direction.Z;
                _editor.Position += movement.Normalized() * (_flightSpeed * (float)delta);
                PresentGizmo();
            }
        }

        UpdateGaze();

        if (_statusTime > 0)
        {
            _statusTime -= delta;

            if (_statusTime <= 0)
                _status.Hide();
        }
    }

    private static int Axis(Key positive, Key negative) => (Input.IsPhysicalKeyPressed(positive) ? 1 : 0) - (Input.IsPhysicalKeyPressed(negative) ? 1 : 0);

    private bool CancelFaceDrag(InputEvent input)
    {
        if (_cancelFaceDrag is null || !(input.IsCanceled() || input.IsActionPressed("ui_cancel") || input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }))
            return false;

        _cancelFaceDrag();

        return true;
    }

    public override void _Input(InputEvent input)
    {
        if (CancelFaceDrag(input))
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        _inspector.ReleasePointerFocus(this, input);

        if (!_editorUi.Visible)
        {
            CleanViewInput(input);

            return;
        }

        if (_lightPopover is not null)
        {
            if (input.IsActionPressed("ui_cancel"))
            {
                CloseLightPicker();
                GetViewport().SetInputAsHandled();
            }

            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } pointer)
                _gestureStep = pointer.Pressed ? _step : -1;

            return;
        }

        if (_menuLayer.Visible)
        {
            if (input.IsActionPressed("ui_cancel"))
            {
                CloseHierarchyMenu();
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (input is InputEventKey { Keycode: Key.Print or Key.F11, Pressed: true, Echo: false, CtrlPressed: false, AltPressed: false, MetaPressed: false })
        {
            if (_characterSheet is null && _discardSheet is null && _cubemapSheet is null)
            {
                if (Inspected?.Item.Kind == PoserItemKind.Camera)
                    TakePhoto();
                else
                    Notice("Select a scene camera to take a photo.");
            }

            GetViewport().SetInputAsHandled();

            return;
        }

        if ((_discardSheet ?? _characterSheet ?? _cubemapSheet) is { } sheet)
        {
            if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false } or InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
            {
                sheet.Close();
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } left)
            _gestureStep = left.Pressed ? _step : -1;

        if (_previousMouse.HasValue)
        {
            switch (input)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false }:
                case InputEventKey { Keycode: Key.Escape, Pressed: true }:
                    EndInteraction();

                    break;
                case InputEventMouseMotion motion:
                    Vector3 rotation = _editor.Rotation;
                    rotation.Y -= motion.ScreenRelative.X * LookSpeed;
                    rotation.X = Mathf.Clamp(rotation.X - motion.ScreenRelative.Y * LookSpeed, -PitchLimit, PitchLimit);
                    _editor.Rotation = rotation;
                    PresentGizmo();

                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                    _flightSpeed = Mathf.Min(_flightSpeed * SpeedStep, 1000);

                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                    _flightSpeed = Mathf.Max(_flightSpeed / SpeedStep, 0.15f);

                    break;
            }

            GetViewport().SetInputAsHandled();

            return;
        }

        if (_dragStart is not null || _focusDrag is not null)
        {
            if (input is InputEventMouseMotion move)
            {
                DragTo(_view.GetGlobalTransform().AffineInverse() * move.Position);
            }
            else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } release)
            {
                FinishDrag();

                if (GetViewport().GuiGetHoveredControl() == _view)
                    HoverStage(_view.MakeCanvasPositionLocal(release.Position));
            }
            else
            {
                return;
            }

            GetViewport().SetInputAsHandled();

            return;
        }

        if (input is not InputEventKey { Pressed: true, Echo: false } key || GetViewport().GuiGetFocusOwner() is LineEdit)
            return;

        switch (key.Keycode)
        {
            case Key.Space when key.GetKeycodeWithModifiers() == Key.Space && GetViewport().GuiGetFocusOwner() is not BaseButton:
                TogglePerformance();

                break;
            case Key.Z when key.CtrlPressed && key.ShiftPressed:
            case Key.Y when key.CtrlPressed:
                Redo();

                break;
            case Key.Z when key.CtrlPressed:
                Undo();

                break;
            case Key.Delete when _selected is not null:
                RemoveSelected();

                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    private void StageInput(InputEvent input)
    {
        if (!_editorUi.Visible)
        {
            if (input is InputEventScreenTouch { Pressed: true } or InputEventMouseButton { Pressed: true })
                RevealCleanControls();

            _view.AcceptEvent();

            return;
        }

        if (_watchCamera)
            return;

        if (input is InputEventMouse mouse && mouse.Device != InputEvent.DeviceIdEmulation)
            HoverStage(mouse.ButtonMask == 0 && !_previousMouse.HasValue ? mouse.Position : null);
        else if (input is InputEventScreenTouch { Pressed: true })
            ClearStageHover();

        if ((!_previousMouse.HasValue && _dragStart is null && _focusDrag is null && PickJoint(input)) || HandleStageTouch(input))
        {
            _view.AcceptEvent();

            return;
        }

        if (input is not InputEventMouseButton { Pressed: true } button)
            return;

        switch (button.ButtonIndex)
        {
            case MouseButton.Right:
                GetViewport().GuiReleaseFocus();
                _mouseOrigin = GetViewport().GetMousePosition();
                _previousMouse = Input.MouseMode;
                Input.MouseMode = Input.MouseModeEnum.Captured;

                break;
            case MouseButton.Left:
                GetViewport().GuiReleaseFocus();

                if (!BeginDrag(button.Position))
                    Select(PickAt(button.Position));

                break;
            default:
                return;
        }

        _view.AcceptEvent();
    }

    private void TrackHierarchyTouch(InputEvent input)
    {
        switch (input)
        {
            case InputEventScreenTouch { Pressed: true } touch when _heldFinger < 0 && _tree.GetButtonIdAtPosition(touch.Position) < 0:
                _heldFinger = touch.Index;
                _holdPosition = touch.Position;
                _holdTime = 0;

                break;
            case InputEventScreenTouch:
            case InputEventScreenDrag drag when drag.Position.DistanceSquaredTo(_holdPosition) > TapSlop * TapSlop:
                _heldFinger = -1;

                break;
        }
    }

    private bool HandleStageTouch(InputEvent input)
    {
        if (input is InputEventMouseButton mouse && mouse.Device == InputEvent.DeviceIdEmulation)
            return true;

        if (input is InputEventScreenTouch touch)
        {
            if (touch.Pressed && !touch.Canceled)
            {
                _tap = !_touchView.Active;
                _tapOrigin = touch.Position;

                if (!_tap || !BeginDrag(touch.Position))
                    FinishDrag();
            }
            else
            {
                if (_dragStart is not null || _focusDrag is not null)
                    FinishDrag();
                else if (_tap && !touch.Canceled)
                    Select(PickAt(touch.Position));

                _tap = false;
            }

            _touchView.Touch(touch.Index, touch.Position, touch.Pressed && !touch.Canceled);

            return true;
        }

        if (input is not InputEventScreenDrag drag || _touchView.Drag(drag.Index, drag.Position) is not { } gesture)
            return false;

        if (_tap && drag.Position.DistanceSquaredTo(_tapOrigin) <= TapSlop * TapSlop)
            return true;

        _tap = false;

        if (_dragStart is not null || _focusDrag is not null)
        {
            DragTo(drag.Position);
        }
        else
        {
            Vector3 rotation = _editor.Rotation;
            rotation.X = Mathf.Clamp(rotation.X - gesture.Orbit.Y * LookSpeed, -PitchLimit, PitchLimit);
            rotation.Y -= gesture.Orbit.X * LookSpeed;
            _editor.Rotation = rotation;
            Vector2 pan = gesture.Pan / Mathf.Max(1, _view.Size.Y);
            _editor.Position += _editor.Basis * new Vector3(-pan.X, pan.Y, -Mathf.Log(gesture.Scale)) * _flightSpeed;
            PresentGizmo();
        }

        return true;
    }

    private void DrawJointMarkers()
    {
        if (PosingActor is { } actor)
        {
            _markerMap.Update(_markers, actor.Rig, _editor, actor.SelectedJoint);
            _markerMap.Draw(_markers);
            _gizmo.Hover(_markerMap.GizmoPointer);
        }
    }

    private void ClearStageHover()
    {
        HoverStage(null);
    }

    private void HoverStage(Vector2? point)
    {
        _markerMap.Hover(_markers.Visible ? point : null, _markers);

        if (_markers.Visible)
            point = _markerMap.GizmoPointer;

        _gizmo.Hover(point);
    }

    private bool PickJoint(InputEvent input)
    {
        if (input is InputEventScreenTouch release && !release.Pressed && _jointTouch == release.Index)
        {
            _jointTouch = null;

            return true;
        }

        if (input is InputEventScreenDrag drag && _jointTouch == drag.Index)
            return true;

        if (PosingActor is not { } actor)
            return false;

        Vector2 point;
        bool inverse;

        if (input is InputEventScreenTouch { Pressed: true, Canceled: false } touch && !_touchView.Active)
        {
            point = touch.Position;
            inverse = touch.DoubleTap;
        }
        else if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click && click.Device != InputEvent.DeviceIdEmulation)
        {
            point = click.Position;
            inverse = click.ButtonIndex == MouseButton.Right;
        }
        else
        {
            return false;
        }

        if (_markerMap.Pick(point, actor.Rig, new PhotoJointMarkers.View(_editor, _markers.Size), actor.SelectedJoint) is not { } bone)
            return false;

        if (input is InputEventScreenTouch finger)
            _jointTouch = finger.Index;

        _jointControls!.Pick(bone, inverse ? PoseTool.Ik : actor.JointTool);

        return true;
    }

    private bool BeginDrag(Vector2 point)
    {
        if (ShowFocusTools && !_watchCamera && _performance is not null && _playback.Performers.TryGetValue(_focusSelection, out Performer? performer) && performer.Eligible && performer.FocusOffset is { } offset)
        {
            if (!_gizmo.BeginDrag(point))
                return false;

            _focusDrag = new FocusDrag(_performance, offset, FocusOffsetBasis(performer, FindSoloFocusPerformer()).Inverse());

            return true;
        }

        if (_selected is null || !_gizmo.BeginDrag(point))
            return false;

        _beforeDrag = _selected.Item;
        _dragStart = VisibleTransform(_selected);

        if (PosingActor is { } actor)
        {
            _jointDragging = true;
            _jointDragDelta = Vector3.Zero;

            if (actor.JointTool == PoseTool.Ik)
                _limbIk.Begin(actor.Rig, actor.Adjustments, actor.SelectedJoint, _mirrorBone);
            else
                _jointDragStart = JointVector(actor);
        }

        return true;
    }

    private void PresentGizmo(CameraFocus? selectedFocus = null)
    {
        PoserCharacter? actor = PosingActor;
        _markers.Visible = actor is not null;

        if (selectedFocus is null && !_watchCamera && ShowFocusTools && _playback.Performers.TryGetValue(_focusSelection, out Performer? performer))
            selectedFocus = ResolveFocus(performer, FocusOffsetBasis(performer, FindSoloFocusPerformer()));

        if (selectedFocus is { } focus)
        {
            _gizmo.Present(_editor, new Transform3D(Basis.Identity, focus.Current), ModelRuleTool.Move);

            return;
        }

        if (actor is not null && actor.Rig.FindBone(actor.SelectedJoint) is >= 0 and var bone)
        {
            Transform3D anchor = actor.Rig.GlobalTransform * actor.Rig.GetBoneGlobalPose(bone);
            bool reflected = actor.JointTool == PoseTool.Rotate && anchor.Basis.Determinant() < 0;
            ModelRuleTool tool;

            switch (actor.JointTool)
            {
                case PoseTool.Ik:
                    anchor.Basis = Basis.Identity;
                    tool = ModelRuleTool.Move;

                    break;
                case PoseTool.Move:
                    // Offsets are post-multiplied. Translation follows the unadjusted bone axes.
                    anchor.Basis *= JointAdjustment(actor).Basis.Inverse();
                    tool = ModelRuleTool.Move;

                    break;
                case PoseTool.Rotate:
                    Basis rotation = JointAdjustment(actor).Basis.Orthonormalized();
                    anchor.Basis = ModelRuleGizmo.RotationAxes(anchor.Basis.Orthonormalized() * rotation.Inverse(), rotation.GetEuler());
                    tool = ModelRuleTool.Rotate;

                    break;
                case PoseTool.Scale:
                    tool = ModelRuleTool.Scale;

                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }

            _gizmo.Present(_editor, anchor, tool, reflected);
            _markers.QueueRedraw();

            return;
        }

        if (_selected is null || !_selected.Pivot.IsVisibleInTree())
        {
            _gizmo.Hide();

            return;
        }

        Transform3D pivot = _selected.Pivot.GlobalTransform;
        Basis basis = Basis.Identity;

        if (_tool != ModelRuleTool.Move)
        {
            Basis parentBasis = _selected.Pivot.GetParentNode3D()?.GlobalBasis ?? Basis.Identity;
            basis = parentBasis * Basis.FromEuler(VisibleTransform(_selected).Rotation * (Mathf.Pi / 180));
        }

        _gizmo.Present(_editor, new Transform3D(basis, pivot.Origin), _tool);
    }

    private void DragTo(Vector2 pixel)
    {
        if (_focusDrag is { } focus)
        {
            Vector3 worldDelta = _gizmo.Drag(pixel);

            if (worldDelta.IsFinite())
                SetCameraFocus(_focusSelection, focus.Offset + focus.InverseBasis * worldDelta, false);

            return;
        }

        if (_dragStart is not { } initial || _selected is null)
            return;

        Vector3 delta = _gizmo.Drag(pixel);

        if (_jointDragging && PosingActor is { } actor)
        {
            if (!delta.IsFinite() || delta == _jointDragDelta)
                return;

            _jointDragDelta = delta;

            if (actor.JointTool == PoseTool.Ik)
                _limbIk.Move(delta, actor.Adjustments);
            else
                ChangeJointVector(actor, _jointDragStart + delta);

            actor.PreviewJoints();
            _jointControls?.Refresh();
            PresentGizmo();

            return;
        }

        PoserItem next = _tool switch
        {
            ModelRuleTool.Move => initial with
            {
                Position = initial.Position + (_selected.Pivot.GetParentNode3D()?.GlobalBasis.Inverse() * delta ?? delta)
            },
            ModelRuleTool.Rotate => initial with
            {
                Rotation = (Basis.FromEuler(initial.Rotation * (Mathf.Pi / 180)) * Basis.FromEuler(delta)).GetEuler() * (180 / Mathf.Pi)
            },
            ModelRuleTool.Scale => initial with
            {
                Scale = LimitScale(initial.Scale + delta, initial.Scale)
            },
            _ => throw new ArgumentOutOfRangeException()
        };

        if (next == _selected.Item)
            return;

        if (_propsActive && !_draggingPropBranch)
        {
            RemoveProp(_selected);

            foreach (TreeItem row in DescendantRows(_selected.Row))
                RemoveProp(_byId[RowId(row)]);

            _draggingPropBranch = true;
        }

        _selected.Item = next;
        ApplyTransform(_selected);

        if (next.Kind == PoserItemKind.Camera)
            _previewPending = true;

        PresentGizmo();
    }

    private static Vector3 LimitScale(Vector3 scale, Vector3 original)
    {
        const float smallest = 0.001f;

        for (var axis = 0; axis < 3; axis++)
        {
            if (Mathf.Abs(scale[axis]) < smallest)
                scale[axis] = Mathf.Sign(original[axis]) * smallest;
        }

        return scale;
    }

    private void FinishDrag()
    {
        _cancelFaceDrag?.Invoke();

        if (_focusDrag is { } focus)
        {
            _focusDrag = null;
            _gizmo.EndDrag();

            if (_performance != focus.Before)
                Record(new PerformanceEdit(focus.Before, _performance));

            RefreshInspector();

            return;
        }

        if (_beforeDrag is not { } initial)
            return;

        _gizmo.EndDrag();
        _dragStart = null;
        _beforeDrag = null;

        if (_jointDragging)
        {
            _jointDragging = false;

            if (_selected?.Visual is PoserCharacter actor && !_jointDragDelta.IsZeroApprox())
                SaveJointChanges(actor);

            return;
        }

        if (_draggingPropBranch)
        {
            _draggingPropBranch = false;

            if (_selected is not null)
                RebuildPropBranch(_selected);
        }

        if (_selected is not null && _selected.Item != initial)
        {
            Record(new SceneEdit(_selected.Row.GetIndex(), initial, _selected.Item));
            RefreshInspector();
        }
    }

    private void EndInteraction()
    {
        ClearStageHover();
        _heldFinger = -1;
        _jointTouch = null;
        _touchView.Reset();
        _tap = false;
        _gestureStep = -1;
        FinishDrag();

        if (_previousMouse is not { } previous)
            return;

        Input.MouseMode = previous;
        _previousMouse = null;

        if (IsInsideTree())
            GetViewport().WarpMouse(_mouseOrigin);
    }

    private SceneEntry? PickAt(Vector2 pixel)
    {
        const int markerHitRadius = 18;
        Vector3 start = _editor.ProjectPosition(pixel, _editor.Near);
        Vector3 end = _editor.ProjectPosition(pixel, _editor.Far);
        float nearest = float.PositiveInfinity;
        SceneEntry? marker = null;

        foreach (SceneEntry entry in _byId.Values)
        {
            if (entry.Item.Kind is not (PoserItemKind.Camera or PoserItemKind.Light) || entry.Visual is null || !entry.Pivot.IsVisibleInTree())
                continue;

            Vector3 position = entry.Pivot.GlobalPosition;
            float distance = start.DistanceSquaredTo(position);

            if (distance < nearest && !_editor.IsPositionBehind(position) && _editor.UnprojectPosition(position).DistanceSquaredTo(pixel) <= markerHitRadius * markerHitRadius)
            {
                nearest = distance;
                marker = entry;
            }
        }

        MeshInstance3D? nearestMesh = null;

        // Renderer bounds follow the registered skin, including limbs that have moved outside the rest mesh.
        long[] instances = RenderingServer.InstancesCullRay(start, end, _stage.World3D.Scenario);
        const int stackLimit = 32;
        Span<CharacterSkeleton.PickCandidate> candidates = instances.Length <= stackLimit ? stackalloc CharacterSkeleton.PickCandidate[instances.Length] : new CharacterSkeleton.PickCandidate[instances.Length];
        var count = 0;
        int nearestOrder = -1;

        for (var order = 0; order < instances.Length; order++)
        {
            var id = (ulong)instances[order];

            if (InstanceFromId(id) is not MeshInstance3D { Mesh: { } mesh } visual || (visual.Layers & CameraCullMask) == 0 || visual.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly || !visual.IsVisibleInTree())
                continue;

            Transform3D transform = visual.GlobalTransform;

            if (transform.Basis.Determinant() == 0)
                continue;

            Transform3D inverse = transform.AffineInverse();

            if (visual.Skin is not null && visual.GetNodeOrNull<CharacterSkeleton>(visual.Skeleton) is { } rig)
            {
                candidates[count++] = new CharacterSkeleton.PickCandidate(rig.Handle, id, transform, inverse * start, inverse * end, order);

                continue;
            }

            using ArrayMesh? posed = visual.GetSkinReference() is null ? null : visual.BakeMeshFromCurrentSkeletonPose();
            TriangleMesh? triangles = (posed is not null && posed.GetSurfaceCount() != 0 ? posed : mesh).GenerateTriangleMesh();

            if (triangles is null)
                continue;

            using Dictionary intersection = triangles.IntersectSegment(inverse * start, inverse * end);

            if (!intersection.TryGetValue("position", out Variant point))
                continue;

            float distance = start.DistanceSquaredTo(transform * point.AsVector3());

            if (distance < nearest)
            {
                nearest = distance;
                nearestOrder = order;
                nearestMesh = visual;
            }
        }

        if (count != 0)
        {
            candidates = candidates[..count];
            CharacterSkeleton.Intersect(candidates);

            foreach (ref readonly CharacterSkeleton.PickCandidate candidate in candidates)
            {
                if (candidate.Hit == 0)
                    continue;

                float distance = start.DistanceSquaredTo(candidate.World * candidate.Point);

                // Equal distances preserve marker priority and the renderer's original order.
                if (distance < nearest || (distance == nearest && candidate.Order < nearestOrder))
                {
                    nearest = distance;
                    nearestOrder = candidate.Order;
                    nearestMesh = InstanceFromId(candidate.Mesh) as MeshInstance3D;
                }
            }
        }

        for (Node? ancestor = nearestMesh; ancestor is not null; ancestor = ancestor.GetParent())
        {
            if (_visualOwners.TryGetValue(ancestor, out SceneEntry? owner))
                return owner;
        }

        return marker;
    }
}