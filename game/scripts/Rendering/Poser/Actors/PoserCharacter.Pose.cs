using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using Godot;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;

namespace AAReborn.Rendering.Poser.Actors;

internal enum PoseTool
{
    Move = ModelRuleTool.Move,
    Rotate = ModelRuleTool.Rotate,
    Scale = ModelRuleTool.Scale,
    Ik
}

internal sealed partial class PoserCharacter
{
    internal readonly Dictionary<string, Transform3D> Adjustments = new(StringComparer.Ordinal);
    private CharacterConversationAnimation _animation = null!;
    private PoserPose? _applied;
    private ulong _boneVersion;
    private PoseBone[]? _bones;
    internal bool BodyDriven { get; set; }
    internal PoseTool JointTool { get; set; } = PoseTool.Rotate;

    internal PoseBone[] Bones
    {
        get
        {
            ulong version = Rig.GetVersion();

            if (_bones is null || version != _boneVersion)
            {
                var bones = new PoseBone[Rig.GetBoneCount()];

                for (var index = 0; index < bones.Length; index++)
                    bones[index] = PoseBone.Describe(Rig.GetBoneName(index));

                _boneVersion = version;
                _bones = bones;
            }

            return _bones;
        }
    }

    internal bool MirrorJoints { get; set; }

    internal string SelectedJoint { get; set; } = "a01_J_Neck_03";
    internal int LastClip { get; private set; }

    internal Transform3D? BoneTransform(string name)
    {
        int index = Rig.FindBone(name);

        return index < 0 ? null : Rig.GetBoneWorldPose(index);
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

            if (pose.FaceSample is { } sample)
                PoserFaceJoints.ApplyJoints(SequenceRig, sample.Joints);
        }

        if (faceChanged || _applied!.Adjustments != pose.Adjustments)
        {
            _committedFace = pose.Adjustments;
            PreviewFace(_committedFace);
        }

        _applied = pose;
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
}