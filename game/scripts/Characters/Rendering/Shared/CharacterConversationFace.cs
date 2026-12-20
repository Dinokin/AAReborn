using System.Runtime.InteropServices;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

// The face remains on its original joint hierarchy. Effects therefore share the
// same authored/card-adjusted frame transforms as the face, rather than floating
// over a baked portrait when the eyes or head move.
internal sealed class CharacterConversationFace
{
    private const int TearModeCount = 4;
    private const int MaximumInitialEyeOpenness = 9;
    private const int EyeJointCount = 4;
    private const int NoBone = -1;
    private const char MaximumNumberedFrame = '3';
    private readonly CharacterSkeleton _body;
    private readonly CharacterFaceEffects _effects;
    private readonly CharacterGazeFormat.LookTargets _eyeTargets;
    private readonly CharacterConversationGaze? _gaze;
    private readonly EyeHighlightShimmer _highlight = new();
    private readonly MeshInstance3D[] _highlightMeshes;
    private readonly Node3D _model;
    private readonly CharacterMouthVariation _mouth = new();
    private readonly CharacterGazeFormat.LookTargets _neckTargets;
    private readonly Func<int, Vector3?> _resolveOtherFrame;
    private readonly CharacterSkeleton _rig;
    private readonly OriginalGazeRouting? _routing;
    private int _browBone;
    private Transform3D _browRest;
    private Vector3 _centerOrigin;
    private Vector2 _editorGazeDegrees;
    private CharacterFaceExpression _expressionState = new(0, MaximumInitialEyeOpenness, 0, 0, false);
    private ulong _faceVersion = ulong.MaxValue;
    private int _gazeCenter = NoBone;
    private bool _gazeEnabled = true;
    private float _highlightOffset;
    private EyeBinding _leftEye = new("", NoBone, NoBone, default, default);
    private int _neckBone;
    private int _neckParent;
    private string _neckParentName = "";
    private ulong _neckRigVersion = ulong.MaxValue;
    private EyeBinding _rightEye = new("", NoBone, NoBone, default, default);
    private OriginalGazeRouting.Row _route;

    internal CharacterConversationFace(Node3D model, CharacterSkeleton rig, CharacterSkeleton body, IEnumerable<MeshInstance3D> meshes, CharacterConversationGaze? gaze, OriginalGazeRouting? routing, CharacterGazeFormat.LookTargets eyeTargets, CharacterGazeFormat.LookTargets neckTargets)
    {
        _model = model;
        _rig = rig;
        RefreshBindings();
        _body = body;
        _resolveOtherFrame = OtherFrame;
        MeshInstance3D[] faceMeshes = meshes.ToArray();
        _effects = new CharacterFaceEffects(faceMeshes);
        _highlightMeshes = Array.FindAll(faceMeshes, IsHighlight);
        _gaze = gaze;
        _routing = routing;
        _eyeTargets = eyeTargets;
        _neckTargets = neckTargets;
    }

    internal Func<int, Vector3?>? OtherCharacterFrame { get; set; }
    internal Action<float>? ApplyTongueWidth { get; set; }
    internal CharacterModuleVisuals? ModuleVisuals { get; init; }

    private static bool IsHighlight(MeshInstance3D mesh) => mesh.Name.ToString().Contains("_O_mehi", StringComparison.Ordinal);

