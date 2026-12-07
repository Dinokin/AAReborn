using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private ModelRuleGizmo? _ruleGizmo;
    private int _accessoryGizmoIndex = -1;
    private CreatorRuleTarget? _gizmoTarget;
    private CreatorRuleTarget? _mirrorDragTarget;
    private List<CreatorRuleTarget>? _wildcardSources;
    private List<CreatorRuleTarget>? _wildcardOpposites;
    private Func<CreatorRuleTarget?>? _renderMirroredPair;
    private ModelRuleTool _gizmoTool;
    private Vector3 _dragDelta;
    private bool _dragDeltaPending;
    private AauSrt _poseDelta;
    private bool _hasPoseDelta;
    private bool _previewedJoint;
    private int? _dragTouch;
    private Vector2? _editorHoverPoint;

    private void ClearEditorHover()
    {
        HoverEditorHandles(null);
    }

    private void HoverEditorHandles(Vector2? point)
    {
        _editorHoverPoint = point;
        if (_editingDecal is not null)
        {
            HoverSkinDecal();
            point = null;
        }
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
    internal bool IsRuleDragging => _ruleGizmo?.Dragging == true;

    internal bool ConfigureRuleGizmo(AauModelRule? rule, ModelRuleTool tool)
    {
        FinishRuleDrag();
        _accessoryGizmoIndex = -1;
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

        _ruleGizmo = new() { Name = "ModelRuleGizmo" };
        _viewport.AddChild(_ruleGizmo);
    }

    internal void ConfigureAccessoryGizmo(int index, ModelRuleTool tool)
    {
        FinishRuleDrag();
        _gizmoTarget = null;
        _accessoryGizmoIndex = index;
        _gizmoTool = tool;
        EnsureRuleGizmo();
        UpdateRuleGizmo();
    }

    internal void PreviewAccessoryTransform(CharacterAccessory item)
    {
        AccessoryAt(_accessoryGizmoIndex)?.Apply(item);
    }

    internal void SetMirrorDragTarget(AauModelRule source, string counterpart, Func<CreatorRuleTarget?> renderPair)
    {
        var opposite = source with { Frame = counterpart };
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
                var frame = frames[index];
                if (frame.PreviewDelta(default, wildcardFrame: true))
                    continue;

                // Several outfit catalogs can refer to the same joint on the shared body rig.
                bool shared = false;
                foreach (var other in frames)
                {
                    if (other.Anchor == frame.Anchor && other.Joint == frame.Joint && other.PreviewDelta(default, wildcardFrame: true))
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
            _photoMarkers?.QueueRedraw();
            var current = PhotoJoints.GetValueOrDefault(bone, Transform3D.Identity).Basis.Orthonormalized();
            var anchor = rig.GlobalTransform * rig.GetBoneGlobalPose(index);
            anchor.Basis = _gizmoTool == ModelRuleTool.Move ? Basis.Identity : anchor.Basis.Orthonormalized() * current.Inverse();
            PresentTransformGizmo(anchor, current.GetEuler());
            return;
        }
        if (_accessoryGizmoIndex >= 0)
        {
            if (AccessoryAt(_accessoryGizmoIndex) is { } mount)
            {
                FlushRuleDrag();
                PresentTransformGizmo(mount.GizmoTransform, mount.Item.Rotation * (Mathf.Pi / 180f));
            }
            else
            {
                FinishRuleDrag();
                _ruleGizmo!.Hide();
            }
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
        var pose = _gizmoTarget!.GetPose();
        bool reflected = pose.Basis.Determinant() < 0;
        var rotation = _renderMirroredPair is null ? _gizmoTarget.Rotation + _poseDelta.Rotation : _gizmoTarget.Rotation;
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
                pose.Basis *= Basis.FromEuler(rotation, EulerOrder.Yxz);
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
                SampleRuleDrag(drag.Position * (Vector2)_viewport.Size / Size);
            return true;
        }
        if (input is InputEventMouse && _dragTouch.HasValue)
            return true;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            return HandleRulePointer(button.Position, button.Pressed);
        if (!_ruleGizmo.Dragging)
            return false;

        if (input is InputEventMouseMotion motion)
            SampleRuleDrag(motion.Position * (Vector2)_viewport.Size / Size);

        return input is InputEventMouse;
    }

    private bool HandleRulePointer(Vector2 position, bool pressed)
    {
        var pixel = position * (Vector2)_viewport.Size / Size;
        if (pressed)
        {
            if ((_gizmoTarget is null && _accessoryGizmoIndex < 0 && PhotoBone is null) || !_ruleGizmo!.BeginDrag(pixel))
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
        var delta = _ruleGizmo!.Drag(pixel);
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
            ModelRuleTool.Move => new(default, default, _dragDelta),
            ModelRuleTool.Rotate => new(default, _dragDelta, default),
            ModelRuleTool.Scale => new(_dragDelta, default, default),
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
        var mirrored = default(AauSrt).ApplyMirroredChange(default, delta);
        foreach (var target in _wildcardSources)
            target.PreviewDelta(delta, wildcardFrame: true);
        foreach (var target in _wildcardOpposites!)
            target.PreviewDelta(mirrored, wildcardFrame: true);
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
