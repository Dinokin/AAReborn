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
    private const int CameraTrackingSlot = 2;
    private bool _gazeEnabled = true;
    private readonly Node3D _model;
    private readonly Skeleton3D _rig;
    private readonly Skeleton3D _body;
    private readonly CharacterConversationGaze? _gaze;
    private readonly OriginalGazeRouting? _routing;
    private readonly CharacterGazeFormat.LookTargets _eyeTargets;
    private readonly CharacterGazeFormat.LookTargets _neckTargets;
    private OriginalGazeRouting.Row _route;
    private readonly CharacterFaceEffects _effects;
    private readonly MeshInstance3D[] _meshes;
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
        _body = body;
        _meshes = meshes.ToArray();
        _effects = new CharacterFaceEffects(_meshes);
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
            _route = _gaze.SelectSelection(_routing, expressionState.Gaze, true, expressionState.EyeOpenness);

        RefreshVisuals();
    }

    internal void RefreshVisuals()
    {
        _effects.Retarget(_meshes);
        var blushIntensity = _expressionState.Blush;
        var blushLineIntensity = _expressionState.BlushLines;
        var tearMode = (CharacterFaceEffects.TearMode)_expressionState.TearMode == CharacterFaceEffects.TearMode.None && _expressionState.Tears ? (int)CharacterFaceEffects.TearMode.Tears : _expressionState.TearMode;
        ModuleVisuals?.Observe(ModuleFacePart.Tears, tearMode != (int)CharacterFaceEffects.TearMode.None);
        if (ModuleVisuals?.Override(ModuleFacePart.Tears) is { } shown)
            tearMode = shown ? (int)CharacterFaceEffects.TearMode.Tears : (int)CharacterFaceEffects.TearMode.None;

        _effects.Apply(blushIntensity, blushLineIntensity, tearMode);
        ModuleVisuals?.Observe(ModuleFacePart.Highlights, _expressionState.EyeHighlights);
        foreach (var mesh in _meshes)
            if (mesh.Name.ToString().Contains("_O_mehi", StringComparison.Ordinal))
                mesh.Visible = ModuleVisuals?.Override(ModuleFacePart.Highlights) ?? _expressionState.EyeHighlights;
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

        return;

        void ResetEye(string name)
        {
            var bone = _rig.FindBone(name);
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

    internal void ApplyEditorExpression(float eyes, float mouth, CharacterFaceAnimation? animation, double delta)
    {
        animation?.Apply(eyes, mouth);
        var brow = _rig.FindBone(CharacterAppearanceMotion.BrowBone);
        if (brow >= 0 && animation is not null)
        {
            var rest = _rig.GetBoneRest(brow);
            var pose = animation.GetBrowPose(eyes, rest);
            _rig.SetBonePose(brow, pose);
        }

        ApplyEyeGaze(delta);
    }

    internal bool ConstrainNeck(Dictionary<string, Transform3D> locals, Dictionary<string, Transform3D> frames, double delta)
    {
        if (!_gazeEnabled || _gaze is null || !TryTarget(out var neckTarget))
            return false;

        var bone = _body.FindBone(_gaze.NeckName);
        if (bone < 0 || !frames.TryGetValue(_gaze.NeckName, out var global))
            return false;

        var parentBoneIndex = _body.GetBoneParent(bone);
        var parentGlobal = Transform3D.Identity;
        if (parentBoneIndex >= 0)
        {
            var parentName = _body.GetBoneName(parentBoneIndex);
            var parentPose = _body.GetBoneGlobalPose(parentBoneIndex);
            parentGlobal = frames.GetValueOrDefault(parentName, parentPose);
        }

        var authored = parentGlobal.AffineInverse() * global;
        var anchor = frames.GetValueOrDefault("a01_J_Spin_020", Transform3D.Identity);
        neckTarget = CharacterConversationGaze.ResolveTarget(_route.NeckTarget, neckTarget, _neckTargets, anchor, OtherFrame);
        locals[_gaze.NeckName] = _gaze.UpdateNeck(authored, parentGlobal, neckTarget, delta);

        return true;
    }

    internal void Apply(float eyes, float mouth, double delta, CharacterFaceAnimation? animation, float eyeBlend = 1, float mouthBlend = 1, float browBlend = 1)
    {
        animation?.Apply(eyes, mouth, eyeBlend, mouthBlend, browBlend);
        var brow = _rig.FindBone(CharacterAppearanceMotion.BrowBone);
        if (brow >= 0 && animation is not null)
        {
            var browRestPose = _rig.GetBoneRest(brow);
            var browPose = animation.GetBrowPose(eyes, browRestPose);
            _rig.SetBonePose(brow, browPose);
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
        for (var bone = 0; bone < _rig.GetBoneCount(); bone++)
        {
            var name = _rig.GetBoneName(bone);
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
                var eyeScaleSelector = _expressionState.NarrowEyes ? 1 : 0;
                var scaledEyePose = CharacterConversationGaze.EyeExpressionScale(pose, eyeScaleSelector);
                _rig.SetBonePose(bone, scaledEyePose);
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
                var boneCount = _rig.GetBoneCount();
                var center = Enumerable.Range(0, boneCount).FirstOrDefault(bone => _rig.GetBoneName(bone).ToString().EndsWith("_J_meC", StringComparison.Ordinal), NoBone);
                var anchor = Transform3D.Identity;
                if (center >= 0)
                {
                    var parentTransform = ParentBonePose(center);
                    var centerOrigin = _rig.GetBoneRest(center).Origin;
                    anchor = parentTransform * new Transform3D(Basis.Identity, centerOrigin);
                }

                eyeTarget = CharacterConversationGaze.ResolveTarget(_route.EyeTarget, eyeTarget, _eyeTargets, anchor, OtherFrame);
                var rightEyeRestPose = _rig.GetBoneRest(rightEyeBoneIndex);
                var rightParentPose = ParentBonePose(rightEyeBoneIndex);
                var leftEyeRestPose = _rig.GetBoneRest(leftEyeBoneIndex);
                var leftParentPose = ParentBonePose(leftEyeBoneIndex);
                var poses = _gaze.UpdateEyes(rightEyeRestPose, rightParentPose, leftEyeRestPose, leftParentPose, eyeTarget, delta, _expressionState.EyeOpenness);
                _rig.SetBonePose(rightEyeBoneIndex, poses.Right);
                _rig.SetBonePose(leftEyeBoneIndex, poses.Left);
                CopyEyeOrientation(_gaze.RightEyeName, poses.Right.Basis);
                CopyEyeOrientation(_gaze.LeftEyeName, poses.Left.Basis);
            }
        }
    }

    private Transform3D ParentBonePose(int bone)
    {
        return _rig.GetBoneParent(bone) is var parentBoneIndex && parentBoneIndex >= 0 ? _rig.GetBoneGlobalPose(parentBoneIndex) : Transform3D.Identity;
    }

    private void CopyEyeOrientation(string observationFrame, Basis orientation)
    {
        // 5CB732..5CB7B9 copies the observation frame's 3x3 matrix into
        // its sibling sisen frame, which actually owns the iris hierarchy.
        var irisFrameName = observationFrame.Replace("_N_kansoku", "_N_sisen", StringComparison.Ordinal);
        var bone = _rig.FindBone(irisFrameName);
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
