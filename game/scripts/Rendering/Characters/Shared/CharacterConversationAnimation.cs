using System.Security.Cryptography;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Characters.Shared.Physics;
using Godot;
using Clip = AAReborn.Formats.Original.Models.XaAnimation.ClipFields;
using Track = AAReborn.Formats.Original.Models.XaAnimation.Track;

namespace AAReborn.Rendering.Characters.Shared;

internal partial class CharacterConversationAnimation : Node
{
    private const int AnimationPriority = -20;
    private const string BreathingSpineBone = "a01_J_Spin_020";

    private NativeAnimation.Bone[] _bones = [];
    private CondomPackage? _condomPackage;
    private bool _extraJoints;
    private CharacterConversationFace? _face;
    private Transform3D _fixedSpine;
    private Transform3D _headAdjustment = Transform3D.Identity;
    private PlaybackMode _mode;
    private Node3D _model = null!;
    private ulong _modelId;
    private int _neck;
    private int _neckBone;
    private int _photoCount;
    private NativeAnimation.PhotoJoint[] _photoJoints = [];
    private string?[] _photoNames = [];
    private CharacterPhysics _physics = null!;
    private CharacterModel.ConversationPose _pose = null!;
    private ConversationState _presentation;
    private CharacterSkeleton _rig = null!;
    private ulong _rigVersion = ulong.MaxValue;
    private ulong _skirtRigVersion = ulong.MaxValue;
    private Timeline? _skirtTimeline;
    private NativeAnimation.IndexedBone[] _skirtTracks = [];
    private int _spine;
    private Timeline _timeline = null!;

    internal int CurrentClip => _timeline.CurrentClip;
    internal bool HasSkirtAnimation => _skirtTimeline is not null;

    internal IReadOnlyDictionary<string, Transform3D>? PhotoJoints { get; set; }

    internal float PhotoFrame => _timeline.Frame;

    internal NativeAnimation.Waist PhotoWaist => new(_rig.FindBone(CharacterModel.WaistBone), _pose.WaistScale);

    internal static CharacterConversationAnimation Create(Node3D model, CharacterPhysics physics, Playback playback, CharacterConversationFace? face)
    {
        var animation = new CharacterConversationAnimation
        {
            Name = "ConversationAnimation",
            ProcessPriority = AnimationPriority,
            _timeline = playback.Previous?._timeline ?? new Timeline(playback.Motion, playback.Clip),
            _model = model,
            _modelId = model.GetInstanceId(),
            _rig = physics.Hair.Body,
            _pose = playback.Pose,
            _physics = physics,
            _face = face,
            _mode = playback.Mode
        };

        animation.InitializePresentation(playback.Previous);
        model.AddChild(animation);

        return animation;
    }

    private void InitializePresentation(CharacterConversationAnimation? previous)
    {
        if (previous is not null)
            _presentation = previous._presentation;
        else
            _presentation.Initialize(_mode);

        _presentation.Configure(_mode, CurrentClip);

        if (_mode == PlaybackMode.Conversation && _physics.Cloth is { } cloth)
            cloth.HoldFront = _presentation.HoldFront;
    }

    internal void RestartConversation(int clip, bool animateSkirt)
    {
        _timeline.Reset(clip);
        InitializePresentation(null);
        _rig.ResetBonePoses();

        if (_skirtTimeline is not null)
        {
            if (animateSkirt)
            {
                _skirtTimeline.Reset(clip);
                BindSkirtTracks(_rig.GetVersion());
                ApplySkirtFrames();
            }
            else
            {
                _skirtTimeline = null;
                _skirtTracks = [];
            }
        }

        UpdateCondomPackage();
    }

    internal void BindSkirtAnimation(byte[] xa, CharacterConversationAnimation? previous)
    {
        _skirtTimeline = previous?._skirtTimeline ?? new Timeline(xa, _timeline.CurrentClip, previous?._timeline);
        _skirtRigVersion = ulong.MaxValue;
        BindSkirtTracks(_rig.GetVersion());
        ApplySkirtFrames();
    }