    private void RefreshBindings()
    {
        if (_faceVersion == _rig.GetVersion())
            return;

        _faceVersion = _rig.GetVersion();
        _gazeCenter = NoBone;
        _rightEye = new EyeBinding("", NoBone, NoBone, default, default);
        _leftEye = new EyeBinding("", NoBone, NoBone, default, default);
        List<ExpressionBone> bindings = [];
        _browBone = _rig.FindBone(CharacterAppearanceMotion.BrowBone);

        for (int index = 0, count = _rig.GetBoneCount(); index < count; index++)
        {
            string name = _rig.GetBoneName(index);

            if (name.EndsWith("_N_kansokuR", StringComparison.Ordinal))
                _rightEye = BindEye(name);
            else if (name.EndsWith("_N_kansokuL", StringComparison.Ordinal))
                _leftEye = BindEye(name);

            if (_gazeCenter == NoBone && name.EndsWith("_J_meC", StringComparison.Ordinal))
                _gazeCenter = index;

            if (name.EndsWith("_J_sita00", StringComparison.Ordinal) || name.EndsWith("_J_kuti", StringComparison.Ordinal))
                bindings.Add(new ExpressionBone(index, ExpressionBoneKind.Mouth));
            else if (IsNumbered(name, "_O_meL") || IsNumbered(name, "_O_meR"))
                bindings.Add(new ExpressionBone(index, ExpressionBoneKind.Eye));
            else if (IsNumbered(name, "_O_mehiL") || IsNumbered(name, "_O_mehiR"))
                bindings.Add(new ExpressionBone(index, ExpressionBoneKind.Highlight));
        }

        _browRest = _browBone < 0 ? default : _rig.GetBoneRest(_browBone);
        _centerOrigin = _gazeCenter < 0 ? default : _rig.GetBoneRest(_gazeCenter).Origin;
        BindExpressions(CollectionsMarshal.AsSpan(bindings));
    }

    internal void Select(CharacterFaceExpression expressionState)
    {
        // 472290 skips both setters for out-of-range values (one installed
        // line uses 5); it does not clear an effect left by the previous line.
        if ((uint)expressionState.TearMode >= TearModeCount)
            expressionState = expressionState with { TearMode = _expressionState.TearMode };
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
        float blushIntensity = _expressionState.Blush;
        float blushLineIntensity = _expressionState.BlushLines;
        int tearMode = (CharacterFaceEffects.TearMode)_expressionState.TearMode == CharacterFaceEffects.TearMode.None && _expressionState.Tears ? (int)CharacterFaceEffects.TearMode.Tears : _expressionState.TearMode;
        ModuleVisuals?.Observe(ModuleFacePart.Tears, tearMode != (int)CharacterFaceEffects.TearMode.None);

        if (ModuleVisuals?.Override(ModuleFacePart.Tears) is { } shown)
            tearMode = shown ? (int)CharacterFaceEffects.TearMode.Tears : (int)CharacterFaceEffects.TearMode.None;

        _effects.Apply(blushIntensity, blushLineIntensity, tearMode);
        ModuleVisuals?.Observe(ModuleFacePart.Highlights, _expressionState.EyeHighlights);
        bool highlights = ModuleVisuals?.Override(ModuleFacePart.Highlights) ?? _expressionState.EyeHighlights;

        foreach (MeshInstance3D mesh in _highlightMeshes)
            mesh.Visible = highlights;
    }

    internal void DisableEditorCameraTracking()
    {
        _gazeEnabled = false;
        _route = default;
        RefreshBindings();

        if (_gaze is not null)
            BindEyes(_gaze);

        ApplyEditorGaze();
    }

    internal void SetEditorGaze(Vector2 degrees)
    {
        _editorGazeDegrees = degrees;
        ApplyEditorGaze();
    }

    internal void ApplyEditorGaze()
    {
        RefreshBindings();
        Span<CharacterSkeleton.JointPose> poses = stackalloc CharacterSkeleton.JointPose[EyeJointCount];
        var count = 0;
        RotateEye(_rightEye, poses, ref count);
        RotateEye(_leftEye, poses, ref count);
        _rig.SetBonePoses(poses[..count]);
    }

    private unsafe void RotateEye(in EyeBinding eye, Span<CharacterSkeleton.JointPose> poses, ref int count)
    {
        if (eye.Observation < 0)
            return;

        Transform3D pose = eye.Rest;
        NativeFace.Runtime->Editor(ref pose, _editorGazeDegrees);
        poses[count++] = new CharacterSkeleton.JointPose(eye.Observation, pose);
        CopyEyeOrientation(eye, pose.Basis, poses, ref count);
    }

