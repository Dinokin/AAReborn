using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltGarment
{
    internal static bool LayoutValid => Unsafe.SizeOf<Joint>() == 8 &&
        Unsafe.SizeOf<Source>() == 40 &&
        Unsafe.SizeOf<Input>() == 104 &&
        Marshal.OffsetOf<Source>(nameof(Source.Affected)) == 32 &&
        Marshal.OffsetOf<Input>(nameof(Input.Left)) == 64 &&
        Marshal.OffsetOf<Input>(nameof(Input.CaptureCount)) == 100
    ;

    private IList<MeshInstance3D> _skirt = [];

    internal bool HoldFront
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            Refit();
        }
    }

    internal void SetSkirt(IList<MeshInstance3D> meshes)
    {
        _skirt = meshes;
        Refit();
    }

    private string? FindPrefix(Skin skin)
    {
        int count = _rig.GetBoneCount();
        int binds = skin.GetBindCount();

        for (var i = 0; i < binds; i++)
        {
            int bone = skin.GetBindBone(i);

            if ((uint)bone >= count)
                continue;

            string name = _rig.GetBoneName(bone);
            int start = name.IndexOf(Marker, StringComparison.Ordinal);

            if (start >= 0 && Row(name) >= 3)
                return name[..(start + Marker.Length)];
        }

        return null;
    }

    private unsafe void Bind()
    {
        Clear();
        _dirty = false;
        _version = _rig.GetVersion();
        int hip = _rig.FindBone("a01_J_Kosi_010");

        if (hip < 0)
            hip = _rig.FindBone("a01_J_Hip_010");

        if (hip < 0 || !_rig.IsVisibleInTree())
            return;

        Limb left = FindLimb('L');
        Limb right = FindLimb('R');

        if (!left.Valid || !right.Valid)
            return;

        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        var body = new List<MeshInstance3D>();
        var garments = new List<Replacement>();
        _hip = hip;
        _legLength = _rig.GetBoneGlobalRest(hip).Origin.DistanceTo(_rig.GetBoneGlobalRest(left.Foot).Origin);
        var sources = new List<Source>();

        foreach (MeshInstance3D node in _rig.GetParent().FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node.GetParent() is MeshInstance3D || node.Skin is not { } skin || node.GetNodeOrNull<CharacterSkeleton>(node.Skeleton) != _rig)
                continue;

            string? prefix = FindPrefix(skin);

            if (prefix is null && _skirt.Contains(node))
                prefix = string.Empty;

            if (prefix is null)
            {
                body.Add(node);

                continue;
            }

            node.VisibilityChanged += Refit;
            _sources.Add(node);

            if (!node.IsVisibleInTree() || node.Mesh is not ArrayMesh original)
                continue;

            if (!groups.TryGetValue(prefix, out int group))
            {
                group = groups.Count;
                groups.Add(prefix, group);
            }

            var destination = new ArrayMesh { BlendShapeMode = original.BlendShapeMode };
            int shapes = original.GetBlendShapeCount();

            for (var shape = 0; shape < shapes; shape++)
                destination.AddBlendShape(original.GetBlendShapeName(shape));

            garments.Add(new Replacement(node, original, skin, destination));
            sources.Add(new Source { Mesh = original.GetInstanceId(), Skin = skin.GetInstanceId(), Destination = destination.GetInstanceId(), Group = group, Visible = 1 });
        }

        if (garments.Count == 0)
            return;

        sources.EnsureCapacity(garments.Count + body.Count);

        foreach (MeshInstance3D node in body)
            sources.Add(new Source { Mesh = node.Mesh?.GetInstanceId() ?? 0, Skin = node.Skin.GetInstanceId(), Group = -1, Visible = node.IsVisibleInTree() ? 1 : 0 });

        var joints = new Joint[_rig.GetBoneCount()];

        for (var i = 0; i < joints.Length; i++)
            joints[i] = Classify(_rig.GetBoneName(i));

        fixed (Source* meshes = CollectionsMarshal.AsSpan(sources))
        {
            fixed (Joint* roles = joints)
            {
                var input = new Input { Sources = (nint)meshes, Joints = (nint)roles, World = _rig.GlobalTransform, Left = left, Right = right, Count = sources.Count, Bones = joints.Length, Hip = hip };
                Runtime!.Bind(NativeCharacter.Part.Garment, _rig.Handle, (int)Operation.Fit, ref input);
                _captureCount = input.CaptureCount;
            }
        }

        for (var i = 0; i < body.Count; i++)
        {
            if (sources[garments.Count + i].Affected == 0)
                continue;

            body[i].VisibilityChanged += Refit;
            _sources.Add(body[i]);
        }

        for (var i = 0; i < garments.Count; i++)
        {
            if (sources[i].Affected == 0)
                continue;

            Replacement replacement = garments[i];
            var skin = (Skin)replacement.Skin.Duplicate();
            skin.AddBind(hip, Transform3D.Identity);
            _replacements.Add(replacement);
            replacement.Node.Mesh = replacement.Dynamic;
            CharacterSurface.Rebind(replacement.Node, skin);
        }
    }

    private enum Operation
    {
        Fit = 0,
        Contacts = 1
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Source
    {
        internal ulong Mesh;
        internal ulong Skin;
        internal ulong Destination;
        internal int Group;
        internal int Visible;
        internal int Affected;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        internal nint Sources;
        internal nint Joints;
        internal Transform3D World;
        internal Limb Left;
        internal Limb Right;
        internal int Count;
        internal int Bones;
        internal int Hip;
        internal int CaptureCount;
    }

    private readonly record struct Replacement(MeshInstance3D Node, Mesh Original, Skin Skin, ArrayMesh Dynamic);
}