    internal void SelectClip(int clip, bool restorePhotoPose = false, float? frame = null)
    {
        _skirtTimeline?.SelectClip(clip, PhotoJoints is not null);
        bool changed = _timeline.SelectClip(clip, _mode == PlaybackMode.Editor);

        if (changed)
            _model.SetMeta("preview_clip", clip);

        if (frame is { } position)
        {
            _timeline.Seek(position);
            _skirtTimeline?.Seek(position);
        }

        if (restorePhotoPose || (changed && _mode == PlaybackMode.Editor))
            AdvancePose(0, false, restorePhotoPose);
    }

    internal void RefreshPose(bool resetPoses = false)
    {
        AdvancePose(0, resetPoses);
    }

    internal void RefreshAttachments(Transform3D headAdjustment)
    {
        _headAdjustment = headAdjustment;
        _Process(0);
    }

    internal void BindCondomPackage(Node3D package, string motionFrame, CharacterAppearanceMotion.BoneAnimation motion)
    {
        _condomPackage = new CondomPackage(package.GetInstanceId(), motionFrame, motion, motion.Index(motionFrame));
        UpdateCondomPackage();
    }

    public override void _Process(double delta)
    {
        AdvancePose(delta, false);
    }

    internal Vector2 PhotoFrameRange(int clip) => _timeline.FrameRange(clip);

    private void AdvancePose(double delta, bool resetPoses, bool rebuildPhysics = false)
    {
        ulong version = _rig.GetVersion();

        if (_extraJoints && _rigVersion == version)
            NativeAnimation.AdjustPhoto(_rig, _photoJoints.AsSpan(0, _photoCount), NativeAnimation.PhotoPhase.Restore);

        _photoCount = 0;
        _extraJoints = false;

        int previousClip = _presentation.Clip;

        if (_mode != PlaybackMode.FixedPreview && PhotoJoints is null && delta > 0 && double.IsFinite(delta))
            _timeline.Advance(delta, _skirtTimeline);

        if (previousClip != _timeline.CurrentClip)
            _presentation.Configure(_mode, _timeline.CurrentClip);

        bool rigChanged = _rigVersion != version;

        if (_mode != PlaybackMode.FixedPreview || rigChanged)
            _pose.Sample(version, _timeline);
        else
            _pose.RefreshSliders();

        if (rigChanged)
        {
            BindBones(version);

            if (_mode == PlaybackMode.FixedPreview && _spine >= 0)
                _fixedSpine = _pose.Local(BreathingSpineBone) ?? _rig.GetBoneRest(_spine);
        }
        else if (_mode == PlaybackMode.FixedPreview && _spine >= 0)
        {
            // Only the spine changes on a held frame. Start each breath from its authored position.
            _pose.SetLocal(BreathingSpineBone, _fixedSpine);
        }

        if (rigChanged)
            Array.Clear(_photoNames);

        if (PhotoJoints is { Count: > 0 } adjustments)
        {
            if (adjustments.Count > _photoJoints.Length)
            {
                _photoJoints = new NativeAnimation.PhotoJoint[adjustments.Count];
                _photoNames = new string?[adjustments.Count];
            }

            foreach ((string name, Transform3D offset) in adjustments)
            {
                int index = _photoCount++;
                ref NativeAnimation.PhotoJoint joint = ref _photoJoints[index];

                if (_photoNames[index] != name)
                {
                    _photoNames[index] = name;
                    joint.Bone = _rig.FindBone(name);
                    joint.Slot = _pose.Slot(name);
                }

                joint.Offset = offset;
                joint.Extra = (uint)joint.Slot >= (uint)_pose.Frames.Length ? 1 : 0;
            }

            _pose.AdjustPhoto(_rig, _photoJoints.AsSpan(0, _photoCount));
        }

        bool changed = previousClip != _timeline.CurrentClip;

        if (_presentation.Breathe || _face?.TracksGaze == true)
            UpdateView(delta);

        if (rebuildPhysics || changed)
        {
            if (_mode == PlaybackMode.Conversation && _physics.Cloth is { } cloth)
                cloth.HoldFront = _presentation.HoldFront;

            _physics.RebuildForPose(ResetPose);
        }
        else
        {
            if (resetPoses)
                _rig.ResetBonePoses();

            ApplyFrames(resetPoses);
        }

        if (changed || _presentation.ShowItem)
            UpdateCondomPackage();
    }

