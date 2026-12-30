using System.Buffers;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Motion;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser.Playback;

internal sealed class Performer(PoserInstance entry, PoserPerformerTracks tracks)
{
    private static readonly string[] CameraSightlineBones =
    [
        "a01_J_Neck_03",
        "a01_J_Spin_020",
        "a01_J_ArmL_01",
        "a01_J_ArmR_01",
        "a01_J_Hip_010",
        "a01_J_LegL_01",
        "a01_J_LegR_01"
    ];

    internal readonly PoserInstance Entry = entry;
    internal readonly PoserPerformerTracks Tracks = tracks;
    internal PoserCharacter? Actor;
    internal float AvatarTime;
    internal MotionBinding[] Bindings = [];
    internal PoserGltfMotion.Binding? BlendSource;
    internal NativeSequence.Performer CameraBinding;
    internal MotionBinding? Current;
    internal MotionBinding? Endpoint;
    internal Vector3? FocusOffset;
    internal Vector3? FocusReferencePosition;
    internal bool NeedsRebind;
    internal NativeSequence.ObjectJoint[] Objects = [];
    internal bool Placed;
    internal NativeSequence.JointPose[] Previous = [];
    private double? _faceDuration;
    private Transform3D[] _stillLocals = [];
    internal MmdFaceMotion? Face => Current?.Face;
    internal bool AnimatedGaze { get; set; }
    internal bool Eligible => Tracks.Active && Tracks.HasTracks && Entry.Pivot.IsVisibleInTree();
    internal bool DrivesBody => (Tracks.Channels & MotionChannels.Body) != 0 && !Tracks.Clips.IsEmpty;

    internal unsafe void BindCamera(CharacterSkeleton rig)
    {
        var binding = new NativeSequence.Performer
        {
            Rig = rig.Handle,
            Node = rig.GetInstanceId(),
            Pivot = Entry.PivotId
        };

        for (var index = 0; index < NativeSequence.Performer.SightlineCount; index++)
            binding.Bones[index] = rig.FindBone(CameraSightlineBones[index]);

        CameraBinding = binding;
    }

    internal double PrepareFace(PoserMotionSources sources, PoserCharacter actor)
    {
        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
        {
            string path = Tracks.Source(layer);

            if (path.Length != 0 && sources.SyncTrack(Entry.Item.Id, layer, path) == null)
                NeedsRebind = true;
        }

        return _faceDuration ??= Tracks.Active ? MotionBinding.FaceDuration(sources, actor, Entry.Item, Tracks) : 0;
    }

    internal void Bind(PoserMotionSources sources, Action<string> notice)
    {
        if (Bindings.Length != 0 || !Tracks.Active || !Tracks.HasTracks || Entry.Visual is null)
            return;

        Actor = Entry.Visual as PoserCharacter;
        Entry.Player = this;
        Actor?.ClearFaceSample();

        if (Actor is not null && DrivesBody)
        {
            _stillLocals = new Transform3D[Actor.Rig.GetBoneCount()];
            Actor.Rig.CopyPoses(_stillLocals);
        }

        Bindings = new MotionBinding[Tracks.Clips.Length + 1];
        var builder = new MotionBinding.Builder(sources, this);

        for (var index = 0; index < Bindings.Length; index++)
        {
            SequenceClip? clip = index == 0 ? null : Tracks.Clips[index - 1];
            var binding = new MotionBinding();
            Bindings[index] = binding;

            try
            {
                builder.Bind(binding, clip);
            }
            catch (Exception error) when (PoserAssetSource.IsFileError(error))
            {
                NeedsRebind = true;
                notice(error.Message);
            }
        }

        Objects = builder.Objects;
    }

    internal PhotoFaceSettings PausedFace()
    {
        PhotoFaceSettings face = Entry.Item.Pose.Face;

        if (Current?.EncounterFace is { } encounter)
            face = encounter.InspectorFace(face);
        else if (Current?.Model is { Vrma: true } avatar)
            face = avatar.Face(AvatarTime, face, (PoserGltfMotion.Channels)((int)Tracks.Channels >> 1));

        return Face?.InspectorFace(face) ?? face;
    }

    internal PoserFaceSample? CaptureFace()
    {
        if (Face is null && Current?.EncounterFace is null)
            return null;

        return new PoserFaceSample
        {
            Blend = Face is { UsesPalette: true } motion ? motion.CaptureBlend() : null,
            Position = Current?.EncounterFace?.Capture(),
            Joints = PoserFaceJoints.CaptureJoints(Actor!.SequenceRig, AnimatedGaze)
        };
    }

    internal void CaptureJoints()
    {
        if (Actor is not { BodyDriven: true } actor)
            return;

        CharacterSkeleton.JointPose[] rented = ArrayPool<CharacterSkeleton.JointPose>.Shared.Rent(_stillLocals.Length);

        try
        {
            actor.CaptureJoints(_stillLocals, rented.AsSpan(0, _stillLocals.Length), Entry.Item.Pose);
        }
        finally
        {
            ArrayPool<CharacterSkeleton.JointPose>.Shared.Return(rented);
        }
    }

    internal void Release(bool restore)
    {
        Entry.Player = null;

        if (restore && Bindings.Length != 0)
        {
            Entry.Pivot.Transform = Entry.Item.LocalTransform;

            if (Actor is { } actor && Entry.Visual == actor)
            {
                Current?.EncounterFace?.Release(actor);
                Face?.Release();
                actor.RestorePose(Entry.Item.Pose);
            }
            else if (Actor is null)
            {
                BlendSource?.Restore();
                Current?.Binding?.Restore();
                Entry.Parts?.RestoreJoints(Entry.Item.PropJoints);
            }
        }

        _stillLocals = [];
        Actor = null;
        Current = null;
        AnimatedGaze = false;
        Endpoint = null;
        BlendSource = null;
        Placed = false;
        Bindings = [];
        Objects = [];
    }
}