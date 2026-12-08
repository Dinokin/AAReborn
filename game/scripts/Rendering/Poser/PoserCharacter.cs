using AAReborn.AssetLoading;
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
    private readonly Dictionary<string, int> _skirtJoints = new(StringComparer.Ordinal);
    private CharacterConversationAnimation _animation = null!;
    private CharacterChestPhysics? _chest;
    private Action<CharacterFaceExpression, float?> _setFace = null!;
    private Action<float, float, double> _animateFace = null!;
    private PoserPose? _applied;
    internal CharacterModel.MotionRig? MotionRig { get; private set; }
    internal Skeleton3D Rig { get; private set; } = null!;
    internal ModelRuleTool JointTool { get; set; } = ModelRuleTool.Rotate;
    internal bool MirrorJoints { get; set; }
    private CharacterPhysics _physics = null!;
    private CharacterGlutePhysics? _glute;
    private readonly List<CharacterPreview.AccessoryMount> _mounts = [];

    internal string SelectedJoint { get; set; } = "a01_J_Neck_03";
    internal int LastClip { get; private set; }
    internal CreatorDocument Document { get; private init; } = null!;
    private ClothingPreviewState Clothing { get; set; }

    internal static PoserCharacter Create(CreatorDocument document, PoserItem item, CharacterLightingBinding lighting, bool performer = false)
    {
        int previousStyle = document.StyleIndex;
        document.SelectStyle((uint)item.StyleIndex < document.StyleCount ? item.StyleIndex : 0);
        var actor = new PoserCharacter { Document = document };
        try
        {
            actor.Clothing = ResolveClothing(document, item.Outfit, item.Clothing);
            var member = document.ToMember(Path.GetFileName(item.Source));
            var pose = item.Pose;
            var controls = new CharacterModel.CreatorPreviewBinding(null, null, pose.Clip, null) { BindPhotoFace = setter => actor._setFace = setter, PerformanceFace = performer ? pose.Face : null };
            var built = CharacterModel.Build(member, (int)item.Outfit, false, CharacterModel.WardrobePreviewMode.Poser, null,
                bindFaceAnimation: animate => actor._animateFace = animate, lighting: lighting, previewOutfit: CharacterModel.EncounterOutfit.ForPreview(actor.Clothing), creatorPreview: controls);
            actor.AddChild(built.Model);
            actor.MotionRig = built.MotionRig;
            actor._animation = built.EditorAnimation ?? throw new InvalidDataException("The character's base pose animation is missing.");
            if (actor._setFace is null || actor._animateFace is null)
                throw new InvalidDataException("The character's face animation is missing.");
            actor.LastClip = built.LastEditorPoseNumber;
            if ((uint)pose.Clip > (uint)actor.LastClip)
                throw new InvalidDataException($"The card does not contain base pose {pose.Clip}.");

            actor._animation.PhotoJoints = actor.Adjustments;
            actor._animation.ProcessMode = ProcessModeEnum.Disabled;
            actor._chest = built.Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics");
            if (!performer && actor._chest is not null)
                actor._chest.ProcessMode = ProcessModeEnum.Disabled;
            actor.Rig = built.Model.GetNode<Skeleton3D>("BodyRig");
            actor._physics = built.Model.GetNode<CharacterPhysics>("CharacterPhysics");
            if (!performer)
                actor._physics.CollectSkirtJoints(actor._skirtJoints);
            actor._glute = built.Model.GetNodeOrNull<CharacterGlutePhysics>("GlutePhysics");
            actor.MountAccessories(member, built);
            foreach (var mesh in CharacterModel.Meshes(built.Model))
            {
                // Ordered color draws have their own instances. Keep the source out of the shared light lists from the start.
                if (mesh is OrderedCharacterMesh)
                    mesh.Layers = 0;
                for (int index = 0; index < mesh.Mesh.GetSurfaceCount(); index++)
                {
                    var surface = mesh.GetActiveMaterial(index);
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

    internal PoserItem ResolveAppearance(PoserItem item)
    {
        return item.StyleIndex == Document.StyleIndex && item.Clothing == Clothing ? item : item with { StyleIndex = Document.StyleIndex, Clothing = Clothing };
    }

    private static ClothingPreviewState ResolveClothing(CreatorDocument document, WardrobeSlot outfit, ClothingPreviewState clothing)
    {
        if (clothing is ClothingPreviewState.Dressed or ClothingPreviewState.Naked)
            return clothing;
        foreach (var choice in CreatorCatalog.ClothingStates(document, outfit))
            if (choice.Id == (int)clothing)
                return clothing;

        return ClothingPreviewState.Dressed;
    }

    private void MountAccessories(RosterMember member, CharacterModel.BuildResult built)
    {
        var accessories = member.AccessoriesForLook(0);
        if (accessories.IsEmpty)
            return;

        using var assetContext = new Assets.CharacterAssetContext(member);
        var scenes = new Dictionary<string, PackedScene?>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in accessories)
        {
            if (CharacterPreview.FindAccessoryBone(built.Model, item.Bone) is not { } target)
                continue;
            if (!scenes.TryGetValue(item.Source, out var scene))
            {
                scene = AccessoryAssets.Load(item.Source, built.CreatorRuleOverrides);
                scenes.Add(item.Source, scene);
            }
            if (scene is null)
                continue;

            var mount = new CharacterPreview.AccessoryMount { BoneName = target.Skeleton.GetBoneName(target.Index), ProcessMode = MotionRig is null ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit };
            mount.Build(item, scene.Instantiate<Node3D>());
            target.Skeleton.AddChild(mount);
            _mounts.Add(mount);
        }
    }

    internal Vector2 FrameRange(int clip)
    {
        return _animation.PhotoFrameRange(clip);
    }

    internal PoserPose PausePhysics(PoserPose pose)
    {
        if (_skirtJoints.Count == 0)
            return pose with { PhysicsPaused = true };

        var joints = new Dictionary<string, Transform3D>(pose.Joints, StringComparer.Ordinal);
        foreach (var (name, bone) in _skirtJoints)
            joints[name] = Rig.GetBoneRest(bone).AffineInverse() * Rig.GetBonePose(bone);

        return pose with { PhysicsPaused = true, Joints = joints };
    }

    private bool ApplySkirtJoints()
    {
        // Outfit bones can be absent from the body animation. Apply their saved local offsets after sampling it.
        bool applied = false;
        foreach (var (name, bone) in _skirtJoints)
        {
            if (Adjustments.TryGetValue(name, out var offset))
            {
                Rig.SetBonePose(bone, Rig.GetBoneRest(bone) * offset);
                applied = true;
            }
        }

        return applied;
    }

    internal void Apply(PoserPose pose)
    {
        if (MotionRig is not null)
        {
            if (_applied?.Face != pose.Face)
            {
                _setFace(pose.Face.Expression with { PhotoRightEye = pose.Face.RightEye }, pose.Face.Tongue);
                _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
            }
            _applied = pose;
            return;
        }

        bool jointsChanged = _applied?.Joints != pose.Joints;
        if (jointsChanged)
        {
            Adjustments.Clear();
            foreach (var (bone, transform) in pose.Joints)
                Adjustments.Add(bone, transform);
        }
        bool startSimulation = !pose.PhysicsPaused && _physics.StaticPose;
        bool pausing = pose.PhysicsPaused && _applied is { PhysicsPaused: false };
        bool resuming = !pose.PhysicsPaused && (_applied is { PhysicsPaused: true } || startSimulation);
        if (_applied?.PhysicsPaused != pose.PhysicsPaused)
        {
            if (startSimulation)
                _physics.StaticPose = false;
            _physics.ProcessMode = pose.PhysicsPaused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
            if (_chest is not null)
                _chest.ProcessMode = pose.PhysicsPaused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
            _glute?.SetPhysicsProcess(!pose.PhysicsPaused);
            foreach (var mount in _mounts)
                mount.ProcessMode = pose.PhysicsPaused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
        }
        if (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame || startSimulation)
        {
            _animation.SelectClip(pose.Clip, restorePhotoPose: true, frame: pose.Frame);
            _chest?.ApplyPose();
        }
        else if (jointsChanged && !pausing)
        {
            _animation.RefreshPose(resetPoses: true);
            _chest?.ApplyPose();
        }
        if ((pose.PhysicsPaused || resuming) && Adjustments.Count != 0)
        {
            bool posedSkirt = ApplySkirtJoints();
            if (resuming && posedSkirt)
                _physics.AlignSkirtBodiesToPose();
        }
        if (_applied?.Face != pose.Face)
            _setFace(pose.Face.Expression with { PhotoRightEye = pose.Face.RightEye }, pose.Face.Tongue);
        _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
        _applied = pose;
    }

    internal void ResetAccessoryMotion()
    {
        foreach (var mount in _mounts)
            mount.ResetSwing();
    }

    internal void ApplyStillBody(PoserPose pose)
    {
        Adjustments.Clear();
        foreach (var (bone, transform) in pose.Joints)
            Adjustments.Add(bone, transform);
        _animation.SelectClip(pose.Clip, restorePhotoPose: true, frame: pose.Frame);
    }

    internal void PreviewJoints()
    {
        _animation.RefreshPose(resetPoses: true);
        if (_applied?.PhysicsPaused == true)
            ApplySkirtJoints();
        _chest?.ApplyPose();
        if (_applied is { } pose)
            _animateFace(pose.Face.LeftEye, pose.Face.Mouth, 0);
    }
}
