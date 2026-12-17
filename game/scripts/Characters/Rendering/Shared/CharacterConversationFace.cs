using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;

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
    private bool _gazeEnabled = true;
    private Basis _editorGazeRotation = Basis.Identity;
    private readonly Node3D _model;
    private readonly Skeleton3D _rig;
    private enum ExpressionBoneKind { Mouth, Eye, Highlight }
    private readonly record struct ExpressionBone(int Index, ExpressionBoneKind Kind);
    private readonly List<ExpressionBone> _expressionBones = [];
    private readonly int _browBone;
    private readonly int _gazeCenter = NoBone;
    private readonly record struct EyeBinding(string Name, int Observation, int Iris);
    private EyeBinding _rightEye = new("", NoBone, NoBone);
    private EyeBinding _leftEye = new("", NoBone, NoBone);
    private readonly Skeleton3D _body;
    private readonly CharacterConversationGaze? _gaze;
    private readonly OriginalGazeRouting? _routing;
    private readonly CharacterGazeFormat.LookTargets _eyeTargets;
    private readonly CharacterGazeFormat.LookTargets _neckTargets;
    private OriginalGazeRouting.Row _route;
    private readonly CharacterFaceEffects _effects;
    private readonly MeshInstance3D[] _highlightMeshes;
    private readonly Func<int, Vector3?> _resolveOtherFrame;
    private ulong _neckRigVersion = ulong.MaxValue;
    private int _neckBone;
    private int _neckParent;
    private string _neckParentName = "";
    private readonly EyeHighlightShimmer _highlight = new();
    private float _highlightOffset;
    private readonly CharacterMouthVariation _mouth = new();
    private readonly CharacterConversationGaze.MillisecondDelta _mouthMilliseconds = new();
    private CharacterFaceExpression _expressionState = new(0, MaximumInitialEyeOpenness, 0, 0, false);
    internal Func<int, Vector3?>? OtherCharacterFrame { get; set; }
    internal Action<float>? ApplyTongueWidth { get; set; }
    internal CharacterModuleVisuals? ModuleVisuals { get; init; }

    internal CharacterConversationFace(Node3D model, Skeleton3D rig, Skeleton3D body, IEnumerable<MeshInstance3D> meshes, CharacterConversationGaze? gaze,
        OriginalGazeRouting? routing, CharacterGazeFormat.LookTargets eyeTargets, CharacterGazeFormat.LookTargets neckTargets)
    {
        _model = model;
        _rig = rig;
        _browBone = rig.FindBone(CharacterAppearanceMotion.BrowBone);
        for (int index = 0, count = rig.GetBoneCount(); index < count; index++)
        {
            string name = rig.GetBoneName(index);
            if (_gazeCenter == NoBone && name.EndsWith("_J_meC", StringComparison.Ordinal))
                _gazeCenter = index;

            if (name.EndsWith("_J_sita00", StringComparison.Ordinal) || name.EndsWith("_J_kuti", StringComparison.Ordinal))
                _expressionBones.Add(new(index, ExpressionBoneKind.Mouth));
            else if (IsNumbered(name, "_O_meL") || IsNumbered(name, "_O_meR"))
                _expressionBones.Add(new(index, ExpressionBoneKind.Eye));
            else if (IsNumbered(name, "_O_mehiL") || IsNumbered(name, "_O_mehiR"))
                _expressionBones.Add(new(index, ExpressionBoneKind.Highlight));
        }
        _body = body;
        _resolveOtherFrame = OtherFrame;
        var faceMeshes = meshes.ToArray();
        _effects = new CharacterFaceEffects(faceMeshes);
        _highlightMeshes = Array.FindAll(faceMeshes, IsHighlight);
        _gaze = gaze;
        _routing = routing;
        _eyeTargets = eyeTargets;
        _neckTargets = neckTargets;
    }

    private static bool IsHighlight(MeshInstance3D mesh)
    {
        return mesh.Name.ToString().Contains("_O_mehi", StringComparison.Ordinal);
    }

    internal void Select(CharacterFaceExpression expressionState)
    {
        // 472290 skips both setters for out-of-range values (one installed
        // line uses 5); it does not clear an effect left by the previous line.
        if ((uint)expressionState.TearMode >= TearModeCount)
            expressionState = expressionState with
            {
                TearMode = _expressionState.TearMode
            };
        else if (expressionState.EncounterHighlights is null)
            _highlight.Restart(); // 50C0E0 restarts at25ms, retaining the alternating phase.

        if (expressionState.EncounterHighlights is { } motion && motion != _expressionState.EncounterHighlights)
            _highlight.Restart();

        _expressionState = expressionState;
        if (_gaze is not null && _routing is not null)
            _route = _gaze.SelectSelection(_routing, expressionState.Gaze, expressionState.EyeOpenness);

        RefreshVisuals();
    }

    internal void RefreshVisuals()
    {
        var blushIntensity = _expressionState.Blush;
        var blushLineIntensity = _expressionState.BlushLines;
        var tearMode = (CharacterFaceEffects.TearMode)_expressionState.TearMode == CharacterFaceEffects.TearMode.None && _expressionState.Tears ? (int)CharacterFaceEffects.TearMode.Tears : _expressionState.TearMode;
        ModuleVisuals?.Observe(ModuleFacePart.Tears, tearMode != (int)CharacterFaceEffects.TearMode.None);
        if (ModuleVisuals?.Override(ModuleFacePart.Tears) is { } shown)
            tearMode = shown ? (int)CharacterFaceEffects.TearMode.Tears : (int)CharacterFaceEffects.TearMode.None;

        _effects.Apply(blushIntensity, blushLineIntensity, tearMode);
        ModuleVisuals?.Observe(ModuleFacePart.Highlights, _expressionState.EyeHighlights);
        bool highlights = ModuleVisuals?.Override(ModuleFacePart.Highlights) ?? _expressionState.EyeHighlights;
        foreach (var mesh in _highlightMeshes)
            mesh.Visible = highlights;
    }

    internal void DisableEditorCameraTracking()
    {
        _gazeEnabled = false;
        _route = default;
        if (_gaze is not null)
        {
            BindEyes(_gaze);
        }
        else
        {
            for (int index = 0, count = _rig.GetBoneCount(); index < count; index++)
            {
                string name = _rig.GetBoneName(index);
                if (name.EndsWith("_N_kansokuR", StringComparison.Ordinal))
                    _rightEye = BindEye(name);
                else if (name.EndsWith("_N_kansokuL", StringComparison.Ordinal))
                    _leftEye = BindEye(name);
            }
        }
        ApplyEditorGaze();
    }

    internal void SetEditorGaze(Vector2 degrees)
    {
        // The face rig looks along local +Z, so an upward gaze uses a negative X rotation.
        _editorGazeRotation = Basis.FromEuler(new(-Mathf.DegToRad(degrees.Y), Mathf.DegToRad(degrees.X), 0));
        ApplyEditorGaze();
    }

    internal void ApplyEditorGaze()
    {
        RotateEye(_rightEye);
        RotateEye(_leftEye);

        void RotateEye(EyeBinding eye)
        {
            if (eye.Observation < 0)
                return;

            var pose = _rig.GetBoneRest(eye.Observation);
            pose.Basis = _editorGazeRotation * pose.Basis;
            _rig.SetBonePose(eye.Observation, pose);
            CopyEyeOrientation(eye.Iris, pose.Basis);
        }
    }

    internal void SelectCardEyes(CharacterFaceExpression expression)
    {
        _expressionState = expression;
        _gaze?.SelectCardEyes();
    }

    internal void ApplyEditorExpression(float eyes, float mouth, CharacterFaceAnimation? animation, double delta)
    {
        animation?.Apply(eyes, mouth);
        if (_browBone >= 0 && animation is not null)
        {
            var rest = _rig.GetBoneRest(_browBone);
            var pose = animation.GetBrowPose(animation.PhotoRightEye.HasValue ? CharacterFaceAnimation.OpennessCap : eyes, rest);
            _rig.SetBonePose(_browBone, pose);
        }

        ApplyEyeGaze(delta);
        bool shimmer = CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);
        if (shimmer || _highlightOffset != 0)
        {
            _highlightOffset = shimmer ? _highlight.Update(delta) : 0;
            foreach (var bone in _expressionBones)
                if (bone.Kind == ExpressionBoneKind.Highlight)
                    ApplyHighlightOffset(bone.Index, _highlightOffset);
        }
    }

    private void ApplyHighlightOffset(int bone, float offset)
    {
        var pose = _rig.GetBoneRest(bone);
        pose.Origin.X += offset;
        _rig.SetBonePose(bone, pose);
    }

    internal void ConstrainNeck(CharacterModel.ConversationPose pose, double delta)
    {
        if (!_gazeEnabled || _gaze is null || !TryTarget(out var neckTarget))
            return;

        ulong version = _body.GetVersion();
        if (_neckRigVersion != version)
        {
            _neckBone = _body.FindBone(_gaze.NeckName);
            _neckParent = _neckBone < 0 ? NoBone : _body.GetBoneParent(_neckBone);
            if (_neckParent >= 0)
                _neckParentName = _body.GetBoneName(_neckParent);

            _neckRigVersion = version;
        }

        if (_neckBone < 0 || pose.Frame(_gaze.NeckName) is not { } global)
            return;

        var parentGlobal = _neckParent < 0 ? Transform3D.Identity : pose.Frame(_neckParentName) ?? _body.GetBoneGlobalPose(_neckParent);
        var authored = parentGlobal.AffineInverse() * global;
        var anchor = pose.Frame("a01_J_Spin_020") ?? Transform3D.Identity;
        neckTarget = CharacterConversationGaze.ResolveTarget(_route.NeckTarget, neckTarget, _neckTargets, anchor, _resolveOtherFrame);
        pose.SetLocal(_gaze.NeckName, _gaze.UpdateNeck(authored, parentGlobal, neckTarget, delta));
    }

    internal void Apply(float eyes, float mouth, double delta, CharacterFaceAnimation? animation, float eyeBlend = 1, float mouthBlend = 1, float browBlend = 1)
    {
        animation?.Apply(eyes, mouth, eyeBlend, mouthBlend, browBlend);
        if (_browBone >= 0 && animation is not null)
        {
            var browRestPose = _rig.GetBoneRest(_browBone);
            var browPose = animation.GetBrowPose(eyes, browRestPose);
            _rig.SetBonePose(_browBone, browPose);
        }

        ApplyEyeGaze(delta);

        var mouthMilliseconds = _mouthMilliseconds.Advance(delta);
        var mouthDeltaMilliseconds = (int)Math.Min(mouthMilliseconds, int.MaxValue);
        var sampledWidth = _mouth.Sample(mouthDeltaMilliseconds, _expressionState.MouthWidthMaximum, _expressionState.MouthWidthMinimum);
        var width = mouth >= MinimumMouthWidthOpenness ? sampledWidth : 1;
        ApplyTongueWidth?.Invoke(width);
        var encounterHighlights = _expressionState.EncounterHighlights;
        var highlightShimmer = encounterHighlights?.Enabled ?? CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);
        if (highlightShimmer)
            _highlightOffset = _highlight.Update(delta);

        var shimmer = highlightShimmer || encounterHighlights.HasValue ? _highlightOffset : 0;
        foreach (var (bone, kind) in _expressionBones)
        {
            if (kind == ExpressionBoneKind.Mouth)
            {
                var pose = _rig.GetBoneRest(bone);
                var scale = new Vector3(width, 1, 1);
                pose.Basis *= Basis.FromScale(scale);
                _rig.SetBonePose(bone, pose);
            }
            else if (kind == ExpressionBoneKind.Eye)
            {
                var pose = _rig.GetBoneRest(bone);
                var eyeScaleSelector = _expressionState.NarrowEyes ? 1 : 0;
                var scaledEyePose = CharacterConversationGaze.EyeExpressionScale(pose, eyeScaleSelector);
                _rig.SetBonePose(bone, scaledEyePose);
            }
            else
            {
                ApplyHighlightOffset(bone, shimmer);
            }
        }
    }

    internal void ApplyEyeGaze(double delta)
    {
        if (_gazeEnabled && _gaze is not null && TryTarget(out var eyeTarget))
        {
            BindEyes(_gaze);
            int rightEyeBoneIndex = _rightEye.Observation;
            int leftEyeBoneIndex = _leftEye.Observation;
            if (rightEyeBoneIndex >= 0 && leftEyeBoneIndex >= 0)
            {
                var anchor = Transform3D.Identity;
                if (_gazeCenter >= 0)
                {
                    var parentTransform = ParentBonePose(_gazeCenter);
                    var centerOrigin = _rig.GetBoneRest(_gazeCenter).Origin;
                    anchor = parentTransform * new Transform3D(Basis.Identity, centerOrigin);
                }

                eyeTarget = CharacterConversationGaze.ResolveTarget(_route.EyeTarget, eyeTarget, _eyeTargets, anchor, _resolveOtherFrame);
                var rightEyeRestPose = _rig.GetBoneRest(rightEyeBoneIndex);
                var rightParentPose = ParentBonePose(rightEyeBoneIndex);
                var leftEyeRestPose = _rig.GetBoneRest(leftEyeBoneIndex);
                var leftParentPose = ParentBonePose(leftEyeBoneIndex);
                var poses = _gaze.UpdateEyes(rightEyeRestPose, rightParentPose, leftEyeRestPose, leftParentPose, eyeTarget, delta, _expressionState.EyeOpenness);
                _rig.SetBonePose(rightEyeBoneIndex, poses.Right);
                _rig.SetBonePose(leftEyeBoneIndex, poses.Left);
                CopyEyeOrientation(_rightEye.Iris, poses.Right.Basis);
                CopyEyeOrientation(_leftEye.Iris, poses.Left.Basis);
            }
        }
    }

    private Transform3D ParentBonePose(int bone)
    {
        return _rig.GetBoneParent(bone) is var parentBoneIndex && parentBoneIndex >= 0 ? _rig.GetBoneGlobalPose(parentBoneIndex) : Transform3D.Identity;
    }

    private void BindEyes(CharacterConversationGaze gaze)
    {
        if (_rightEye.Name != gaze.RightEyeName)
            _rightEye = BindEye(gaze.RightEyeName);
        if (_leftEye.Name != gaze.LeftEyeName)
            _leftEye = BindEye(gaze.LeftEyeName);
    }

    private EyeBinding BindEye(string name)
    {
        return new(name, _rig.FindBone(name), _rig.FindBone(name.Replace("_N_kansoku", "_N_sisen", StringComparison.Ordinal)));
    }

    private void CopyEyeOrientation(int bone, Basis orientation)
    {
        // 5CB732..5CB7B9 copies the observation frame's 3x3 matrix into
        // its sibling sisen frame, which actually owns the iris hierarchy.
        if (bone < 0)
            return;

        var pose = _rig.GetBoneRest(bone);
        pose.Basis = orientation;
        _rig.SetBonePose(bone, pose);
    }

    private Vector3? OtherFrame(int frameCacheIndex)
    {
        return OtherCharacterFrame?.Invoke(frameCacheIndex) is { } world ? _model.ToLocal(world) : null;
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
        if (name.Length <= part.Length) return false;

        var suffix = part + name[^1];

        return name.EndsWith(suffix, StringComparison.Ordinal) && name[^1] is >= '0' and <= MaximumNumberedFrame;
    }
}
