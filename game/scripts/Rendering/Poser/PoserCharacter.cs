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
    internal readonly record struct Joint(string Label, string Bone);
    private readonly Dictionary<string, Transform3D> _adjustments = new(StringComparer.Ordinal);
    private CharacterConversationAnimation _animation = null!;
    private CharacterChestPhysics? _chest;
    private Action<CharacterFaceExpression, float?> _setFace = null!;
    private Action<float, float, double> _animateFace = null!;
    private PoserPose? _applied;
    internal List<Joint> Joints { get; } = [];
    internal string SelectedJoint { get; set; } = "a01_J_Neck_03";
    internal int LastClip { get; private set; }

    internal static PoserCharacter Create(RosterMember member, PoserPose pose)
    {
        var actor = new PoserCharacter();
        try
        {
            var controls = new CharacterModel.CreatorPreviewBinding(null, null, pose.Clip, null) { BindPhotoFace = setter => actor._setFace = setter };
            var built = CharacterModel.Build(member, (int)WardrobeSlot.Uniform, false, CharacterModel.WardrobePreviewMode.Poser, null,
                bindFaceAnimation: animate => actor._animateFace = animate, creatorPreview: controls);
            actor.AddChild(built.Model);
            actor._animation = built.EditorAnimation ?? throw new InvalidDataException("The character's base pose animation is missing.");
            if (actor._setFace is null || actor._animateFace is null)
                throw new InvalidDataException("The character's face animation is missing.");
            actor.LastClip = built.LastEditorPoseNumber;
            if ((uint)pose.Clip > (uint)actor.LastClip)
                throw new InvalidDataException($"The card does not contain base pose {pose.Clip}.");

            actor._animation.PhotoJoints = actor._adjustments;
            actor._animation.ProcessMode = ProcessModeEnum.Disabled;
            actor._chest = built.Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics");
            if (actor._chest is not null)
                actor._chest.ProcessMode = ProcessModeEnum.Disabled;
            actor.IndexJoints(built.Model.GetNode<Skeleton3D>("BodyRig"));
            MountAccessories(member, built);
            foreach (var mesh in CharacterModel.Meshes(built.Model))
            {
                // Ordered color draws have their own instances. Keep the source out of the shared light lists from the start.
                if (mesh is OrderedCharacterMesh)
                    mesh.Layers = 0;
                for (int index = 0; index < mesh.Mesh.GetSurfaceCount(); index++)
                    if (mesh.GetActiveMaterial(index) is ShaderMaterial material && CharacterLighting.IsToonShader(CharacterStencil.SourceShaderPath(material.Shader)))
                        CharacterStencil.EnableStageLighting(material);
            }

            return actor;
        }
        catch
        {
            actor.Free();
            throw;
        }
    }

    private static void MountAccessories(RosterMember member, CharacterModel.BuildResult built)
    {
        var accessories = member.AccessoriesForLook(0);
        if (accessories.IsEmpty)
            return;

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

            var mount = new CharacterPreview.AccessoryMount { BoneName = target.Skeleton.GetBoneName(target.Index), ProcessMode = ProcessModeEnum.Disabled };
            mount.Build(item, scene.Instantiate<Node3D>());
            target.Skeleton.AddChild(mount);
        }
    }

    private void IndexJoints(Skeleton3D skeleton)
    {
        for (int index = 0, count = skeleton.GetBoneCount(); index < count; index++)
        {
            string bone = skeleton.GetBoneName(index);
            if (CreatorPoserNames.Find(bone) is { } label)
                Joints.Add(new(label, bone));
        }
        Joints.Sort(static (first, second) => string.CompareOrdinal(first.Label, second.Label));
    }

    internal Vector2 FrameRange(int clip)
    {
        return _animation.PhotoFrameRange(clip);
    }

    internal void Apply(PoserPose pose)
    {
        if (_applied?.JointDegrees != pose.JointDegrees)
        {
            _adjustments.Clear();
            foreach (var (bone, degrees) in pose.JointDegrees)
                _adjustments.Add(bone, new(Basis.FromEuler(degrees * (Mathf.Pi / 180f)), Vector3.Zero));
        }
        if (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame || _applied.JointDegrees != pose.JointDegrees)
        {
            _animation.SelectClip(pose.Clip, restorePhotoPose: true, frame: pose.Frame);
            _chest?.ApplyPose();
        }
        if (_applied?.Eyes != pose.Eyes || _applied.Brow != pose.Brow || _applied.Mouth != pose.Mouth || _applied.GazeDegrees != pose.GazeDegrees)
        {
            int eyes = PhotoExpression.EyeExpressions[pose.Eyes].Opening;
            var expression = CharacterPreview.NeutralPhotoFace() with { Eyes = pose.Eyes, Brow = pose.Brow, Mouth = pose.Mouth, PhotoGazeDegrees = pose.GazeDegrees, PhotoRightEye = eyes };
            _setFace(expression, 0);
        }
        // Sampling a body pose resets head attachments, including the face rig's brow bone.
        _animateFace(PhotoExpression.EyeExpressions[pose.Eyes].Opening, PhotoExpression.MouthExpressions[pose.Mouth].Opening, 0);
        _applied = pose;
    }
}
