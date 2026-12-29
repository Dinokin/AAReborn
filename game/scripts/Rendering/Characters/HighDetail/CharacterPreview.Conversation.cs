using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Formats.Original;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private const int EyeTargetFrame = 19;
    private const string EyeTargetBone = "AS00_N_megane";
    private const string PelvisTargetBone = "a01_J_Kokan_010";
    private readonly CharacterPreview? _conversationView;
    private Action<int, CharacterFaceExpression?>? _changeConversationPose;
    private bool _conversation;
    private CharacterFaceExpression? _conversationFace;
    private CharacterPhysics? _conversationPhysics;
    private GazeBone? _eyeGazeTarget;
    private Node3D? _gazeTargetModel;
    private List<GazeRigVersion>? _gazeTargetRigs;
    private bool _gazeTargetsDirty;
    private GazeBone? _pelvisGazeTarget;
    private CharacterPreview? _secondParticipant;
    private Action<Func<int, Vector3?>?>? _setGazeTarget;
    private AudioStreamPlayer? _voice;
    private VoiceMouth? _voiceMouth;

    internal NativeCharacter.WindTarget ConversationWindTarget => _conversationPhysics is not null && IsVisibleInTree() ? _conversationPhysics.WindTarget : default;

    internal bool ConversationCovered
    {
        get;
        set
        {
            field = value;
            UpdateConversationViewport();
        }
    }

    internal event Action? ConversationSurfaceChanged;

    private void UpdateConversationViewport()
    {
        if (_conversationView != null)
        {
            _conversationView.UpdateConversationViewport();

            return;
        }

        // The meeting map covers this viewport. Leave the actor visible so its animation still advances.
        if (ConversationCovered)
        {
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        }
        else if (_secondParticipant is { } second)
        {
            bool showFirst = ShowsActor;
            bool showSecond = second.ShowsActor;

            if (_model is { } model)
                model.Visible = showFirst;

            if (second._model is { } secondModel)
                secondModel.Visible = showSecond;

            // Either speaker can remain on screen alone. Composite their common viewport exactly once.
            Texture = showFirst ? _viewport.GetTexture() : null;
            second.Texture = !showFirst && showSecond ? _viewport.GetTexture() : null;
            _viewport.RenderTargetUpdateMode = showFirst || showSecond ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.Disabled;
        }
        // The dialogue can be drawn before the parent has ever sampled the close-up texture.
        else if (_conversation && PreviewAvailable)
        {
            _viewport.RenderTargetUpdateMode = IsVisibleInTree() ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.Disabled;
        }

        ConversationSurfaceChanged?.Invoke();
    }

    internal void SetConversationPose(int clip, CharacterFaceExpression? face)
    {
        if (!_conversation || _model is null)
            return;

        if (face.HasValue)
            _conversationFace = face;

        _changeConversationPose?.Invoke(clip, face);
    }

    internal static byte[]? ReadConversationCamera(int cameraPresetIndex, int speakerHeight, int listenerHeight)
    {
        if (OriginalConversationCamera.CameraFilename(cameraPresetIndex, speakerHeight, listenerHeight) is not { } name)
            return null;

        return Assets.Instance.ReadSharedMember("jg2p01_00_00", name, true) ?? Assets.Instance.ReadSharedRegisteredMember("jg2p01_", name);
    }

    internal void SetConversationCamera(byte[]? cameraBytes)
    {
        if (!_conversation || cameraBytes is null || IcfCamera.Read(cameraBytes) is not { } native)
            return;

        // 5B41E0: native row-vector Tz * RyRxRz * anchor. The conversation
        // camera's anchor starts as identity (4F2B80); these offsets are ICF data.
        var angles = new Vector3(native.Pitch, native.Yaw, native.Roll);
        var anchorPosition = new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ);
        float fov = Mathf.RadToDeg(native.Fov);
        var pose = new GameCameraPose(angles, anchorPosition, native.Distance, fov);
        _conversationResetCamera = pose;
        ApplyCameraPose(pose);
    }

    internal void SetConversationVoice(AudioStreamPlayer? voice, VoiceMouth? mouth = null)
    {
        _voice = voice;
        _voiceMouth = mouth;
        mouth?.Reset();
    }

    internal void PlaceConversationModel(float modelOffsetX, float yawDegrees)
    {
        if (_model is not { } model)
            return;

        CharacterPhysics physics = model.GetNode<CharacterPhysics>("CharacterPhysics");

        // Joint references must be created after moving the model into its conversation placement.
        physics.RebuildForPose(() =>
        {
            model.Position = new Vector3(modelOffsetX, 0, 0);
            model.RotationDegrees = new Vector3(0, yawDegrees, 0);
        });
    }

    internal void TurnConversationModel(float yawDegrees)
    {
        if (_model is not { } model)
            return;

        float modelOffsetX = model.Position.X;
        float yaw = model.RotationDegrees.Y + yawDegrees;
        PlaceConversationModel(modelOffsetX, yaw);
    }

    private void SetConversationPartner(CharacterPreview? partnerPreview)
    {
        _setGazeTarget?.Invoke(partnerPreview is null ? null : partnerPreview.ConversationTarget);
    }

    private Vector3? ConversationTarget(int frame)
    {
        if (_model is not { } model || !IsInstanceValid(model))
            return null;

        if (!ReferenceEquals(_gazeTargetModel, model))
            SetGazeTargetModel(model);
        else if (!_gazeTargetsDirty)
            foreach (GazeRigVersion rig in _gazeTargetRigs!)
            {
                if (rig.Rig.GetVersion() != rig.Version)
                {
                    _gazeTargetsDirty = true;

                    break;
                }
            }

        if (_gazeTargetsDirty)
            BindGazeTargets(model);

        GazeBone? target = frame == EyeTargetFrame ? _eyeGazeTarget : _pelvisGazeTarget;

        return target is { } bone ? model.ToGlobal(bone.Rig.GetBoneGlobalPose(bone.Index).Origin) : null;
    }

    private void SetGazeTargetModel(Node3D? model)
    {
        if (ReferenceEquals(_gazeTargetModel, model))
            return;

        if (_gazeTargetModel is { } previous && IsInstanceValid(previous))
            previous.ChildOrderChanged -= InvalidateGazeTargets;

        _gazeTargetModel = model;
        _gazeTargetRigs?.Clear();
        _eyeGazeTarget = null;
        _pelvisGazeTarget = null;
        _gazeTargetsDirty = true;

        if (model is not null)
            model.ChildOrderChanged += InvalidateGazeTargets;
    }

    private void InvalidateGazeTargets()
    {
        _gazeTargetsDirty = true;
    }

    private void BindGazeTargets(Node3D model)
    {
        List<GazeRigVersion> rigs = _gazeTargetRigs ??= [];
        rigs.Clear();
        _eyeGazeTarget = null;
        _pelvisGazeTarget = null;
        int childCount = model.GetChildCount();

        for (var child = 0; child < childCount; child++)
        {
            if (model.GetChild(child) is not CharacterSkeleton rig)
                continue;

            rigs.Add(new GazeRigVersion(rig, rig.GetVersion()));

            if (_eyeGazeTarget is null && rig.FindBone(EyeTargetBone) is var eye && eye >= 0)
                _eyeGazeTarget = new GazeBone(rig, eye);

            if (_pelvisGazeTarget is null && rig.FindBone(PelvisTargetBone) is var pelvis && pelvis >= 0)
                _pelvisGazeTarget = new GazeBone(rig, pelvis);

            if (_eyeGazeTarget is not null && _pelvisGazeTarget is not null)
                break;
        }

        _gazeTargetsDirty = false;
    }

    private readonly record struct GazeBone(CharacterSkeleton Rig, int Index);
    private readonly record struct GazeRigVersion(CharacterSkeleton Rig, ulong Version);
}