using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe partial class CharacterSkeleton : Node3D
{
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private readonly List<string> _names = [];
    private TtyBody? _body;
    private JoltGarment? _garment;

    private JoltHair? _hair;
    private ulong _mountVersion = ulong.MaxValue;
    private List<Mount>? _mounts;
    private WeakReference<CharacterSkeleton>? _sliderOwner;
    private ulong _version;

    internal CharacterSkeleton()
    {
        Handle = (ulong)NativeAnimation.Joint(new Request(GetInstanceId(), Command.Create, -1, 0, 0));
        ProcessPriority = int.MaxValue;
    }

    internal WeakReference<CharacterSkeleton> SliderOwner => _sliderOwner ??= new WeakReference<CharacterSkeleton>(this);

    internal ulong Handle { get; }

    internal int Send(Command action, int index = -1, void* fields = null, long argument = 0)
    {
        long result = NativeAnimation.Joint(new Request(Handle, action, index, argument, (nint)fields));

        if (result < 0)
            throw new InvalidOperationException($"Failed to apply {action} to character joint {index}.");

        return (int)result;
    }

    internal void CopyPoses(Span<Transform3D> destination, bool global = false)
    {
        fixed (Transform3D* start = destination)
        {
            Send(global ? Command.Globals : Command.Poses, fields: start, argument: destination.Length);
        }
    }

    internal void RestorePoses(ReadOnlySpan<Transform3D> poses)
    {
        fixed (Transform3D* start = poses)
        {
            Send(Command.RestorePoses, poses.Length, start);
        }
    }

    internal void ReadParentIndices(Span<int> parents)
    {
        fixed (int* indices = parents)
        {
            Send(Command.ParentIndices, parents.Length, indices);
        }
    }

    internal void AppendHeadRoots(List<NativeAnimation.HeadPiece> attachments)
    {
        const int rootCapacity = 16;
        Span<NativeAnimation.HeadPiece> roots = stackalloc NativeAnimation.HeadPiece[rootCapacity];
        int count;

        fixed (NativeAnimation.HeadPiece* first = roots)
        {
            count = Send(Command.HeadRoots, roots.Length, first);
        }

        if (count > roots.Length)
        {
            var all = new NativeAnimation.HeadPiece[count];

            fixed (NativeAnimation.HeadPiece* first = all)
            {
                Send(Command.HeadRoots, count, first);
            }

            attachments.AddRange(all);
        }
        else
        {
            attachments.AddRange(roots[..count]);
        }
    }

    internal void ReadParents(Span<JointPose> joints)
    {
        fixed (JointPose* start = joints)
        {
            Send(Command.Parents, joints.Length, start);
        }
    }

    internal ChainPose ReadChain(int root, int middle, int end)
    {
        var request = new ChainRequest(middle, end, default);
        Send(Command.Chain, root, &request);

        return request.Pose;
    }

    internal JointState ReadJoint(int joint)
    {
        JointState state;
        Send(Command.JointState, joint, &state);

        return state;
    }

    internal void Offsets(Span<JointPose> joints, OffsetMode mode, ReadOnlySpan<Transform3D> basis = default)
    {
        if (joints.IsEmpty)
            return;

        fixed (JointPose* poses = joints)
        {
            fixed (Transform3D* frames = basis)
            {
                var batch = new OffsetBatch((nint)poses, (nint)frames, mode);
                Send(Command.Offsets, joints.Length, &batch);
            }
        }
    }

    internal void CaptureJoints(Span<Transform3D> output, int first, ReadOnlySpan<Transform3D> basis, in CaptureSettings settings)
    {
        fixed (Transform3D* poses = output)
        {
            fixed (Transform3D* frames = basis)
            {
                var batch = new CaptureBatch((nint)poses, (nint)frames, first, settings);
                Send(Command.CaptureJoints, output.Length, &batch);
            }
        }
    }

    internal void RotateJoint(int index, Transform3D initial, Vector3 degrees)
    {
        var rotation = new JointRotation(initial, degrees);
        Send(Command.RotateJoint, index, &rotation);
    }

    internal void SetBonePoses(ReadOnlySpan<JointPose> poses, float weight = 1)
    {
        if (poses.IsEmpty)
            return;

        fixed (JointPose* joints = poses)
        {
            var batch = new PoseBatch((nint)joints, weight);
            Send(Command.SetPoses, poses.Length, &batch);
        }
    }

    internal void SetMotions(ReadOnlySpan<JointMotion> motions)
    {
        if (motions.IsEmpty)
            return;

        fixed (JointMotion* joints = motions)
        {
            Send(Command.SetMotions, motions.Length, joints);
        }
    }

    internal void AddCampusFrames(ReadOnlySpan<CampusFrame> frames)
    {
        fixed (CampusFrame* batch = frames)
        {
            Send(Command.CampusFrames, frames.Length, batch);
        }
    }

    internal void AddBone(string name)
    {
        Send(Command.Add);
        RegisterName(name);
    }

    internal void EnsureBoneCapacity(int count)
    {
        _indices.EnsureCapacity(count);
        _names.EnsureCapacity(count);
    }

    internal void RegisterName(string name)
    {
        int index = _names.Count;
        _indices.Add(name, index);
        _names.Add(name);
        _version++;
    }

    internal void Fit(Span<FittedJoint> frames, ReadOnlySpan<JointPose> parents)
    {
        if (frames.IsEmpty)
            return;

        fixed (FittedJoint* joints = frames)
        {
            fixed (JointPose* sliders = parents)
            {
                var batch = new FitBatch((nint)joints, (nint)sliders);
                Send(Command.Fit, frames.Length, &batch, parents.Length);
            }
        }

        _version++;
    }

    internal void ApplyModelPose(IReadOnlyDictionary<string, Transform3D> frames, bool updateRest = false)
    {
        var targets = new PoseTarget[_names.Count];

        for (var joint = 0; joint < targets.Length; joint++)
        {
            if (frames.TryGetValue(_names[joint], out Transform3D pose))
                targets[joint] = new PoseTarget(pose, 1);
        }

        fixed (PoseTarget* input = targets)
        {
            Send(Command.ModelPose, targets.Length, input, updateRest ? 1 : 0);
        }

        if (updateRest)
            _version++;
    }

    internal bool Matches(CharacterSkeleton other, int count, bool refit) => Send(refit ? Command.MatchesLayout : Command.Matches, count, argument: (long)other.Handle) != 0;

    internal void Append(CharacterSkeleton source, int start)
    {
        Send(Command.Append, start, argument: (long)source.Handle);
    }

    internal void SetBoneParent(int index, int parent)
    {
        Send(Command.Link, index, argument: parent);
        _version++;
    }

    internal void FillThumbnail(Rid palette, Skin skin)
    {
        ulong handle = palette.Id;
        Send(Command.Thumbnail, fields: &handle, argument: (long)skin.GetInstanceId());
    }

    internal void ClearBones(bool keepCampusMotion = false)
    {
        Send(Command.Clear, argument: keepCampusMotion ? 1 : 0);
        _names.Clear();
        _indices.Clear();
        _version++;
    }

    internal void SetBoneName(int index, string name)
    {
        if (_names[index] == name)
            return;

        _indices.Add(name, index);
        _indices.Remove(_names[index]);
        _names[index] = name;
        _version++;
    }

    internal int GetBoneCount() => _names.Count;

    internal ulong GetVersion() => _version;

    internal int FindBone(string name) => _indices.GetValueOrDefault(name, -1);

    internal string GetBoneName(int index) => _names[index];

    internal int GetBoneParent(int index) => Send(Command.Parent, index) - 1;

    internal void ResetBonePoses()
    {
        Send(Command.Reset);
    }

    internal Transform3D GetBonePose(int index)
    {
        Transform3D pose;
        Send(Command.Pose, index, &pose);

        return pose;
    }

    internal void ApplyHairRoot(int index, Transform3D headDelta, bool reset)
    {
        Send(Command.HairRoot, index, &headDelta, reset ? 1 : 0);
    }

    internal Transform3D GetBoneGlobalPose(int index)
    {
        Transform3D pose;
        Send(Command.Global, index, &pose);

        return pose;
    }

    internal void SetBoneGlobalPose(int index, Transform3D pose)
    {
        Send(Command.SetGlobal, index, &pose);
    }

    internal void CopyRests(int first, Span<Transform3D> rests)
    {
        fixed (Transform3D* output = rests)
        {
            Send(Command.Rest, first, output, rests.Length);
        }
    }

    internal Transform3D GetBoneRest(int index)
    {
        Transform3D pose;
        Send(Command.Rest, index, &pose, 1);

        return pose;
    }

    internal void ReadGlobals(Span<JointPose> joints)
    {
        fixed (JointPose* first = joints)
        {
            Send(Command.ReadGlobals, joints.Length, first);
        }
    }

    internal void InvalidateSliderFrame()
    {
        _version++;
    }

    internal static int SetSliderSlots(ReadOnlySpan<SliderSlot> frames, Span<SliderSlot> binds, Transform3D modifier)
    {
        fixed (SliderSlot* frame = frames, bind = binds)
        {
            var batch = new SliderSlots((nint)frame, (nint)bind, modifier);

            return (int)NativeAnimation.Joint(new Request(0, Command.SliderSlots, frames.Length, binds.Length, (nint)(&batch)));
        }
    }

    internal void SetBoneRest(int index, Transform3D pose)
    {
        Send(Command.SetRest, index, &pose);
        _version++;
    }

    internal Transform3D RestOffset(int index, Transform3D original)
    {
        Send(Command.RestOffset, index, &original);

        return original;
    }

    internal Vector3 GetBonePosePosition(int index)
    {
        Vector3 pose;
        Send(Command.Position, index, &pose);

        return pose;
    }

    internal void SetBonePosePosition(int index, Vector3 pose)
    {
        Send(Command.SetPosition, index, &pose);
    }

    internal Quaternion GetBonePoseRotation(int index)
    {
        Quaternion pose;
        Send(Command.Rotation, index, &pose);

        return pose;
    }

    internal void SetBonePoseRotation(int index, Quaternion pose)
    {
        Send(Command.SetRotation, index, &pose);
    }

    internal Vector3 GetBonePoseScale(int index)
    {
        Vector3 pose;
        Send(Command.Scale, index, &pose);

        return pose;
    }

    internal static void Intersect(Span<PickCandidate> candidates)
    {
        fixed (PickCandidate* entries = candidates)
        {
            NativeAnimation.Joint(new Request(0, Command.Pick, candidates.Length, 0, (nint)entries));
        }
    }

    internal void Attach(MeshInstance3D mesh)
    {
        Send(Command.Bind, argument: (long)mesh.GetInstanceId());
    }

    public override void _Notification(int what)
    {
        if (what == NotificationChildOrderChanged)
            _mountVersion = ulong.MaxValue;
    }

    public override void _EnterTree()
    {
        RefreshMounts(Publication.PlaceMounts);
    }

    private void RefreshMounts(Publication publication)
    {
        _body = null;
        _garment = null;
        _hair = null;
        _mounts?.Clear();

        for (int index = 0, count = GetChildCount(); index < count; index++)
        {
            CharacterMount mount;

            switch (GetChild(index))
            {
                case TtyBody body:
                    _body = body;

                    continue;
                case JoltGarment garment:
                    _garment = garment;

                    continue;
                case HairLockModifier hair:
                    _hair = hair.Simulation;

                    continue;
                case CharacterMount attachment:
                    mount = attachment;

                    break;
                default:
                    continue;
            }

            mount.PlacedOnEntry = publication == Publication.PlaceMounts;
            int bone = mount.Bind(this);

            if (bone >= 0)
                (_mounts ??= []).Add(new Mount(mount.GetInstanceId(), bone, mount.SimulationOnly ? 1 : 0));
        }

        if (_mounts is not null || publication == Publication.Publish)
        {
            Span<Mount> mounts = CollectionsMarshal.AsSpan(_mounts);

            fixed (Mount* bindings = mounts)
            {
                Send(Command.Publish, mounts.Length, bindings, (long)publication);
            }
        }

        _mountVersion = _version;
    }

    internal void PlaceMounts()
    {
        if (_mountVersion != _version)
            RefreshMounts(Publication.PlaceMounts);
        else
            Send(Command.Publish, argument: (long)Publication.PlaceMounts);
    }

    internal void PublishPose()
    {
        if (_mountVersion != _version)
            RefreshMounts(Publication.Publish);
        else
            Send(Command.Publish);
    }

    public override void _Process(double delta)
    {
        if (_mountVersion != _version)
            RefreshMounts(Publication.Register);

        NativeCharacter? runtime = _body?.Runtime ?? _garment?.Runtime ?? _hair?.Runtime;

        if (runtime is null)
        {
            Send(Command.Publish);

            return;
        }

        _garment?.Prepare();
        _hair?.PrepareRig(this, delta > 0);
        runtime.Simulate(this, delta);
    }

    private enum Publication
    {
        Publish = 0,
        Register = 1,
        PlaceMounts = 2
    }

    internal enum OffsetMode
    {
        ApplyRest = 0,
        ToAdditive = 1,
        ToAbsolute = 2
    }

    internal enum CaptureMode
    {
        Absolute = 0,
        Rest = 1,
        Local = 2,
        Layer = 3
    }

    internal readonly record struct CaptureSettings(CaptureMode Mode, int Draft, Transform3D Initial);
    private readonly record struct CaptureBatch(nint Output, nint Frames, int First, CaptureSettings Settings);

    private readonly record struct OffsetBatch(nint Joints, nint Basis, OffsetMode Mode);
    private readonly record struct JointRotation(Transform3D Initial, Vector3 Degrees);

    internal struct CampusFrame
    {
        internal Transform3D Local;
        internal int Parent, Identity, ScaleHeight;
        internal float Height;
    }

    internal readonly record struct SliderSlot(ulong Handle, int Index, Transform3D Origin);
    private readonly record struct SliderSlots(nint Frames, nint Binds, Transform3D Modifier);

    internal readonly record struct ChainPose(Transform3D Parent, Transform3D Root, Vector3 Middle, Vector3 End);
    private readonly record struct ChainRequest(int Middle, int End, ChainPose Pose);

    internal readonly record struct JointState(Transform3D Parent, Vector3 Position, Quaternion Rotation, Vector3 Scale);

    internal enum Command
    {
        Create = 0,
        Clear = 2,
        Parent = 3,
        Pose = 5,
        Global = 6,
        Rest = 7,
        RestOffset = 8,
        HairRoot = 9,
        SetGlobal = 10,
        SetRest = 11,
        Position = 12,
        Rotation = 13,
        Scale = 14,
        SetPosition = 15,
        SetRotation = 16,
        Reset = 17,
        Publish = 19,
        Bind = 20,
        Pick = 29,
        Add = 30,
        Link = 31,
        Fit = 36,
        Append = 37,
        Matches = 38,
        ModelPose = 39,
        Poses = 40,
        Globals = 41,
        SetPoses = 42,
        SetMotions = 43,
        SolveLimb = 44,
        BindExpressions = 45,
        Campus = 47,
        Thumbnail = 52,
        BindCampus = 53,
        Parents = 54,
        Chain = 55,
        JointState = 57,
        RestorePoses = 58,
        Offsets = 59,
        RotateJoint = 60,
        CaptureLimb = 61,
        CaptureJoints = 62,
        ResolveLimb = 63,
        ResetAdjustment = 64,
        SliderSlots = 65,
        ReadGlobals = 66,
        CameraFocus = 69,
        Mount = 70,
        EncounterFocus = 71,
        CampusFrames = 72,
        MatchesLayout = 73,
        ParentIndices = 74,
        HeadRoots = 75,
        BindCampusDetail = 76,
        CampusDetailBatch = 77,
        CampusClocks = 78,
        CampusPoses = 79
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Request(ulong Id, Command Action, int Index, long Argument, nint Fields);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FitBatch(nint Frames, nint Sliders);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct FittedJoint(Transform3D Frame, int Index, int Parent);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PoseTarget(Transform3D Pose, int Enabled);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct JointPose(int Index, Transform3D Local);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PoseBatch(nint Joints, float Weight);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct JointMotion(int Index, Vector3 Position, Quaternion Rotation);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PickCandidate(ulong Rig, ulong Mesh, Transform3D World, Vector3 Start, Vector3 End, int Order, Vector3 Point = default, int Hit = 0);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Mount(ulong Instance, int Index, int SimulationOnly);
}