    private void ResetPose()
    {
        _rig.ResetBonePoses();
        ApplyFrames(true);
    }

    private void UpdateCondomPackage()
    {
        if (_condomPackage is not { } package)
            return;

        if (_presentation.ShowItem && package.Track >= 0)
            package.Motion.PlaceItem(package.Model, package.Track, _timeline.Frame);
        else
            NativePlayback.PlaceItem(package.Model, _presentation.ShowItem ? _pose.Local(package.MotionFrame) : null);
    }

    private unsafe void ApplyFrames(bool resetPoses)
    {
        ReadOnlySpan<Transform3D> sampled = _skirtTimeline is null ? [] : _skirtTimeline.Sample();

        fixed (NativeAnimation.Bone* bones = _bones)
        {
            fixed (NativeAnimation.IndexedBone* skirt = _skirtTracks)
            {
                fixed (Transform3D* samples = sampled)
                {
                    fixed (NativeAnimation.PhotoJoint* photo = _photoJoints)
                    {
                        fixed (NativeAnimation.HeadPiece* pieces = _physics.Head.Pieces)
                        {
                            var submission = new NativeAnimation.Submission
                            {
                                Skeleton = _rig.Handle,
                                Bones = bones,
                                Skirt = skirt,
                                Samples = samples,
                                Photo = photo,
                                Pieces = pieces,
                                NeckInverse = _physics.Head.Binding.InverseNeck,
                                HeadAdjustment = _headAdjustment,
                                Count = _bones.Length,
                                SkirtCount = _skirtTracks.Length,
                                PhotoCount = _photoCount,
                                PieceCount = _physics.Head.Pieces.Length,
                                Neck = _neck,
                                NeckBone = _neckBone,
                                Reset = resetPoses ? 1 : 0
                            };

                            _extraJoints = _pose.Submit(ref submission);
                        }
                    }
                }
            }
        }

        if (_neck >= 0 && resetPoses && PhotoJoints is not null)
            _face?.ApplyEditorGaze();
    }

    private void BindBones(ulong version)
    {
        _bones = new NativeAnimation.Bone[_rig.GetBoneCount()];
        const int stackJointLimit = 512;
        Span<int> parents = _bones.Length <= stackJointLimit ? stackalloc int[_bones.Length] : new int[_bones.Length];
        _rig.ReadParentIndices(parents);
        var count = 0;

        for (var bone = 0; bone < _bones.Length; bone++)
        {
            int frame = _pose.Index(_rig.GetBoneName(bone));

            if (frame < 0)
                continue;

            int parent = parents[bone];

            _bones[count++] = new NativeAnimation.Bone
            {
                Index = bone,
                Frame = frame,
                ParentBone = parent,
                ParentFrame = parent < 0 ? -1 : _pose.Index(_rig.GetBoneName(parent))
            };
        }

        Array.Resize(ref _bones, count);
        _neck = _pose.Index("a01_J_Neck_03");
        _neckBone = _rig.FindBone("a01_J_Neck_03");
        _spine = _rig.FindBone(BreathingSpineBone);
        _rigVersion = version;
        BindSkirtTracks(version);
    }

