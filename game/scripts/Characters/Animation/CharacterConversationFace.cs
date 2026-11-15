using Godot;

// The face remains on its original joint hierarchy. Effects therefore share the
// same authored/card-adjusted frame transforms as the face, rather than floating
// over a baked portrait when the eyes or head move.
internal sealed class CharacterConversationFace
{
    private const int TearModeCount = 4;
    private const int MaximumInitialEyeOpenness = 9;
    private const float MinimumMouthWidthOpenness = 2;
    private const int NoBone = -1;
    private const char MaximumNumberedFrame = '3';
    private const int CameraTrackingSlot = 2;
    private bool _gazeEnabled = true;
    private readonly Node3D _model;
    private readonly Skeleton3D _rig;
    private readonly Skeleton3D _body;
    private readonly CharacterConversationGaze? _gaze;
    private readonly CharacterConversationGaze.RoutingTable? _routing;
    private readonly CharacterConversationGaze.LookTargets _eyeTargets;
    private readonly CharacterConversationGaze.LookTargets _neckTargets;
    private CharacterConversationGaze.Routing _route;
    private readonly CharacterFaceEffects _effects;
    private readonly MeshInstance3D[] _meshes;
    private readonly NativeEyeHighlight _highlight = new();
    private readonly CharacterMouthVariation _mouth = new();
    private readonly CharacterConversationGaze.MillisecondDelta _mouthMilliseconds = new();
    private CharacterFaceExpression _state = new(
        0,
        MaximumInitialEyeOpenness,
        0,
        0,
        false);
    internal Func<int, Vector3?>? OtherCharacterFrame
    {
        get; set;
    }
    internal Action<float>? ApplyTongueWidth
    {
        get; set;
    }

    internal CharacterConversationFace(
        Node3D model,
        Skeleton3D rig,
        Skeleton3D body,
        IEnumerable<MeshInstance3D> meshes,
        CharacterConversationGaze? gaze,
        CharacterConversationGaze.RoutingTable? routing,
        CharacterConversationGaze.LookTargets eyeTargets,
        CharacterConversationGaze.LookTargets neckTargets)
    {
        _model = model;
        _rig = rig;
        _body = body;
        _meshes = meshes.ToArray();
        _effects = new(_meshes);
        _gaze = gaze;
        _routing = routing;
        _eyeTargets = eyeTargets;
        _neckTargets = neckTargets;
    }

    internal void Select(CharacterFaceExpression state)
    {
        // 472290 skips both setters for out-of-range values (one installed
        // line uses 5); it does not clear an effect left by the previous line.
        if ((uint)state.TearMode >= TearModeCount)
        {
            state = state with
            {
                TearMode = _state.TearMode
            };
        }
        else
        {
            _highlight.Restart(); // 50C0E0 restarts at25ms, retaining the alternating phase.
        }

        _state = state;
        if (_gaze is not null && _routing is not null)
        {
            _route = _gaze.SelectSelection(
                _routing,
                state.Gaze,
                true,
                state.EyeOpenness);
        }

        _effects.Retarget(_meshes);
        global::CharacterFaceEffects receiverEffects = _effects;
        float computedBlush = state.Blush;
        float computedBlushLines = state.BlushLines;
        int computedTearMode = (CharacterFaceEffects.TearMode)state.TearMode == CharacterFaceEffects.TearMode.None && state.Tears
            ? (int)CharacterFaceEffects.TearMode.Tears : state.TearMode;
        receiverEffects.Apply(computedBlush, computedBlushLines, computedTearMode);
        foreach (var mesh in _meshes)
        {
            if (mesh.Name.ToString().Contains("_O_mehi", StringComparison.Ordinal))
            {
                mesh.Visible = state.EyeHighlights;
            }
        }
    }

    internal void SetEditorCameraTracking(bool enabled)
    {
        _gazeEnabled = enabled;
        _route = default;
        if (enabled)
        {
            _gaze?.SelectSlot(CameraTrackingSlot);
        }
        else
        {
            if (_gaze is not null)
            {
                ResetEye(_gaze.RightEyeName);
                ResetEye(_gaze.LeftEyeName);
            }
        }

        void ResetEye(string name)
        {
            int bone = _rig.FindBone(name);
            if (bone >= 0)
            {
                var rest = _rig.GetBoneRest(bone);
                _rig.SetBonePose(bone, rest);
                CopyEyeOrientation(name, rest.Basis);
            }
        }
    }

