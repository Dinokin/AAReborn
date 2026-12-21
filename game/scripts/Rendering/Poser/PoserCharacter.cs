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
    internal readonly Dictionary<string, Transform3D> Adjustments = new(StringComparer.Ordinal);
    private Action<float, float, double> _animateFace = null!;
    private CharacterConversationAnimation _animation = null!;
    private PoserPose? _applied;
    private CharacterPhysics _physics = null!;
    private Action<CharacterFaceExpression, float?> _setFace = null!;
    internal CharacterModel.MotionRig SequenceRig { get; private set; } = null!;
    internal CharacterModel.MotionRig? MotionRig { get; private set; }
    internal CharacterSkeleton Rig { get; private set; } = null!;
    internal ModelRuleTool JointTool { get; set; } = ModelRuleTool.Rotate;
    internal bool MirrorJoints { get; set; }

    internal string SelectedJoint { get; set; } = "a01_J_Neck_03";
    internal int LastClip { get; private set; }
    internal CreatorDocument Document { get; private init; } = null!;
    private ClothingPreviewState Clothing { get; set; }

    internal static PoserCharacter Create(CreatorDocument document, PoserItem item, CharacterLightingBinding lighting, bool performer = false)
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

            var controls = new CharacterModel.CreatorPreviewBinding(null, pose.Clip, null)
            {
                BindPhotoFace = setter => actor._setFace = setter,
                SequencePlayback = true,
                PerformanceFace = performer ? pose.Face : null
            };

            CharacterModel.BuildResult built = CharacterModel.Build(member, (int)item.Outfit, false, CharacterModel.WardrobePreviewMode.Poser, null, bindFaceAnimation: animate => actor._animateFace = animate, lighting: lighting, previewOutfit: CharacterModel.EncounterOutfit.ForPreview(actor.Clothing), creatorPreview: controls);
            actor.AddChild(built.Model);
            actor.SequenceRig = built.MotionRig!;
            actor.MotionRig = performer ? built.MotionRig : null;
            actor._animation = built.EditorAnimation ?? throw new InvalidDataException("The character's base pose animation is missing.");

            if (actor._setFace is null || actor._animateFace is null)
                throw new InvalidDataException("The character's face animation is missing.");

            actor.LastClip = built.LastEditorPoseNumber;

            if ((uint)pose.Clip > (uint)actor.LastClip)
                throw new InvalidDataException($"The card does not contain base pose {pose.Clip}.");

            actor._animation.PhotoJoints = actor.Adjustments;
            actor._animation.ProcessMode = ProcessModeEnum.Disabled;
            actor.Rig = built.Model.GetNode<CharacterSkeleton>("BodyRig");
            actor._physics = built.Model.GetNode<CharacterPhysics>("CharacterPhysics");
            actor._physics.Cloth?.EnableStage(PoserObjectPhysics.ObjectLayer);

            foreach (MeshInstance3D mesh in CharacterModel.Meshes(built.Model))
            {
                // Ordered color draws have their own instances. Keep the source out of the shared light lists from the start.
                if (mesh is OrderedCharacterMesh)
                    mesh.Layers = 0;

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
        _physics.Cloth?.CapturePose(joints);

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

        Rig.Offsets(joints[..count], CharacterSkeleton.OffsetMode.ApplyRest);
    }

    internal void Apply(PoserPose pose)
    {
        if (MotionRig is not null)
        {
            if (_applied?.Face != pose.Face)
            {
                _setFace(pose.Face.Expression with
                {
                    PhotoRightEye = pose.Face.RightEye
                }, pose.Face.Tongue);

                _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
            }

            _applied = pose;

            return;
        }

        bool jointsChanged = _applied?.Joints != pose.Joints;

        if (jointsChanged)
        {
            Adjustments.Clear();

            foreach ((string bone, Transform3D transform) in pose.Joints)
                Adjustments.Add(bone, transform);
        }

        bool startSimulation = !pose.PhysicsPaused && _applied is null && MotionRig is null;
        bool pausing = pose.PhysicsPaused && _applied is { PhysicsPaused: false };
        bool resuming = !pose.PhysicsPaused && (_applied is { PhysicsPaused: true } || startSimulation);

        if (_applied?.PhysicsPaused != pose.PhysicsPaused)
        {
            _physics.SetSimulationPaused(pose.PhysicsPaused);

            if (_physics.Cloth is { } cloth)
                cloth.Authored = pose.PhysicsPaused;
        }

        if (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame || startSimulation)
            _animation.SelectClip(pose.Clip, true, pose.Frame);
        else if (jointsChanged && !pausing)
            _animation.RefreshPose(true);

        if ((pose.PhysicsPaused || resuming) && Adjustments.Count != 0)
            ApplySkirtJoints();

        if (!pose.PhysicsPaused && (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame))
            _physics.Cloth?.Refit();

        if (_applied?.Face != pose.Face)
            _setFace(pose.Face.Expression with
            {
                PhotoRightEye = pose.Face.RightEye
            }, pose.Face.Tongue);

        _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
        _applied = pose;
    }

    internal void ApplySequenceFace(PhotoFaceSettings face)
    {
        _setFace(face.Expression with
        {
            PhotoRightEye = face.RightEye
        }, face.Tongue);

        _animateFace(face.LeftEye, face.Mouth, 0);
    }

    internal void ApplyStillBody(PoserPose pose)
    {
        Adjustments.Clear();

        foreach ((string bone, Transform3D transform) in pose.Joints)
            Adjustments.Add(bone, transform);

        _animation.SelectClip(pose.Clip, true, pose.Frame);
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