    private void BindSkirtTracks(ulong version)
    {
        if (_skirtRigVersion == version || _skirtTimeline is not { } timeline)
            return;

        Track[] tracks = timeline.Tracks;
        Dictionary<string, int> indices = new(tracks.Length, StringComparer.Ordinal);

        for (var index = 0; index < tracks.Length; index++)
            indices[tracks[index].Name] = index;

        List<NativeAnimation.IndexedBone> bindings = new(indices.Count);

        foreach ((string name, int index) in indices)
        {
            int bone = _rig.FindBone(name);

            if (bone >= 0)
                bindings.Add(new NativeAnimation.IndexedBone(bone, index));
        }

        _skirtTracks = bindings.ToArray();
        _skirtRigVersion = version;
    }

    private void ApplySkirtFrames()
    {
        if (_skirtTimeline is not { } timeline)
            return;

        NativeAnimation.SubmitIndexed(_rig, _skirtTracks, timeline.Sample());
    }

    private unsafe void UpdateView(double delta)
    {
        int reference = _presentation.Breathe && _spine >= 0 ? _pose.Index("Null_kao") : -1;
        int slot = reference >= 0 ? _pose.Slot(BreathingSpineBone) : -1;
        var view = new NativeAnimation.View(_modelId, _rig.Handle, delta, _spine, slot, reference, slot >= 0 && _pose.CanOverride(BreathingSpineBone) ? 1 : 0);

        if (_face is not null && _face.ConstrainNeck(_pose, view, ref _presentation))
            return;

        if (reference >= 0)
            _pose.UpdateView(view, ref _presentation, null);
    }

    private sealed record CondomPackage(ulong Model, string MotionFrame, CharacterAppearanceMotion.BoneAnimation Motion, int Track);

    internal struct ConversationState
    {
        private enum Gesture
        {
            Show = 31,
            Alternate = 32,
            Gust = 36,
            Lift = 37,
            Fidget = 38
        }

        internal NativePlayback.BreathClock Breath;
        internal int Clip;
        internal bool Breathe, HoldFront, ShowItem;