    internal void ApplyEditorFace(float closure, Transform3D? closedBrow, double delta)
    {
        int brow = _rig.FindBone(CharacterAppearanceMotion.BrowBone);
        if (brow >= 0 && closedBrow is { } closed)
        {
            var rest = _rig.GetBoneRest(brow);
            var pose = rest.InterpolateWith(closed, closure);
            _rig.SetBonePose(brow, pose);
        }
        ApplyEditorGaze(delta);
    }

    internal void ApplyEditorExpression(
        float eyes,
        float mouth,
        CharacterFaceAnimation? animation,
        double delta)
    {
        animation?.Apply(eyes, mouth);
        int brow = _rig.FindBone(CharacterAppearanceMotion.BrowBone);
        if (brow >= 0 && animation is not null)
        {
            var rest = _rig.GetBoneRest(brow);
            var pose = animation.GetBrowPose(eyes, rest);
            _rig.SetBonePose(brow, pose);
        }
        ApplyEditorGaze(delta);
    }

    internal bool ConstrainNeck(Dictionary<string, Transform3D> locals,
        Dictionary<string, Transform3D> frames, double delta)
    {
        if (!_gazeEnabled || _gaze is null || !TryTarget(out var target))
        {
            return false;
        }

        int bone = _body.FindBone(_gaze.NeckName);
        if (bone < 0 || !frames.TryGetValue(_gaze.NeckName, out var global))
        {
            return false;
        }

        int parent = _body.GetBoneParent(bone);
        var parentGlobal = Transform3D.Identity;
        if (parent >= 0)
        {
            string parentName = _body.GetBoneName(parent);
            var parentPose = _body.GetBoneGlobalPose(parent);
            parentGlobal = frames.GetValueOrDefault(parentName, parentPose);
        }
        var authored = parentGlobal.AffineInverse() * global;
        var anchor = frames.GetValueOrDefault("a01_J_Spin_020", Transform3D.Identity);
        target = CharacterConversationGaze.ResolveTarget(
            _route.NeckTarget,
            target,
            _neckTargets,
            anchor,
            OtherFrame);
        locals[_gaze.NeckName] = _gaze.UpdateNeck(
            authored,
            parentGlobal,
            target,
            delta);

        return true;
    }

    internal void Apply(
        float eyes,
        float mouth,
        double delta,
        CharacterFaceAnimation? animation,
        float eyeBlend = 1,
        float mouthBlend = 1,
        float browBlend = 1)
    {
        animation?.Apply(
            eyes,
            mouth,
            eyeBlend,
            mouthBlend,
            browBlend);
        int brow = _rig.FindBone(CharacterAppearanceMotion.BrowBone);
        if (brow >= 0 && animation is not null)
        {
            global::Godot.Skeleton3D receiverRig = _rig;
            int computedBoneIdx = brow;
            global::CharacterFaceAnimation receiverAnimation = animation;
            float computedOpenness3 = eyes;
            global::Godot.Transform3D computedBasePose = _rig.GetBoneRest(brow);
            global::Godot.Transform3D computedPose = receiverAnimation.GetBrowPose(computedOpenness3, computedBasePose);
            receiverRig.SetBonePose(computedBoneIdx, computedPose);
        }

        ApplyEditorGaze(delta);

        global::CharacterMouthVariation receiverMouth = _mouth;
        uint mouthMilliseconds = _mouthMilliseconds.Advance(delta);
        int computedDeltaMilliseconds = (int)Math.Min(mouthMilliseconds, int.MaxValue);
        float sampledWidth = receiverMouth.Sample(computedDeltaMilliseconds,
            _state.MouthWidthMaximum, _state.MouthWidthMinimum);
        float width = mouth >= MinimumMouthWidthOpenness ? sampledWidth : 1;
        ApplyTongueWidth?.Invoke(width);
        float shimmer = CharacterFaceEffects.HighlightShimmer(_state.TearMode) ? _highlight.Update(delta) : 0;
        for (int bone = 0; bone < _rig.GetBoneCount(); bone++)
        {
            string name = _rig.GetBoneName(bone);
            if (name.EndsWith("_J_sita00", StringComparison.Ordinal) || name.EndsWith("_J_kuti", StringComparison.Ordinal))
            {
                var pose = _rig.GetBoneRest(bone);
                var scale = new Vector3(width, 1, 1);
                pose.Basis *= Basis.FromScale(scale);
                _rig.SetBonePose(bone, pose);
            }
            else if (IsNumbered(name, "_O_meL") || IsNumbered(name, "_O_meR"))
            {
                var pose = _rig.GetBoneRest(bone);
                global::Godot.Skeleton3D receiverRig2 = _rig;
                int computedBoneIdx2 = bone;
                global::Godot.Transform3D computedRest = pose;
                int computedSelector = _state.NarrowEyes ? 1 : 0;
                global::Godot.Transform3D computedPose2 = CharacterConversationGaze.EyeExpressionScale(computedRest, computedSelector);
                receiverRig2.SetBonePose(computedBoneIdx2, computedPose2);
            }
            else if (IsNumbered(name, "_O_mehiL") || IsNumbered(name, "_O_mehiR"))
            {
                var pose = _rig.GetBoneRest(bone);
                if (CharacterFaceEffects.HighlightShimmer(_state.TearMode))
                {
                    pose.Origin.X += shimmer;
                }

                _rig.SetBonePose(bone, pose);
            }
        }
    }

