using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly ModelRuleGizmo _gizmo = new();
    private PoserItem? _beforeDrag;
    private PoserItem? _dragStart;
    private bool _draggingPropBranch;
    private Vector3 _jointDragDelta;
    private Vector3 _jointDragStart;
    private bool _jointDragging;
    private ModelRuleTool _tool;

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

    private bool BeginDrag(Vector2 point)
    {
        if (ShowFocusTools && !_watchCamera && _performance is not null && _playback.Performers.TryGetValue(_focusSelection, out Performer? performer) && performer.Eligible && performer.FocusOffset is { } offset)
        {
            if (!_gizmo.BeginDrag(point))
                return false;

            _focusDrag = new FocusDrag(_performance, offset, FocusOffsetBasis(performer, _motionCamera.FindSoloFocusPerformer()).Inverse());

            return true;
        }

        if (_selected is null || !_gizmo.BeginDrag(point))
            return false;

        _beforeDrag = _selected.Item;
        _dragStart = _selected.VisibleTransform();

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
            selectedFocus = PoserMotionCamera.ResolveFocus(performer, FocusOffsetBasis(performer, _motionCamera.FindSoloFocusPerformer()));

        if (selectedFocus is { } focus)
        {
            _gizmo.Present(_editor, new Transform3D(Basis.Identity, focus.Current), ModelRuleTool.Move);

            return;
        }

        if (actor?.BoneTransform(actor.SelectedJoint) is { } anchor)
        {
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
            basis = parentBasis * Basis.FromEuler(_selected.VisibleTransform().Rotation * (Mathf.Pi / 180));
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

        if (_scene.PropsActive && !_draggingPropBranch)
        {
            _scene.SuspendPropBranch(_selected);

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
                _scene.RebuildPropBranch(_selected);
        }

        if (_selected is not null && _selected.Item != initial)
        {
            Record(new SceneEdit(_selected.Index, initial, _selected.Item));
            RefreshInspector();
        }
    }
}