    internal void SelectCardEyes(CharacterFaceExpression expression)
    {
        _expressionState = expression;
        _gaze?.SelectCardEyes();
    }

    internal unsafe void SampleShimmer(bool enabled, double seconds)
    {
        if (!enabled && _highlightOffset == 0)
            return;

        // Start halfway through the native 50 ms stroke, with the phase derived from the playhead.
        const int stroke = 50;
        int elapsed = (int)(seconds % .1 * 1000) + stroke / 2;
        var state = new NativeFace.Shimmer { Clock = (uint)(elapsed % stroke), Phase = elapsed / stroke % 2 };
        _highlightOffset = enabled ? NativeFace.Runtime->UpdateShimmer(ref state, 0) : 0;
        ApplyExpressionBones(new Expression(1, _highlightOffset, 1, 1));
    }

    internal void ApplyEditorExpression(float eyes, float mouth, CharacterFaceAnimation? animation, double delta)
    {
        animation?.Apply(eyes, mouth);
        RefreshBindings();

        if (_browBone >= 0 && animation is not null)
        {
            Transform3D pose = animation.GetBrowPose(animation.PhotoRightEye.HasValue ? CharacterFaceAnimation.OpennessCap : eyes, _browRest);
            _rig.SetBonePose(_browBone, pose);
        }

        ApplyEyeGaze(delta);
        bool shimmer = CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);

