using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private Vector3 _dragDelta;
    private bool _dragDeltaPending;
    private int? _dragTouch;
    private CreatorRuleTarget? _gizmoTarget;
    private ModelRuleTool _gizmoTool;
    private bool _hasPoseDelta;
    private CreatorRuleTarget? _mirrorDragTarget;
    private Vector3 _photoDragStart;
    private AauSrt _poseDelta;
    private bool _previewedJoint;
    private Func<CreatorRuleTarget?>? _renderMirroredPair;
    private ModelRuleGizmo? _ruleGizmo;
    private List<CreatorRuleTarget>? _wildcardOpposites;
    private List<CreatorRuleTarget>? _wildcardSources;
    internal bool IsRuleDragging => _ruleGizmo?.Dragging == true;

    private void ClearEditorHover()
    {
        HoverEditorHandles(null);
    }

    private void HoverEditorHandles(Vector2? point)
    {
        if (_photoMarkers is { Visible: true })
        {
            JointMarkers.Hover(point, _photoMarkers);
            point = JointMarkers.GizmoPointer;
        }

        HoverRuleGizmo(point);
    }

    private void HoverRuleGizmo(Vector2? point)
    {
        _ruleGizmo?.Hover(point * (Vector2)_viewport.Size / Size);
    }

    internal event Action? RuleDragStarted;
    internal event Action<Vector3>? RuleDragged;
    internal event Action? RuleDragEnded;

    internal bool ConfigureRuleGizmo(AauModelRule? rule, ModelRuleTool tool)
    {
        FinishRuleDrag();
        _gizmoTarget = rule is null || _model is null ? null : ResolveRuleTarget(rule);
        _gizmoTool = tool;

        if (_gizmoTarget is null)
        {
            if (_ruleGizmo is not null)
                _ruleGizmo.Hide();

            return false;
        }

        EnsureRuleGizmo();
        PresentRuleGizmo();

        return true;
    }

    private void EnsureRuleGizmo()
    {
        if (_ruleGizmo is not null)
            return;

        _ruleGizmo = new ModelRuleGizmo
        {
            Name = "ModelRuleGizmo"
        };

        _viewport.AddChild(_ruleGizmo);
    }

    internal void SetMirrorDragTarget(AauModelRule source, string counterpart, Func<CreatorRuleTarget?> renderPair)
    {
        AauModelRule opposite = source with
        {
            Frame = counterpart
        };

        if (source.Model.Length == 0 && source.Kind == AauModelRuleKind.Frame)
        {
            _wildcardSources = [];
            _wildcardOpposites = [];
            _gizmoTarget = ResolveRuleTarget(source, _wildcardSources);
            _mirrorDragTarget = ResolveRuleTarget(opposite, _wildcardOpposites);

            if (PrepareWildcardFrames(_wildcardSources) && PrepareWildcardFrames(_wildcardOpposites))
                return;

            _renderMirroredPair = renderPair;

            return;
        }

        _mirrorDragTarget = ResolveRuleTarget(opposite);

        if (_gizmoTarget?.PreviewDelta(default) != true || _mirrorDragTarget?.PreviewDelta(default) != true)
            _renderMirroredPair = renderPair;

        static bool PrepareWildcardFrames(List<CreatorRuleTarget> frames)
        {
            for (int index = frames.Count - 1; index >= 0; index--)
            {
                CreatorRuleTarget frame = frames[index];

                if (frame.PreviewDelta(default, true))
                    continue;

                // Several outfit catalogs can refer to the same joint on the shared body rig.
                var shared = false;

                foreach (CreatorRuleTarget other in frames)
                {
                    if (other.Anchor == frame.Anchor && other.Joint == frame.Joint && other.PreviewDelta(default, true))
                    {
                        shared = true;

                        break;
                    }
                }

                if (!shared)
                    return false;

                frames.RemoveAt(index);
            }

            return frames.Count != 0;
        }
    }

    internal void UpdateRuleGizmo()
    {
        if (_photoActive)
        {
            if (PhotoBone is not { } bone || PhotoSkeleton is not { } rig || rig.FindBone(bone) is not (>= 0 and var index))
            {
                _ruleGizmo?.Hide();

                return;
            }

            FlushRuleDrag();
            // Project after all rigs have published this frame's poses, as the draw callback did.
            CallDeferred(MethodName.UpdatePhotoMarkers);
            Basis current = PhotoJoints.GetValueOrDefault(bone, Transform3D.Identity).Basis.Orthonormalized();
            Transform3D anchor = rig.GlobalTransform * rig.GetBoneGlobalPose(index);
            anchor.Basis = _gizmoTool == ModelRuleTool.Move ? Basis.Identity : anchor.Basis.Orthonormalized() * current.Inverse();
            PresentTransformGizmo(anchor, current.GetEuler());

            return;
        }

        if (_gizmoTarget is null || _ruleGizmo is null)
            return;

        if (!_gizmoTarget.IsValid)
        {
            FinishRuleDrag();
            _gizmoTarget = null;
            _ruleGizmo.Hide();

            return;
        }

        if (_ruleGizmo.Dragging && _dragDeltaPending)
        {
            FlushRuleDrag();
            PreviewRuleDrag();
        }

        if (_gizmoTarget is not null)
            PresentRuleGizmo();
    }

    private void PresentRuleGizmo()
    {
        Transform3D pose = _gizmoTarget!.GetPose();
        bool reflected = pose.Basis.Determinant() < 0;
        Vector3 rotation = _renderMirroredPair is null ? _gizmoTarget.Rotation + _poseDelta.Rotation : _gizmoTarget.Rotation;

        if (_gizmoTool == ModelRuleTool.Move)
        {
            pose.Basis *= Basis.FromScale(_gizmoTarget.TranslationFactors);

            if (_hasPoseDelta && !_previewedJoint)
                pose.Origin += pose.Basis * _poseDelta.Translation;
        }

        PresentTransformGizmo(pose, rotation, reflected);
    }

    private void PresentTransformGizmo(Transform3D pose, Vector3 rotation, bool? reflected = null)
    {
        reflected ??= pose.Basis.Determinant() < 0;

        switch (_gizmoTool)
        {
            case ModelRuleTool.Move:
                break;
            case ModelRuleTool.Rotate:
                pose.Basis = ModelRuleGizmo.RotationAxes(pose.Basis, rotation);

                break;
            case ModelRuleTool.Scale:
                pose.Basis *= Basis.FromEuler(rotation);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(_gizmoTool));
        }

        _ruleGizmo!.Present(_camera, pose, _gizmoTool, reflected);
    }

    private bool HandleRuleGizmo(InputEvent input)
    {
        if (_ruleGizmo is null || _mouseModeBeforeDrag.HasValue)
            return false;

        if (input is InputEventScreenTouch touch)
        {
            if (_ruleGizmo.Dragging && _dragTouch != touch.Index)
                return true;

            if (_cameraTouch.Active)
                return false;

            if (!HandleRulePointer(touch.Position, touch.Pressed && !touch.Canceled))
                return false;

            _dragTouch = touch.Pressed && !touch.Canceled ? touch.Index : null;

            return true;
        }

        if (input is InputEventScreenDrag drag && _ruleGizmo.Dragging)
        {
            if (_dragTouch == drag.Index)
                SampleRuleDrag(drag.Position * _viewport.Size / Size);

            return true;
        }

        if (input is InputEventMouse && _dragTouch.HasValue)
            return true;

        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            return HandleRulePointer(button.Position, button.Pressed);

        if (!_ruleGizmo.Dragging)
            return false;

        if (input is InputEventMouseMotion motion)
            SampleRuleDrag(motion.Position * _viewport.Size / Size);

        return input is InputEventMouse;
    }

    private bool HandleRulePointer(Vector2 position, bool pressed)
    {
        Vector2 pixel = position * _viewport.Size / Size;

        if (pressed)
        {
            if ((_gizmoTarget is null && PhotoBone is null) || !_ruleGizmo!.BeginDrag(pixel))
                return false;

            _dragDelta = Vector3.Zero;
            _poseDelta = default;
            _hasPoseDelta = false;
            _previewedJoint = false;
            GetWindow().FocusExited += FinishRuleDrag;

            if (PhotoBone is { } bone)
            {
                if (_gizmoTool == ModelRuleTool.Move)
                    BeginPhotoIkDrag();
                else
                    _photoDragStart = PhotoJoints.GetValueOrDefault(bone, Transform3D.Identity).Basis.GetEuler();
            }
            else
            {
                RuleDragStarted?.Invoke();
            }
        }
        else
        {
            if (!_ruleGizmo!.Dragging)
                return false;

            SampleRuleDrag(pixel);
            FinishRuleDrag();
        }

        return true;
    }

    private void SampleRuleDrag(Vector2 pixel)
    {
        Vector3 delta = _ruleGizmo!.Drag(pixel);

        if (delta.IsFinite() && delta != _dragDelta)
        {
            _dragDelta = delta;
            _dragDeltaPending = true;
        }
    }

    private void FlushRuleDrag()
    {
        if (!_dragDeltaPending)
            return;

        _dragDeltaPending = false;

        if (PhotoBone is not null)
        {
            if (_gizmoTool == ModelRuleTool.Move)
                MovePhotoIk(_dragDelta);
            else
                RotatePhotoBone(_photoDragStart + _dragDelta);

            return;
        }

        _poseDelta = _gizmoTool switch
        {
            ModelRuleTool.Move => new AauSrt(default, default, _dragDelta),
            ModelRuleTool.Rotate => new AauSrt(default, _dragDelta, default),
            ModelRuleTool.Scale => new AauSrt(_dragDelta, default, default),
            _ => throw new ArgumentOutOfRangeException(nameof(_gizmoTool))
        };

        _hasPoseDelta = true;
        RuleDragged?.Invoke(_dragDelta);
    }

    private void PreviewRuleDrag()
    {
        if (_renderMirroredPair is not null)
        {
            _gizmoTarget = _renderMirroredPair();
            _previewedJoint = true;

            if (_gizmoTarget is null)
                _ruleGizmo!.Hide();

            return;
        }

        ApplyRuleDelta(_poseDelta);
    }

    private void ApplyRuleDelta(AauSrt delta)
    {
        if (_wildcardSources is null)
        {
            _previewedJoint = _gizmoTarget?.PreviewDelta(delta) == true;
            _mirrorDragTarget?.PreviewDelta(default(AauSrt).ApplyMirroredChange(default, delta));

            return;
        }

        AauSrt mirrored = default(AauSrt).ApplyMirroredChange(default, delta);

        foreach (CreatorRuleTarget target in _wildcardSources)
            target.PreviewDelta(delta, true);

        foreach (CreatorRuleTarget target in _wildcardOpposites!)
            target.PreviewDelta(mirrored, true);

        _previewedJoint = true;
    }

    internal void FinishRuleDrag()
    {
        if (_ruleGizmo?.Dragging != true)
            return;

        GetWindow().FocusExited -= FinishRuleDrag;
        FlushRuleDrag();

        if (_hasPoseDelta && _renderMirroredPair is null)
            ApplyRuleDelta(default);

        _ruleGizmo.EndDrag();
        _dragTouch = null;
        _poseDelta = default;
        _hasPoseDelta = false;
        _mirrorDragTarget = null;
        _wildcardSources = null;
        _wildcardOpposites = null;
        _renderMirroredPair = null;

        if (PhotoBone is null)
            RuleDragEnded?.Invoke();
    }
}