        internal void Initialize(PlaybackMode mode)
        {
            const int previewPeriod = 4000;

            switch (mode)
            {
                case PlaybackMode.Conversation:
                    Breath.Initialize();

                    break;
                case PlaybackMode.FixedPreview:
                    Breath.Period = previewPeriod;
                    Breath.Clock = Time.GetTicksMsec() % previewPeriod;

                    break;
                case PlaybackMode.Editor:
                    Breath = default;

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        internal void Configure(PlaybackMode mode, int clip)
        {
            const int firstSuppressed = 1;
            const int lastSuppressed = 42;
            const int extraSuppressed = 44;
            Clip = clip;

            Breathe = mode switch
            {
                PlaybackMode.FixedPreview => true,
                PlaybackMode.Editor => false,
                PlaybackMode.Conversation => clip is not (>= firstSuppressed and <= lastSuppressed or extraSuppressed),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };

            ShowItem = (Gesture)clip is Gesture.Show or Gesture.Alternate;
            HoldFront = (Gesture)clip is Gesture.Gust or Gesture.Lift or Gesture.Fidget;
        }
    }

    internal enum PlaybackMode
    {
        Conversation = 0,
        Editor = 1,
        FixedPreview = 2
    }

    internal sealed record Playback(byte[] Motion, int Clip, CharacterModel.ConversationPose Pose, PlaybackMode Mode = PlaybackMode.Conversation)
    {
        internal CharacterConversationAnimation? Previous { get; init; }
    }

    // XA uses a duration in seconds, not a fixed frames-per-second assumption.
    // Layout and equations: research/characters/animation-semantics.md, 0x6010F0/0x6012C0.
    internal sealed class Timeline
    {
        private const int SharedMotionLimit = 128;

        [ThreadStatic] private static Dictionary<string, WeakReference<MotionSamples>>? _motions;

        private readonly MotionSamples _motion;
        private NativePlayback.Clock _clock;

        internal Timeline(byte[] animationBytes, int initialClip, Timeline? phaseSource = null)
        {
            if (!XaAnimation.IsAnimationOnly(animationBytes) || !XaAnimation.IsClipIndex(initialClip))
                throw new InvalidDataException("Invalid conversation XA animation.");

            _motion = BindMotion(animationBytes);
            Reset(initialClip, phaseSource);
        }

        private Clip[] Clips => _motion.Clips;

        internal Track[] Tracks => _motion.Tracks;

        internal int CurrentClip => _clock.Current.Slot;

        internal float Frame => _clock.Current.Frame;

        private NativeAnimation.Playback Playback => new(Frame, _clock.Pending.Slot < 0 ? -1 : _clock.Pending.Frame, _clock.Weight);

        internal void Reset(int initialClip, Timeline? phaseSource = null)
        {
            Clip clip = Clips[initialClip];
            float frame = phaseSource is null ? clip.InitialFrame : NativePlayback.MatchPhase(clip, phaseSource.Clips[phaseSource.CurrentClip], phaseSource.Frame);
            _clock = new NativePlayback.Clock(new NativePlayback.Cursor(initialClip, frame));
        }

        private static MotionSamples BindMotion(byte[] bytes)
        {
            string digest = Convert.ToHexString(SHA256.HashData(bytes));
            _motions ??= [];

            if (_motions.TryGetValue(digest, out WeakReference<MotionSamples>? entry) && entry.TryGetTarget(out MotionSamples? motion))
                return motion;

            if (_motions.Count >= SharedMotionLimit)
                _motions.Clear();

            motion = new MotionSamples(bytes);
            _motions[digest] = new WeakReference<MotionSamples>(motion);

            return motion;
        }

        internal Vector2 FrameRange(int clip) => new(Clips[clip].StartFrame, Clips[clip].EndFrame);

        internal void Seek(float frame)
        {
            _clock.Select(Clips, NativePlayback.Command.Seek, CurrentClip, frame);
        }

        internal bool SelectClip(int clip, bool immediate = false) => XaAnimation.IsClipIndex(clip) && _clock.Select(Clips, immediate ? NativePlayback.Command.Immediate : NativePlayback.Command.Select, clip);

        internal unsafe void Advance(double seconds, Timeline? skirt)
        {
            fixed (NativePlayback.Clock* skirtClock = &(skirt ?? this)._clock)
            {
                fixed (Clip* skirtClips = skirt?.Clips)
                {
                    var tick = new NativePlayback.ConversationTick(seconds, Clips.Length, (nint)skirtClock, (nint)skirtClips);
                    NativePlayback.AdvanceConversation(ref _clock, Clips, tick);
                }
            }
        }

        internal ReadOnlySpan<Transform3D> Sample() => _motion.Binding.Sample(Playback);

        internal void Scatter(int[] slots, in NativeAnimation.PoseFrames pose, in NativeAnimation.Ribbons ribbons)
        {
            _motion.Binding.Scatter(Playback, slots, pose, ribbons);
        }

        private sealed class MotionSamples
        {
            internal MotionSamples(byte[] bytes)
            {
                for (var clipSlot = 0; clipSlot < Clips.Length; clipSlot++)
                {
                    Clip native = XaAnimation.ReadClip(bytes, clipSlot);
                    (float duration, float startFrame, float endFrame) = native;

                    if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame) || duration < 0 || startFrame < 0 || endFrame < startFrame)
                        throw new InvalidDataException("Invalid conversation XA clip range or duration.");

                    Clips[clipSlot] = native;
                }

                Tracks = XaAnimation.ReadTrackArray(bytes, "Invalid conversation XA track count.");
                Binding = new NativeAnimation.Motion(bytes, Tracks);
            }

            internal Clip[] Clips { get; } = new Clip[XaAnimation.ClipCount];
            internal Track[] Tracks { get; }
            internal NativeAnimation.Motion Binding { get; }
        }
    }
}