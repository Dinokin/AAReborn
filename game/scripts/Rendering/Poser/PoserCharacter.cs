using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserCharacter : Node3D
{
    // XA's reference pose supplies the joint spacing for motion retargeting. Apply the saved still after binding.
    private const int ReferenceClip = 0;
    internal readonly Dictionary<string, Transform3D> Adjustments = new(StringComparer.Ordinal);
    private Action<float, float, double> _animateFace = null!;
    private CharacterConversationAnimation _animation = null!;
    private PoserPose? _applied;
    private Action<CharacterFaceExpression, float?> _setFace = null!;
    private CharacterSkinLiquidState _skinLiquid = null!;
    internal CharacterModel.MotionRig SequenceRig { get; private set; } = null!;
    internal bool BodyDriven { get; set; }
    internal CharacterSkeleton Rig => SequenceRig.Body;
    internal ModelRuleTool JointTool { get; set; } = ModelRuleTool.Rotate;
    internal bool MirrorJoints { get; set; }

    internal string SelectedJoint { get; set; } = "a01_J_Neck_03";
    internal int LastClip { get; private set; }
    internal CreatorDocument Document { get; private init; } = null!;
    private ClothingPreviewState Clothing { get; set; }

    internal static PoserCharacter Create(CreatorDocument document, PoserItem item, CharacterLightingBinding lighting)
    {
        int previousStyle = document.StyleIndex;
        document.SelectStyle((uint)item.StyleIndex < document.StyleCount ? item.StyleIndex : 0);

        var actor = new PoserCharacter
        {
            Document = document
        };

        try
        {
            actor.Clothing = ResolveClothing(document, item.Outfit, item.Clothing);
            RosterMember member = document.ToMember(Path.GetFileName(item.Source));
            PoserPose pose = item.Pose;

            actor._skinLiquid = member.Liquid.Skin;

            var controls = new CharacterModel.CreatorPreviewBinding(null, ReferenceClip, null)
            {
                BindPhotoFace = setter => actor._setFace = setter,
                SequencePlayback = true
            };

            CharacterModel.BuildResult built = CharacterModel.Build(member, (int)item.Outfit, false, CharacterModel.WardrobePreviewMode.Poser, null, bindFaceAnimation: animate => actor._animateFace = animate, lighting: lighting, previewOutfit: CharacterModel.EncounterOutfit.ForPreview(actor.Clothing), creatorPreview: controls);
            actor.AddChild(built.Model);

            if (item.BodyEffects != default)
                actor.ApplyEffects(default, item.BodyEffects);

            actor.SequenceRig = built.MotionRig!;

            if (actor.SequenceRig.FaceAnimation is { } animation)
                animation.CachePoserExpressions = true;

            actor._animation = built.EditorAnimation ?? throw new InvalidDataException("The character's base pose animation is missing.");

            if (actor._setFace is null || actor._animateFace is null)
                throw new InvalidDataException("The character's face animation is missing.");

            actor.LastClip = built.LastEditorPoseNumber;

            if ((uint)pose.Clip > (uint)actor.LastClip)
                throw new InvalidDataException($"The card does not contain base pose {pose.Clip}.");

            actor._animation.PhotoJoints = actor.Adjustments;
            actor._animation.ProcessMode = ProcessModeEnum.Disabled;

            foreach (MeshInstance3D mesh in CharacterModel.Meshes(built.Model))
            {
                // Ordered color draws have their own instances. Keep the source out of the shared light lists from the start.
                if (mesh is OrderedCharacterMesh)
                    mesh.Layers = 0;

                // Keep the original unshaded mouth and tongue highlights under stage lights.
                if (CharacterModel.IsMouthLiquid(mesh))
                    continue;

                for (var index = 0; index < mesh.Mesh.GetSurfaceCount(); index++)
                {
                    Material surface = mesh.GetActiveMaterial(index);

                    if (surface is ShaderMaterial material)
                        CharacterStencil.EnableStageLighting(material);

                    if (OrderedCharacterMesh.Outline(surface) is { } outline)
                        CharacterStencil.EnableStageLighting(outline);
                }
            }

            return actor;
        }
        catch
        {
            document.SelectStyle(previousStyle);
            actor.Free();

            throw;
        }
    }

    internal void ApplyEffects(PoserBodyEffects previous, PoserBodyEffects effects)
    {
        if (Document.Gender != 1)
            return;

        if (previous.Coverage != effects.Coverage)
            _skinLiquid.SetBodyTier((byte)effects.Coverage);

        bool bloodChanged = previous.Blood != effects.Blood;
        bool mouthChanged = previous.MouthLiquid != effects.MouthLiquid;

        if (!bloodChanged && !mouthChanged)
            return;

        Node3D model = GetChild<Node3D>(0);

        if (bloodChanged)
            CharacterBodyVisibility.SetBloodVisible(model, effects.Blood);

        if (mouthChanged)
            CharacterModel.SetMouthLiquidVisible(model, effects.MouthLiquid);
    }

    internal PoserItem ResolveAppearance(PoserItem item) => item.StyleIndex == Document.StyleIndex && item.Clothing == Clothing
        ? item
        : item with
        {
            StyleIndex = Document.StyleIndex,
            Clothing = Clothing
        };

    private static ClothingPreviewState ResolveClothing(CreatorDocument document, WardrobeSlot outfit, ClothingPreviewState clothing)
    {
        if (clothing is ClothingPreviewState.Dressed or ClothingPreviewState.Naked)
            return clothing;

        foreach (CreatorCatalog.Choice choice in CreatorCatalog.ClothingStates(document, outfit))
        {
            if (choice.Id == (int)clothing)
                return clothing;
        }

        return ClothingPreviewState.Dressed;
    }

    internal Vector2 FrameRange(int clip) => _animation.PhotoFrameRange(clip);

    internal PoserPose PausePhysics(PoserPose pose)
    {
        var joints = new Dictionary<string, Transform3D>(pose.Joints, StringComparer.Ordinal);
        SequenceRig.Physics.Cloth?.CapturePose(joints);

        return pose with
        {
            PhysicsPaused = true,
            Joints = joints
        };
    }

    private void ApplySkirtJoints()
    {
        const int stackLimit = 64;
        Span<CharacterSkeleton.JointPose> joints = Adjustments.Count <= stackLimit ? stackalloc CharacterSkeleton.JointPose[Adjustments.Count] : new CharacterSkeleton.JointPose[Adjustments.Count];
        var count = 0;

        foreach ((string name, Transform3D offset) in Adjustments)
        {
            if (JoltGarment.IsSkirt(name) && Rig.FindBone(name) is >= 0 and var bone)
                joints[count++] = new CharacterSkeleton.JointPose(bone, offset);
        }

        Rig.ApplyOffsets(joints[..count]);
    }

    internal void RestorePose(PoserPose pose)
    {
        BodyDriven = false;
        Rig.ResetBonePoses();
        SequenceRig.Controller?.ApplyEditorGaze();
        _applied = null;
        Apply(pose);
    }

    internal void SetPlaybackPhysics(bool running)
    {
        SequenceRig.Physics.SetSimulationPaused(!running);

        if (SequenceRig.Physics.Cloth is { } cloth)
            cloth.Authored = false;
    }

    internal void Apply(PoserPose pose)
    {
        if (BodyDriven)
        {
            if (_applied?.Face != pose.Face)
                ApplySequenceFace(pose.Face);

            _applied = pose;

            return;
        }

        bool jointsChanged = _applied?.Joints != pose.Joints;

        if (jointsChanged)
            SetAdjustments(pose);

        bool startSimulation = !pose.PhysicsPaused && _applied is null;
        bool pausing = pose.PhysicsPaused && _applied is { PhysicsPaused: false };
        bool resuming = !pose.PhysicsPaused && (_applied is { PhysicsPaused: true } || startSimulation);

        if (_applied?.PhysicsPaused != pose.PhysicsPaused)
        {
            SequenceRig.Physics.SetSimulationPaused(pose.PhysicsPaused);

            if (SequenceRig.Physics.Cloth is { } cloth)
                cloth.Authored = pose.PhysicsPaused;
        }

        if (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame || startSimulation)
            _animation.SelectClip(pose.Clip, true, pose.Frame);
        else if (jointsChanged && !pausing)
            _animation.RefreshPose(true);

        if ((pose.PhysicsPaused || resuming) && Adjustments.Count != 0)
            ApplySkirtJoints();

        if (!pose.PhysicsPaused && (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame))
            SequenceRig.Physics.Cloth?.Refit();

        if (_applied?.Face != pose.Face)
            SelectFace(pose.Face);

        _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
        _applied = pose;
    }

    private void SelectFace(PhotoFaceSettings face)
    {
        _setFace(face.Expression with
        {
            PhotoRightEye = face.RightEye
        }, face.Tongue);
    }

    internal void SelectEncounterFace(CharacterFaceExpression expression)
    {
        _setFace(expression, null);
    }

    internal void ApplySequenceFace(PhotoFaceSettings face)
    {
        SelectFace(face);
        _animateFace(face.LeftEye, face.Mouth, 0);
    }

    private void SetAdjustments(PoserPose pose)
    {
        Adjustments.Clear();

        foreach ((string bone, Transform3D transform) in pose.Joints)
            Adjustments.Add(bone, transform);
    }

    internal void ApplyStillBody(PoserPose pose)
    {
        Rig.ResetBonePoses();
        SetAdjustments(pose);
        _animation.SelectClip(pose.Clip, true, pose.Frame);

        if (pose.PhysicsPaused && Adjustments.Count != 0)
            ApplySkirtJoints();
    }

    internal void PreviewJoints()
    {
        _animation.RefreshPose(true);

        if (_applied?.PhysicsPaused == true)
            ApplySkirtJoints();

        if (_applied is { } pose)
            _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
    }
}