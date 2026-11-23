using Godot;

namespace AAReborn.Characters.Rendering.Shared;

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
    private readonly EyeHighlightShimmer _highlight = new();
    private float _highlightOffset;
    private readonly CharacterMouthVariation _mouth = new();
    private readonly CharacterConversationGaze.MillisecondDelta _mouthMilliseconds = new();
    private CharacterFaceExpression _expressionState = new(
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

    internal void Select(CharacterFaceExpression expressionState)
    {
        // 472290 skips both setters for out-of-range values (one installed
        // line uses 5); it does not clear an effect left by the previous line.
        if ((uint)expressionState.TearMode >= TearModeCount)
        {
            expressionState = expressionState with
            {
                TearMode = _expressionState.TearMode
            };
        }
        else if (expressionState.EncounterHighlights is null)
        {
            _highlight.Restart(); // 50C0E0 restarts at25ms, retaining the alternating phase.
        }

        if (expressionState.EncounterHighlights is { } motion && motion != _expressionState.EncounterHighlights)
            _highlight.Restart();

        _expressionState = expressionState;
        if (_gaze is not null && _routing is not null)
        {
            _route = _gaze.SelectSelection(
                _routing,
                expressionState.Gaze,
                true,
                expressionState.EyeOpenness);
        }

        _effects.Retarget(_meshes);
        global::AAReborn.Characters.Rendering.Shared.CharacterFaceEffects faceEffects = _effects;
        float blushIntensity = expressionState.Blush;
        float blushLineIntensity = expressionState.BlushLines;
        int tearMode = (CharacterFaceEffects.TearMode)expressionState.TearMode == CharacterFaceEffects.TearMode.None && expressionState.Tears
            ? (int)CharacterFaceEffects.TearMode.Tears : expressionState.TearMode;
        faceEffects.Apply(blushIntensity, blushLineIntensity, tearMode);
        foreach (var mesh in _meshes)
        {
            if (mesh.Name.ToString().Contains("_O_mehi", StringComparison.Ordinal))
            {
                mesh.Visible = expressionState.EyeHighlights;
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

    internal void SelectCardEyes(CharacterFaceExpression expression)
    {
        _expressionState = expression;
        _gaze?.SelectCardEyes();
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
        ApplyEyeGaze(delta);
    }

    internal bool ConstrainNeck(Dictionary<string, Transform3D> locals,
        Dictionary<string, Transform3D> frames, double delta)
    {
        if (!_gazeEnabled || _gaze is null || !TryTarget(out var neckTarget))
        {
            return false;
        }

        int bone = _body.FindBone(_gaze.NeckName);
        if (bone < 0 || !frames.TryGetValue(_gaze.NeckName, out var global))
        {
            return false;
        }

        int parentBoneIndex = _body.GetBoneParent(bone);
        var parentGlobal = Transform3D.Identity;
        if (parentBoneIndex >= 0)
        {
            string parentName = _body.GetBoneName(parentBoneIndex);
            var parentPose = _body.GetBoneGlobalPose(parentBoneIndex);
            parentGlobal = frames.GetValueOrDefault(parentName, parentPose);
        }
        var authored = parentGlobal.AffineInverse() * global;
        var anchor = frames.GetValueOrDefault("a01_J_Spin_020", Transform3D.Identity);
        neckTarget = CharacterConversationGaze.ResolveTarget(
            _route.NeckTarget,
            neckTarget,
            _neckTargets,
            anchor,
            OtherFrame);
        locals[_gaze.NeckName] = _gaze.UpdateNeck(
            authored,
            parentGlobal,
            neckTarget,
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
            global::Godot.Skeleton3D faceSkeleton = _rig;
            int browBoneIndex = brow;
            global::AAReborn.Characters.Rendering.Shared.CharacterFaceAnimation faceAnimation = animation;
            float eyeOpenness = eyes;
            global::Godot.Transform3D browRestPose = _rig.GetBoneRest(brow);
            global::Godot.Transform3D browPose = faceAnimation.GetBrowPose(eyeOpenness, browRestPose);
            faceSkeleton.SetBonePose(browBoneIndex, browPose);
        }

        ApplyEyeGaze(delta);

        global::AAReborn.Characters.Rendering.Shared.CharacterMouthVariation mouthVariation = _mouth;
        uint mouthMilliseconds = _mouthMilliseconds.Advance(delta);
        int mouthDeltaMilliseconds = (int)Math.Min(mouthMilliseconds, int.MaxValue);
        float sampledWidth = mouthVariation.Sample(mouthDeltaMilliseconds,
            _expressionState.MouthWidthMaximum, _expressionState.MouthWidthMinimum);
        float width = mouth >= MinimumMouthWidthOpenness ? sampledWidth : 1;
        ApplyTongueWidth?.Invoke(width);
        var encounterHighlights = _expressionState.EncounterHighlights;
        bool highlightShimmer = encounterHighlights?.Enabled ?? CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);
        if (highlightShimmer)
            _highlightOffset = _highlight.Update(delta);

        float shimmer = highlightShimmer || encounterHighlights.HasValue ? _highlightOffset : 0;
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
                global::Godot.Skeleton3D eyeShapeSkeleton = _rig;
                int eyeBoneIndex = bone;
                global::Godot.Transform3D eyeRestPose = pose;
                int eyeScaleSelector = _expressionState.NarrowEyes ? 1 : 0;
                global::Godot.Transform3D scaledEyePose = CharacterConversationGaze.EyeExpressionScale(eyeRestPose, eyeScaleSelector);
                eyeShapeSkeleton.SetBonePose(eyeBoneIndex, scaledEyePose);
            }
            else if (IsNumbered(name, "_O_mehiL") || IsNumbered(name, "_O_mehiR"))
            {
                var pose = _rig.GetBoneRest(bone);
                pose.Origin.X += shimmer;
                _rig.SetBonePose(bone, pose);
            }
        }
    }

    internal void ApplyEyeGaze(double delta)
    {
        if (_gazeEnabled && _gaze is not null && TryTarget(out var eyeTarget))
        {
            int rightEyeBoneIndex = _rig.FindBone(_gaze.RightEyeName), leftEyeBoneIndex = _rig.FindBone(_gaze.LeftEyeName);
            if (rightEyeBoneIndex >= 0 && leftEyeBoneIndex >= 0)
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
                    var parentTransform = ParentBonePose(center);
                    var centerOrigin = _rig.GetBoneRest(center).Origin;
                    anchor = parentTransform * new Transform3D(Basis.Identity, centerOrigin);
                }
                eyeTarget = CharacterConversationGaze.ResolveTarget(
                    _route.EyeTarget,
                    eyeTarget,
                    _eyeTargets,
                    anchor,
                    OtherFrame);
                global::AAReborn.Characters.Rendering.Shared.CharacterConversationGaze gazeController = _gaze;
                global::Godot.Transform3D rightEyeRestPose = _rig.GetBoneRest(rightEyeBoneIndex);
                global::Godot.Transform3D rightParentPose = ParentBonePose(rightEyeBoneIndex);
                global::Godot.Transform3D leftEyeRestPose = _rig.GetBoneRest(leftEyeBoneIndex);
                global::Godot.Transform3D leftParentPose = ParentBonePose(leftEyeBoneIndex);
                var poses = gazeController.UpdateEyes(
                    rightEyeRestPose,
                    rightParentPose,
                    leftEyeRestPose,
                    leftParentPose,
                    eyeTarget,
                    delta,
                    _expressionState.EyeOpenness);
                _rig.SetBonePose(rightEyeBoneIndex, poses.Right);
                _rig.SetBonePose(leftEyeBoneIndex, poses.Left);
                CopyEyeOrientation(_gaze.RightEyeName, poses.Right.Basis);
                CopyEyeOrientation(_gaze.LeftEyeName, poses.Left.Basis);
            }
        }

    }

    private Transform3D ParentBonePose(int bone)
    {
        return _rig.GetBoneParent(bone) is var parentBoneIndex && parentBoneIndex >= 0
        ? _rig.GetBoneGlobalPose(parentBoneIndex) : Transform3D.Identity;
    }

    private void CopyEyeOrientation(string observationFrame, Basis orientation)
    {
        // 5CB732..5CB7B9 copies the observation frame's 3x3 matrix into
        // its sibling sisen frame, which actually owns the iris hierarchy.
        global::Godot.Skeleton3D eyeSkeleton = _rig;
        string irisFrameName = observationFrame.Replace("_N_kansoku", "_N_sisen", StringComparison.Ordinal);
        int bone = eyeSkeleton.FindBone(irisFrameName);
        if (bone < 0)
        {
            return;
        }

        var pose = _rig.GetBoneRest(bone);
        pose.Basis = orientation;
        _rig.SetBonePose(bone, pose);
    }

    private Vector3? OtherFrame(int frameCacheIndex)
    {
        return OtherCharacterFrame?.Invoke(frameCacheIndex) is { } world
        ? _model.ToLocal(world) : null;
    }

    private bool TryTarget(out Vector3 cameraTarget)
    {
        if (_model.IsInsideTree() && _model.GetViewport().GetCamera3D() is { } camera)
        {
            cameraTarget = _model.ToLocal(camera.GlobalPosition);

            return true;
        }
        cameraTarget = default;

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
