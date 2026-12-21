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
    private const int NoBone = -1;
    private const char MaximumNumberedFrame = '3';
    private readonly CharacterSkeleton _body;
    private readonly CharacterFaceEffects _effects;
    private readonly CharacterGazeFormat.LookTargets _eyeTargets;
    private readonly CharacterConversationGaze? _gaze;
    private readonly EyeHighlightShimmer _highlight = new();
    private readonly Node3D _model;
    private readonly ulong _modelId;
    private readonly CharacterMouthVariation _mouth = new();
    private readonly CharacterGazeFormat.LookTargets _neckTargets;
    private readonly Func<int, Vector3?> _resolveOtherFrame;
    private readonly CharacterSkeleton _rig;
    private readonly OriginalGazeRouting? _routing;
    private int _browBone;
    private Vector2 _editorGazeDegrees;
    private CharacterFaceExpression _expressionState = new(0, MaximumInitialEyeOpenness, 0, 0, false);
    private ulong _faceVersion = ulong.MaxValue;
    private int _gazeCenter = NoBone;
    private bool _gazeEnabled = true;
    private float _highlightOffset;
    private EyeBinding _leftEye = new("", NoBone, NoBone);
    private int _neckBone;
    private int _neckParent;
    private string _neckParentName = "";
    private ulong _neckRigVersion = ulong.MaxValue;
    private EyeBinding _rightEye = new("", NoBone, NoBone);
    private OriginalGazeRouting.Row _route;

    internal CharacterConversationFace(Node3D model, CharacterSkeleton rig, CharacterSkeleton body, IEnumerable<MeshInstance3D> meshes, CharacterConversationGaze? gaze, OriginalGazeRouting? routing, CharacterGazeFormat.LookTargets eyeTargets, CharacterGazeFormat.LookTargets neckTargets)
    {
        _model = model;
        _modelId = model.GetInstanceId();
        _rig = rig;
        RefreshBindings();
        _body = body;
        _resolveOtherFrame = OtherFrame;
        _effects = new CharacterFaceEffects(meshes);
        _gaze = gaze;
        _routing = routing;
        _eyeTargets = eyeTargets;
        _neckTargets = neckTargets;
    }

    internal Func<int, Vector3?>? OtherCharacterFrame { get; set; }
    internal Action<float>? ApplyTongueWidth { get; set; }
    internal CharacterModuleVisuals? ModuleVisuals { get; init; }

    private NativeFace.Eyes Eyes => new(_rightEye.Observation, _rightEye.Iris, _leftEye.Observation, _leftEye.Iris);

    internal bool TracksGaze => _gazeEnabled && _gaze is not null;

    private void RefreshBindings()
    {
        if (_faceVersion == _rig.GetVersion())
            return;

        _faceVersion = _rig.GetVersion();
        _gazeCenter = NoBone;
        _rightEye = new EyeBinding("", NoBone, NoBone);
        _leftEye = new EyeBinding("", NoBone, NoBone);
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

        BindExpressions(CollectionsMarshal.AsSpan(bindings));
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
        float blushIntensity = _expressionState.Blush;
        float blushLineIntensity = _expressionState.BlushLines;
        int tearMode = (CharacterFaceEffects.TearMode)_expressionState.TearMode == CharacterFaceEffects.TearMode.None && _expressionState.Tears ? (int)CharacterFaceEffects.TearMode.Tears : _expressionState.TearMode;
        ModuleVisuals?.Observe(ModuleFacePart.Tears, tearMode != (int)CharacterFaceEffects.TearMode.None);

        if (ModuleVisuals?.Override(ModuleFacePart.Tears) is { } shown)
            tearMode = shown ? (int)CharacterFaceEffects.TearMode.Tears : (int)CharacterFaceEffects.TearMode.None;

        ModuleVisuals?.Observe(ModuleFacePart.Highlights, _expressionState.EyeHighlights);
        bool highlights = ModuleVisuals?.Override(ModuleFacePart.Highlights) ?? _expressionState.EyeHighlights;

        _effects.Apply(blushIntensity, blushLineIntensity, tearMode, highlights);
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

    internal unsafe void ApplyEditorGaze()
    {
        RefreshBindings();
        NativeFace.Runtime->ApplyEyes(_rig.Handle, Eyes, _editorGazeDegrees);
    }

    internal void SelectCardEyes(CharacterFaceExpression expression)
    {
        _expressionState = expression;
        _gaze?.SelectCardEyes();
    }

    internal void SampleShimmer(bool enabled, double seconds)
    {
        if (!enabled && _highlightOffset == 0)
            return;

        _highlightOffset = _highlight.Apply(seconds, _rig.Handle, enabled ? NativeFace.HighlightMode.Seek : NativeFace.HighlightMode.Clear);
    }

    internal void ApplyEditorExpression(float eyes, float mouth, CharacterFaceAnimation? animation, double delta)
    {
        RefreshBindings();
        animation?.Apply(eyes, mouth, _rig.Handle, _browBone);
        ApplyEyeGaze(delta);
        bool shimmer = CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);

        if (shimmer || _highlightOffset != 0)
            _highlightOffset = _highlight.Apply(delta, _rig.Handle, shimmer ? NativeFace.HighlightMode.Advance : NativeFace.HighlightMode.Clear);
    }

    private unsafe void BindExpressions(ReadOnlySpan<ExpressionBone> bindings)
    {
        fixed (ExpressionBone* input = bindings)
        {
            _rig.Send(CharacterSkeleton.Command.BindExpressions, bindings.Length, input);
        }
    }

    internal bool ConstrainNeck(CharacterModel.ConversationPose pose, in NativeAnimation.View view, ref NativePlayback.ConversationState presentation)
    {
        if (!_gazeEnabled || _gaze is null)
            return false;

        ulong version = _body.GetVersion();

        if (_neckRigVersion != version)
        {
            _neckBone = _body.FindBone(_gaze.NeckName);
            _neckParent = _neckBone < 0 ? NoBone : _body.GetBoneParent(_neckBone);

            if (_neckParent >= 0)
                _neckParentName = _body.GetBoneName(_neckParent);

            _neckRigVersion = version;
        }

        int neck = pose.Index(_gaze.NeckName);

        if (_neckBone < 0 || neck < 0)
            return false;

        int parent = _neckParent < 0 ? NoBone : pose.Index(_neckParentName);
        int anchor = CharacterConversationGaze.UsesAnchor(_route.NeckTarget) ? pose.Index("a01_J_Spin_020") : NoBone;

        var binding = new NativeAnimation.Neck
        {
            Index = neck,
            Parent = parent,
            ParentBone = _neckParent,
            Anchor = anchor,
            WriteNeck = pose.CanOverride(_gaze.NeckName) ? 1 : 0
        };

        var aim = new CharacterConversationGaze.Aim(_route.NeckTarget, _neckTargets, _resolveOtherFrame);
        _gaze.UpdateNeck(pose, view, ref presentation, new CharacterConversationGaze.NeckBinding(binding, aim));

        return true;
    }

    internal void Apply(ref CharacterExpressionTransition transition, in NativeFace.FaceTick tick, CharacterFaceAnimation? animation)
    {
        RefreshBindings();

        if (animation is null)
            transition.Advance(tick.Delta, tick.Timing);
        else
            animation.Advance(ref transition, tick, _rig.Handle, _browBone);

        ApplyEyeGaze(tick.Delta);
        EncounterHighlightMotion? encounterHighlights = _expressionState.EncounterHighlights;
        bool shimmer = encounterHighlights?.Enabled ?? CharacterFaceEffects.HighlightShimmer(_expressionState.TearMode);

        var input = new NativeFace.ExpressionInput
        {
            Rig = _rig.Handle,
            Limits = new NativeFace.Width(_expressionState.MouthWidthMaximum, _expressionState.MouthWidthMinimum, transition.MouthSample),
            EyeScale = _expressionState.NarrowEyes ? CharacterConversationGaze.NarrowEyeScale : 1,
            Highlight = _highlightOffset,
            Mode = shimmer ? NativeFace.HighlightMode.Advance : encounterHighlights.HasValue ? NativeFace.HighlightMode.Hold : NativeFace.HighlightMode.Clear
        };

        float width = _mouth.Apply(tick.Delta, ref _highlight.State, ref input);
        _highlightOffset = input.Highlight;
        ApplyTongueWidth?.Invoke(width);
    }

    internal void ApplyEyeGaze(double delta)
    {
        RefreshBindings();

        if (_gazeEnabled && _gaze is not null)
        {
            BindEyes(_gaze);

            if (_rightEye.Observation < 0 || _leftEye.Observation < 0)
                return;

            var aim = new CharacterConversationGaze.Aim(_route.EyeTarget, _eyeTargets, _resolveOtherFrame);
            _gaze.UpdateEyes(new NativeFace.EyeRig(_rig.Handle, _modelId, Eyes, _gazeCenter), aim, delta, _expressionState.EyeOpenness);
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

        return new EyeBinding(name, observation, iris);
    }

    private Vector3? OtherFrame(int frameCacheIndex) => OtherCharacterFrame?.Invoke(frameCacheIndex) is { } world ? _model.ToLocal(world) : null;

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
    private readonly record struct EyeBinding(string Name, int Observation, int Iris);
}