        if (shimmer || _highlightOffset != 0)
        {
            _highlightOffset = shimmer ? _highlight.Update(delta) : 0;
            ApplyExpressionBones(new Expression(1, _highlightOffset, 1, 1));
        }
    }

    private unsafe void BindExpressions(ReadOnlySpan<ExpressionBone> bindings)
    {
        fixed (ExpressionBone* input = bindings)
        {
            _rig.Send(CharacterSkeleton.Command.BindExpressions, bindings.Length, input);
        }
    }

    private unsafe void ApplyExpressionBones(Expression expression)
    {
        _rig.Send(CharacterSkeleton.Command.Expression, fields: &expression);
    }

    internal void ConstrainNeck(CharacterModel.ConversationPose pose, double delta)
    {
        if (!_gazeEnabled || _gaze is null || !TryTarget(out Vector3 neckTarget))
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

        Transform3D parentGlobal = _neckParent < 0 ? Transform3D.Identity : pose.Frame(_neckParentName) ?? _body.GetBoneGlobalPose(_neckParent);
        Transform3D anchor = pose.Frame("a01_J_Spin_020") ?? Transform3D.Identity;
        neckTarget = CharacterConversationGaze.ResolveTarget(_route.NeckTarget, neckTarget, new CharacterConversationGaze.TargetAnchor(_neckTargets, anchor, default), _resolveOtherFrame);
        pose.SetLocal(_gaze.NeckName, _gaze.UpdateNeck(global, parentGlobal, neckTarget, delta));
    }

    internal void Apply(float eyes, float mouth, double delta, CharacterFaceAnimation? animation, float eyeBlend = 1, float mouthBlend = 1, float browBlend = 1)
    {
        animation?.Apply(eyes, mouth, eyeBlend, mouthBlend, browBlend);
        RefreshBindings();

        if (_browBone >= 0 && animation is not null)
        {
            Transform3D browPose = animation.GetBrowPose(eyes, _browRest);
            _rig.SetBonePose(_browBone, browPose);
        }

        ApplyEyeGaze(delta);

        float width = _mouth.Sample(delta, _expressionState.MouthWidthMaximum, _expressionState.MouthWidthMinimum, mouth);
        ApplyTongueWidth?.Invoke(width);
        EncounterHighlightMotion? encounterHighlights = _expressionState.EncounterHighlights;
        bool highlightShimmer = encounterHighlights?.Enabled ?? CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);

        if (highlightShimmer)
            _highlightOffset = _highlight.Update(delta);

        float shimmer = highlightShimmer || encounterHighlights.HasValue ? _highlightOffset : 0;
        ApplyExpressionBones(new Expression(width, shimmer, _expressionState.NarrowEyes ? CharacterConversationGaze.NarrowEyeScale : 1, 0));
    }

    internal void ApplyEyeGaze(double delta)
    {
        RefreshBindings();

        if (_gazeEnabled && _gaze is not null && TryTarget(out Vector3 eyeTarget))
        {
            BindEyes(_gaze);
            int rightEyeBoneIndex = _rightEye.Observation;
            int leftEyeBoneIndex = _leftEye.Observation;

            if (rightEyeBoneIndex >= 0 && leftEyeBoneIndex >= 0)
            {
                Span<CharacterSkeleton.JointPose> parents = [new(_gazeCenter, default), new(rightEyeBoneIndex, default), new(leftEyeBoneIndex, default)];
                _rig.ReadParents(parents);
                var anchor = new CharacterConversationGaze.TargetAnchor(_eyeTargets, parents[0].Local, _centerOrigin);
                eyeTarget = CharacterConversationGaze.ResolveTarget(_route.EyeTarget, eyeTarget, anchor, _resolveOtherFrame);
                CharacterConversationGaze.EyePoses poses = _gaze.UpdateEyes(new CharacterConversationGaze.EyeFrames(_rightEye.Rest, parents[1].Local, _leftEye.Rest, parents[2].Local), eyeTarget, delta, _expressionState.EyeOpenness);
                Span<CharacterSkeleton.JointPose> changes = stackalloc CharacterSkeleton.JointPose[EyeJointCount];
                var count = 0;
                changes[count++] = new CharacterSkeleton.JointPose(rightEyeBoneIndex, poses.Right);
                changes[count++] = new CharacterSkeleton.JointPose(leftEyeBoneIndex, poses.Left);
                CopyEyeOrientation(_rightEye, poses.Right.Basis, changes, ref count);
                CopyEyeOrientation(_leftEye, poses.Left.Basis, changes, ref count);
                _rig.SetBonePoses(changes[..count]);
            }
        }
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
        int observation = _rig.FindBone(name);
        int iris = _rig.FindBone(name.Replace("_N_kansoku", "_N_sisen", StringComparison.Ordinal));

        return new EyeBinding(name, observation, iris, observation < 0 ? default : _rig.GetBoneRest(observation), iris < 0 ? default : _rig.GetBoneRest(iris));
    }

    private static void CopyEyeOrientation(in EyeBinding eye, Basis orientation, Span<CharacterSkeleton.JointPose> poses, ref int count)
    {
        // 5CB732..5CB7B9 copies the observation frame's 3x3 matrix into
        // its sibling sisen frame, which actually owns the iris hierarchy.
        if (eye.Iris < 0)
            return;

        Transform3D pose = eye.IrisRest;
        pose.Basis = orientation;
        poses[count++] = new CharacterSkeleton.JointPose(eye.Iris, pose);
    }

    private Vector3? OtherFrame(int frameCacheIndex) => OtherCharacterFrame?.Invoke(frameCacheIndex) is { } world ? _model.ToLocal(world) : null;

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
            return false;

        string suffix = part + name[^1];

        return name.EndsWith(suffix, StringComparison.Ordinal) && name[^1] is >= '0' and <= MaximumNumberedFrame;
    }

    private enum ExpressionBoneKind
    {
        Mouth = 0,
        Eye = 1,
        Highlight = 2
    }

    private readonly record struct ExpressionBone(int Index, ExpressionBoneKind Kind);
    private readonly record struct Expression(float Width, float HighlightOffset, float EyeScale, int HighlightsOnly);
    private readonly record struct EyeBinding(string Name, int Observation, int Iris, Transform3D Rest, Transform3D IrisRest);
}