    internal void ApplyEditorGaze(double delta)
    {
        if (_gazeEnabled && _gaze is not null && TryTarget(out var target))
        {
            int right = _rig.FindBone(_gaze.RightEyeName), left = _rig.FindBone(_gaze.LeftEyeName);
            if (right >= 0 && left >= 0)
            {
                int boneCount = _rig.GetBoneCount();
                int center = Enumerable.Range(0, boneCount).FirstOrDefault(
                    bone => _rig.GetBoneName(bone)
                        .ToString()
                        .EndsWith("_J_meC", StringComparison.Ordinal),
                    NoBone);
                var anchor = Transform3D.Identity;
                if (center >= 0)
                {
                    var parentTransform = Parent(center);
                    var centerOrigin = _rig.GetBoneRest(center).Origin;
                    anchor = parentTransform * new Transform3D(Basis.Identity, centerOrigin);
                }
                target = CharacterConversationGaze.ResolveTarget(
                    _route.EyeTarget,
                    target,
                    _eyeTargets,
                    anchor,
                    OtherFrame);
                global::CharacterConversationGaze receiverGaze = _gaze;
                global::Godot.Transform3D computedRightLocal = _rig.GetBoneRest(right);
                global::Godot.Transform3D computedRightParent = Parent(right);
                global::Godot.Transform3D computedLeftLocal = _rig.GetBoneRest(left);
                global::Godot.Transform3D computedLeftParent = Parent(left);
                var poses = receiverGaze.UpdateEyes(
                    computedRightLocal,
                    computedRightParent,
                    computedLeftLocal,
                    computedLeftParent,
                    target,
                    delta,
                    _state.EyeOpenness);
                _rig.SetBonePose(right, poses.Right);
                _rig.SetBonePose(left, poses.Left);
                CopyEyeOrientation(_gaze.RightEyeName, poses.Right.Basis);
                CopyEyeOrientation(_gaze.LeftEyeName, poses.Left.Basis);
            }
        }

    }

    private Transform3D Parent(int bone)
    {
        return _rig.GetBoneParent(bone) is var parent && parent >= 0
        ? _rig.GetBoneGlobalPose(parent) : Transform3D.Identity;
    }

    private void CopyEyeOrientation(string observationFrame, Basis orientation)
    {
        // 5CB732..5CB7B9 copies the observation frame's 3x3 matrix into
        // its sibling sisen frame, which actually owns the iris hierarchy.
        global::Godot.Skeleton3D receiverRig3 = _rig;
        string computedName = observationFrame.Replace("_N_kansoku", "_N_sisen", StringComparison.Ordinal);
        int bone = receiverRig3.FindBone(computedName);
        if (bone < 0)
        {
            return;
        }

        var pose = _rig.GetBoneRest(bone);
        pose.Basis = orientation;
        _rig.SetBonePose(bone, pose);
    }

    private Vector3? OtherFrame(int index)
    {
        return OtherCharacterFrame?.Invoke(index) is { } world
        ? _model.ToLocal(world) : null;
    }

    private bool TryTarget(out Vector3 target)
    {
        if (_model.IsInsideTree() && _model.GetViewport().GetCamera3D() is { } camera)
        {
            target = _model.ToLocal(camera.GlobalPosition);

            return true;
        }
        target = default;

        return false;
    }

    private static bool IsNumbered(string name, string part)
    {
        if (name.Length <= part.Length)
        {
            return false;
        }

        string suffix = part + name[^1];

        return name.EndsWith(suffix, StringComparison.Ordinal) && name[^1] is >= '0' and <= MaximumNumberedFrame;
    }
}
