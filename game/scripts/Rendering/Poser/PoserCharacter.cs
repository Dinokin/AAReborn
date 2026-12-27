using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Poser;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserCharacter : Node3D
{
    // XA's reference pose supplies the joint spacing for motion retargeting. Apply the saved still after binding.
    private const int ReferenceClip = 0;
    private static readonly StringName ActorAmbient = "poser_actor_ambient";
    private static readonly StringName ActorShadow = "poser_actor_shadow";
    private static readonly StringName ActorRim = "poser_actor_rim";
    internal readonly Dictionary<string, Transform3D> Adjustments = new(StringComparer.Ordinal);
    private readonly HashSet<ShaderMaterial> _stageMaterials = [];
    private Action<float, float, double> _animateFace = null!;
    private CharacterConversationAnimation _animation = null!;
    private PoserPose? _applied;
    private ulong _boneVersion;
    private PoseBone[]? _bones;
    private Action<CharacterFaceExpression, float?> _setFace = null!;
    private CharacterSkinLiquidState _skinLiquid = null!;
    internal CharacterModel.MotionRig SequenceRig { get; private set; } = null!;
    internal bool BodyDriven { get; set; }
    internal CharacterSkeleton Rig => SequenceRig.Body;
    internal PoseTool JointTool { get; set; } = PoseTool.Rotate;

    internal PoseBone[] Bones
    {
        get
        {
            ulong version = Rig.GetVersion();

            if (_bones is null || version != _boneVersion)
            {
                _boneVersion = version;
                _bones = PoseBone.Index(Rig);
            }

            return _bones;
        }
    }

    internal bool MirrorJoints { get; set; }

    internal string SelectedJoint { get; set; } = "a01_J_Neck_03";
    internal int LastClip { get; private set; }
    internal CreatorDocument Document { get; private init; } = null!;
    private ClothingPreviewState Clothing { get; set; }
    internal WardrobeOutfit Outfit { get; private set; } = null!;
    internal Dictionary<string, GarmentMesh> OutfitMeshes { get; } = new(StringComparer.Ordinal);

    internal static PoserCharacter Create(CreatorDocument document, PoserItem item, CharacterLightingBinding lighting, PoserOutfit? custom)
    {
        int previousStyle = document.StyleIndex;
        document.SelectStyle((uint)item.StyleIndex < document.StyleCount ? item.StyleIndex : 0);

        var actor = new PoserCharacter
        {
            Document = document
        };

        try
        {
            if (custom is not null && custom.Gender != document.Gender)
                throw new InvalidDataException("Incompatible outfit.");

            RosterMember member = document.ToMember(Path.GetFileName(item.Source));
            WardrobeOutfit outfit = custom?.Outfit ?? document.Wardrobe[(int)item.Outfit];
            OutfitEdits edits = item.CurrentOutfit;

            actor.Outfit = edits.Garments is { } garments
                ? outfit with
                {
                    Garments = garments
                }
                : outfit;

            member.Wardrobe![(int)item.Outfit] = actor.Outfit;
            actor.Clothing = ResolveClothing(document, actor.Outfit, item.Clothing);
            PoserPose pose = item.Pose;

            actor._skinLiquid = member.Liquid.Skin;

            var controls = new CharacterModel.PreviewBinding(null, ReferenceClip, null)
            {
                BindPhotoFace = setter => actor._setFace = setter,
                EmoteFrames = new Dictionary<string, string>(StringComparer.Ordinal),
                SequencePlayback = true
            };

            CharacterModel.BuildResult built = CharacterModel.Build(member, (int)item.Outfit, edits.Outdoor, CharacterModel.WardrobePreviewMode.Poser, null, bindFaceAnimation: animate => actor._animateFace = animate, lighting: lighting, previewOutfit: CharacterModel.EncounterOutfit.ForPreview(actor.Clothing), previewBinding: controls);
            actor.AddChild(built.Model);

            if (item.BodyEffects != default)
                actor.ApplyEffects(default, item.BodyEffects);

            actor.SequenceRig = built.MotionRig!;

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
                if (mesh.GetParent() is CharacterModel.EditorOutfitMeshes)
                {
                    string source = mesh is OrderedCharacterMesh { SourceFrame.Length: > 0 } garment ? garment.SourceFrame : mesh.Name.ToString();
                    string name = source;
                    var occurrence = 1;

                    while (actor.OutfitMeshes.ContainsKey(name))
                        name = $"{source} ({++occurrence})";

                    actor.OutfitMeshes[name] = new GarmentMesh(mesh, mesh.Visible);

                    if (edits.Meshes.TryGetValue(name, out bool visible))
                        mesh.Visible = visible;
                }

                // Ordered color draws have their own instances. Keep the source out of the shared light lists from the start.
                if (mesh is OrderedCharacterMesh ordered)
                {
                    mesh.Layers = 0;
                    actor.BindFacePart(ordered, controls.EmoteFrames);
                }

                // Keep the original unshaded mouth and tongue highlights under stage lights.
                if (CharacterModel.IsMouthLiquid(mesh))
                    continue;

                for (int index = 0, count = mesh.Mesh.GetSurfaceCount(); index < count; index++)
                {
                    Material surface = mesh.GetActiveMaterial(index);

                    if (surface is ShaderMaterial material && actor._stageMaterials.Add(material))
                        CharacterMaterialPasses.EnableStageLighting(material);

                    if (OrderedCharacterMesh.Outline(surface) is { } outline && actor._stageMaterials.Add(outline))
                        CharacterMaterialPasses.EnableStageLighting(outline);
                }
            }

            actor.ApplyFaceVisibility(item.FaceOptions);

            if (item.Lighting is not null)
                actor.ApplyLighting(item.Lighting);

            return actor;
        }
        catch
        {
            document.SelectStyle(previousStyle);
            actor.Free();

            throw;
        }
    }

    internal void ApplyLighting(ActorLighting? lighting, ActorLighting? previous = null)
    {
        if (previous?.Ambient != lighting?.Ambient)
            SetLight(ActorAmbient, lighting?.Ambient.Uniform ?? new Vector4(0, 0, 0, -1));

        if (previous?.Shadow != lighting?.Shadow)
            SetLight(ActorShadow, lighting?.Shadow.Uniform ?? default);

        if (previous?.Rim != lighting?.Rim)
            SetLight(ActorRim, lighting?.Rim.Uniform ?? default);

        void SetLight(StringName parameter, Variant uniform)
        {
            foreach (ShaderMaterial surface in _stageMaterials)
                surface.SetShaderParameter(parameter, uniform);
        }
    }

    internal void ApplyMeshVisibility(OutfitEdits previous, OutfitEdits edits)
    {
        foreach (string removed in previous.Meshes.Keys)
        {
            if (!edits.Meshes.ContainsKey(removed) && OutfitMeshes.TryGetValue(removed, out GarmentMesh mesh))
                mesh.Node.Visible = mesh.InitiallyVisible;
        }

        foreach ((string name, bool visible) in edits.Meshes)
        {
            if ((!previous.Meshes.TryGetValue(name, out bool wasVisible) || wasVisible != visible) && OutfitMeshes.TryGetValue(name, out GarmentMesh mesh))
                mesh.Node.Visible = visible;
        }
    }

    internal void ApplyEffects(PoserBodyEffects previous, PoserBodyEffects effects)
    {
        if (Document.Gender != 1)
            return;

        if (!effects.Mixed && (previous.Mixed || previous.Coverage != effects.Coverage))
        {
            _skinLiquid.SetBodyTier((byte)effects.Coverage);
        }
        else if (effects.Mixed)
        {
            _skinLiquid.SetTier(CharacterLiquidRegion.UpperFront, (byte)effects.Coverage);
            _skinLiquid.SetTier(CharacterLiquidRegion.UpperBack, (byte)effects.UpperBack);
            _skinLiquid.SetTier(CharacterLiquidRegion.LowerFront, (byte)effects.LowerFront);
            _skinLiquid.SetTier(CharacterLiquidRegion.LowerBack, (byte)effects.LowerBack);
        }

        if (previous.Head != effects.Head)
            _skinLiquid.SetTier(CharacterLiquidRegion.Head, (byte)effects.Head);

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

    private static ClothingPreviewState ResolveClothing(CreatorDocument document, WardrobeOutfit outfit, ClothingPreviewState clothing)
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

    internal void CaptureJoints(ReadOnlySpan<Transform3D> baseline, Span<CharacterSkeleton.JointPose> joints, PoserPose pose)
    {
        int count = Rig.CaptureOffsets(joints, baseline, _animation.PhotoWaist, pose.Joints);
        Adjustments.Clear();

        foreach (ref readonly CharacterSkeleton.JointPose joint in joints[..count])
        {
            string name = Rig.GetBoneName(joint.Index);

            if (!JoltGarment.IsSkirt(name))
                Adjustments.Add(name, joint.Local);
        }

        SequenceRig.Physics.Cloth?.CapturePose(Adjustments);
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
        SequenceRig.Physics.Secondary.Runtime?.Hold(false);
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

        if (_applied != pose && SequenceRig.Physics.Secondary.Runtime is { Held: true } runtime)
            runtime.Hold(false);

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

        bool reset = _applied?.Clip != pose.Clip || _applied.Frame != pose.Frame || startSimulation;

        if (reset)
            _animation.SelectClip(pose.Clip, true, pose.Frame);
        else if (jointsChanged && !pausing)
            RefreshBodyJoints();

        if ((pose.PhysicsPaused || resuming) && Adjustments.Count != 0)
            ApplySkirtJoints();

        if (!pose.PhysicsPaused && (_applied?.Clip != pose.Clip || _applied.Frame != pose.Frame))
            SequenceRig.Physics.Cloth?.Refit();

        bool faceChanged = reset || _applied?.Face != pose.Face || _applied.FaceSample != pose.FaceSample;

        if (faceChanged)
        {
            ClearFaceSample();
            ApplyStillFace(pose);
            pose.FaceSample?.ApplyJoints(SequenceRig);
        }

        if (faceChanged || _applied!.Adjustments != pose.Adjustments)
        {
            _committedFace = pose.Adjustments;
            PreviewFace(_committedFace);
        }

        _applied = pose;
    }

    public override void _Process(double delta)
    {
        SequenceRig.Controller?.AdvanceShimmer(delta);
    }

    internal void ClearFaceSample()
    {
        SetProcess(false);
        SequenceRig.Controller?.SampleShimmer(false, 0);
        _committedFace = default;
        PreviewFace(default);
        _capturedFace = false;

        if (_applied?.FaceSample is not { } sample)
            return;

        sample.ApplyJoints(SequenceRig, true);
        SequenceRig.Controller?.ApplyEditorGaze();

        if (sample.Blend is not null)
        {
            SequenceRig.FaceAnimation?.UsePalette(false);
            SequenceRig.FaceEffects?.Apply(_applied.Face.Expression, default);
        }
    }

    private void ApplyStillFace(PoserPose pose)
    {
        PhotoFaceSettings face = pose.Face;
        SetProcess(CharacterFaceEffects.HighlightShimmer(face.Expression.TearMode));

        if (pose.FaceSample?.Position is { } sample)
        {
            CharacterFaceExpression expression = face.Expression with
            {
                Eyes = sample.Eyes,
                Brow = sample.Brow,
                Mouth = sample.Mouth,
                EyeOpenness = sample.SplitEyes ? CharacterFaceAnimation.MaximumOpenness : sample.EyeLimit,
                MouthOpenness = sample.MouthLimit,
                MouthMinimum = sample.MouthMinimum,
                TimedMouthStart = sample.Timed ? CharacterFaceAnimation.TimedMouthStart(sample.Mouth) : null,
                PhotoRightEye = sample.SplitEyes ? face.RightEye : null
            };

            SelectEncounterFace(expression);
            _animateFace(sample.SplitEyes ? face.LeftEye : sample.Blink, sample.MouthSample, 0);

            return;
        }

        ApplySequenceFace(face);
        pose.FaceSample?.Blend?.Apply(SequenceRig, face.Expression);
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
        SequenceRig.FaceEffects?.Apply(expression, default);
    }

    internal void ApplySequenceFace(PhotoFaceSettings face)
    {
        SelectFace(face);
        SequenceRig.FaceEffects?.Apply(face.Expression, default);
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

    private void RefreshBodyJoints()
    {
        // Resetting head attachments here would erase the sampled gaze and tongue during a drag.
        Rig.ResetBonePoses();
        _animation.RefreshPose();
    }

    internal void PreviewJoints()
    {
        RefreshBodyJoints();

        if (BodyDriven || _applied?.PhysicsPaused == true)
            ApplySkirtJoints();

        if (BodyDriven)
            SequenceRig.MoveHead(false);
    }

    internal void HoldPhysics(bool held)
    {
        SequenceRig.Physics.Secondary.Runtime?.Hold(held);
    }

    internal byte[]? CapturePhysics() => SequenceRig.Physics.Secondary.Runtime?.CaptureSimulation();

    internal bool RestorePreviewPhysics(byte[] simulation, bool held)
    {
        if (SequenceRig.Physics.Secondary.Runtime is not { } runtime)
            return true;

        bool restored = runtime.RestoreSimulation(simulation);

        if (!restored)
        {
            SequenceRig.Physics.Refit();
            SequenceRig.ResetSprings();
        }

        if (held)
            runtime.Hold(true);

        return restored;
    }

    internal readonly record struct GarmentMesh(MeshInstance3D Node, bool InitiallyVisible);
}