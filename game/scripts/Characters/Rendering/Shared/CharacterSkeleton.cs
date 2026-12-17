using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe partial class CharacterSkeleton : Node3D
{
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private readonly List<string> _names = [];
    private ulong _mountVersion = ulong.MaxValue;
    private List<Mount>? _mounts;
    private ulong _version;

    internal CharacterSkeleton()
    {
        Handle = (ulong)NativeAnimation.Joint(new Request(GetInstanceId(), Command.Create, -1, 0, 0));
        ProcessPriority = int.MaxValue;
    }

    internal MmdHairDamping? HairDamping { get; set; }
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

    internal void BlendPoses(Span<JointPose> poses, float weight)
    {
        if (poses.IsEmpty)
            return;

        fixed (JointPose* joints = poses)
        {
            var batch = new PoseBatch((nint)joints, weight);
            Send(Command.BlendPoses, poses.Length, &batch);
        }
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

    internal void AddBone(string name)
    {
        Send(Command.Add);
        RegisterName(name);
    }

    internal void RegisterName(string name)
    {
        int index = _names.Count;
        _indices.Add(name, index);
        _names.Add(name);
        _version++;
    }

    internal void Fit(Span<FittedJoint> frames)
    {
        if (frames.IsEmpty)
            return;

        fixed (FittedJoint* joints = frames)
        {
            Send(Command.Fit, frames.Length, joints);
        }

        _version++;
    }

    internal void ApplyModelPose(IReadOnlyDictionary<string, Transform3D> frames)
    {
        var targets = new PoseTarget[_names.Count];

        for (var joint = 0; joint < targets.Length; joint++)
        {
            if (frames.TryGetValue(_names[joint], out Transform3D pose))
                targets[joint] = new PoseTarget(pose, 1);
        }

        fixed (PoseTarget* input = targets)
        {
            Send(Command.ModelPose, targets.Length, input);
        }
    }

    internal bool Matches(CharacterSkeleton other, int count) => Send(Command.Matches, count, argument: (long)other.Handle) != 0;

    internal void Append(CharacterSkeleton source, int start)
    {
        Send(Command.Append, start, argument: (long)source.Handle);
    }

    internal void SetBoneParent(int index, int parent)
    {
        Send(Command.Link, index, argument: parent);
        _version++;
    }

    internal int[] GetBoneChildren(int parent)
    {
        int count = Send(Command.Children, parent);

        if (count == 0)
            return [];

        var children = new int[count];

        fixed (int* output = children)
        {
            Send(Command.Children, parent, output);
        }

        return children;
    }

    internal void FillThumbnail(Rid palette, Skin skin)
    {
        ulong handle = palette.Id;
        Send(Command.Thumbnail, fields: &handle, argument: (long)skin.GetInstanceId());
    }

    internal void GeometryChanged(ulong skin)
    {
        Send(Command.GeometryChanged, argument: (long)skin);
    }

    internal void ClearBones()
    {
        Send(Command.Clear);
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

    internal void SetBonePose(int index, Transform3D pose)
    {
        Send(Command.SetPose, index, &pose);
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

    internal Transform3D GetBoneRest(int index)
    {
        Transform3D pose;
        Send(Command.Rest, index, &pose);

        return pose;
    }

    internal void SetBoneRest(int index, Transform3D pose)
    {
        Send(Command.SetRest, index, &pose);
        _version++;
    }

    internal Transform3D GetBoneGlobalRest(int index)
    {
        Transform3D pose;
        Send(Command.GlobalRest, index, &pose);

        return pose;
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

    internal Vector3? Intersect(MeshInstance3D mesh, Vector3 start, Vector3 end)
    {
        var ray = new Ray(start, end);

        return Send(Command.Pick, fields: &ray, argument: (long)mesh.GetInstanceId()) == 1 ? ray.Point : null;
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

    private void RefreshMounts()
    {
        _mounts?.Clear();

        for (int index = 0, count = GetChildCount(); index < count; index++)
        {
            if (GetChild(index) is not CharacterMount mount)
                continue;

            int bone = mount.Bind(this);

            if (bone >= 0)
                (_mounts ??= []).Add(new Mount(mount.GetInstanceId(), bone));
        }

        Span<Mount> mounts = CollectionsMarshal.AsSpan(_mounts);

        fixed (Mount* bindings = mounts)
        {
            Send(Command.Publish, mounts.Length, bindings, 1);
        }

        _mountVersion = _version;
    }

    public override void _Ready()
    {
        SetPhysicsProcess(HairDamping is not null);

        if (HairDamping is null)
            return;

        ProcessPhysicsPriority = int.MaxValue;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (_mountVersion != _version)
            RefreshMounts();

        Send(Command.Publish);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_mountVersion != _version)
            RefreshMounts();

        if (HairDamping is not { Active: true } damping)
        {
            Send(Command.Publish);

            return;
        }

        Send(Command.Begin);

        try
        {
            damping.Apply(this, delta);
            Send(Command.Publish);
        }
        finally
        {
            Send(Command.Restore);
        }
    }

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
        GlobalRest = 8,
        SetPose = 9,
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
        Begin = 32,
        Restore = 33,
        GeometryChanged = 34,
        Children = 35,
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
        Expression = 46,
        Campus = 47,
        FitGarment = 48,
        StepGarment = 49,
        ClearGarment = 50,
        CaptureGarment = 51,
        Thumbnail = 52,
        BindCampus = 53,
        Parents = 54,
        Chain = 55,
        BlendPoses = 56,
        JointState = 57
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Request(ulong Id, Command Action, int Index, long Argument, nint Fields);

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
    private record struct Ray(Vector3 Start, Vector3 End, Vector3 Point = default);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Mount(ulong Instance, int Index);
}