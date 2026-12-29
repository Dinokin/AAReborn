using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal sealed partial class JoltGarment
{
    private int _boundHip;
    private Joint[]? _jointRoles;
    private int _pendingHip = -1;
    private bool _raised;
    private IList<MeshInstance3D> _skirt = [];

    internal bool HoldFront
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            _jointRoles = null;
            Refit();
        }
    }

    internal void SetSkirt(IList<MeshInstance3D> meshes, bool raised = false)
    {
        _skirt = meshes;
        _raised = raised;
        Refit();
    }

    private unsafe Joint[] InspectSkins(List<SkinGroup> skins)
    {
        if (_jointRoles is null)
        {
            var joints = new Joint[_rig.GetBoneCount()];
            var prefixes = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var i = 0; i < joints.Length; ++i)
                joints[i] = Classify(_rig.GetBoneName(i), prefixes);

            _jointRoles = joints;
        }

        fixed (Joint* roles = _jointRoles)
        {
            fixed (SkinGroup* bindings = CollectionsMarshal.AsSpan(skins))
            {
                var request = new GroupInput((nint)roles, (nint)bindings, skins.Count);
                NativeCharacter.BindGarment(Runtime, _rig.Handle, (int)Operation.Groups, ref request);
            }
        }

        return _jointRoles;
    }

    private unsafe void Bind()
    {
        Clear();
        _dirty = false;
        ulong version = _rig.GetVersion();

        if (_version != version)
        {
            _jointRoles = null;
            _version = version;
        }

        int hip = _rig.FindBone("a01_J_Kosi_010");

        if (hip < 0)
            hip = _rig.FindBone("a01_J_Hip_010");

        if (hip < 0 || (!_campus && Runtime is not null && !_rig.IsVisibleInTree()))
            return;

        Limb left = FindLimb('L');
        Limb right = FindLimb('R');

        if (!left.Valid || !right.Valid)
            return;

        var groups = new Dictionary<int, int>();
        var candidates = new List<Candidate>();
        var skins = new List<SkinGroup>();
        var body = new List<int>();
        var garments = new List<Replacement>();
        var sources = new List<Source>();

        Node model = _rig.GetParent();
        Collect(model);

        void Collect(Node parent)
        {
            foreach (Node child in parent.GetChildren())
            {
                if (child is MeshInstance3D node && parent is not MeshInstance3D && node.Skin is { } skin && node.GetNodeOrNull<CharacterSkeleton>(node.Skeleton) == _rig)
                {
                    candidates.Add(new Candidate(node, skin));
                    skins.Add(new SkinGroup(skin.GetInstanceId()));
                }

                // Ordered mesh children are draw copies and shadow casters.
                if (child is not OrderedCharacterMesh && child.GetChildCount() != 0)
                    Collect(child);
            }
        }

        Joint[] joints = InspectSkins(skins);
        Node? visibilityRoot = CheckTreeVisibility ? null : model;

        for (var index = 0; index < candidates.Count; ++index)
        {
            Candidate candidate = candidates[index];
            MeshInstance3D node = candidate.Mesh;
            Skin skin = candidate.Skin;
            SkinGroup binding = skins[index];
            int selected = binding.Select(_skirt.Contains(node), _raised);

            if (selected < 0)
            {
                if (selected == (int)SkinRole.Body)
                    body.Add(index);

                continue;
            }

            node.VisibilityChanged += SourceVisibilityChanged;
            bool visible = SourceVisible(node, visibilityRoot);
            _sources.Add(new SourceMesh(node, visible));

            if (!visible || node.Mesh is not ArrayMesh original)
                continue;

            if (!groups.TryGetValue(selected, out int group))
            {
                group = groups.Count;
                groups.Add(selected, group);
            }

            var destination = new ArrayMesh
            {
                BlendShapeMode = original.BlendShapeMode
            };

            int shapes = original.GetBlendShapeCount();

            for (var shape = 0; shape < shapes; shape++)
                destination.AddBlendShape(original.GetBlendShapeName(shape));

            garments.Add(new Replacement(node, original, skin, destination));

            sources.Add(new Source
            {
                Mesh = original.GetInstanceId(),
                Skin = binding.Skin,
                Destination = destination.GetInstanceId(),
                Group = group,
                Visible = 1
            });
        }

        if (garments.Count == 0)
            return;

        sources.EnsureCapacity(garments.Count + body.Count);

        foreach (int index in body)
        {
            MeshInstance3D node = candidates[index].Mesh;

            sources.Add(new Source
            {
                Mesh = node.Mesh?.GetInstanceId() ?? 0,
                Skin = skins[index].Skin,
                Group = (int)SkinRole.Body,
                // Fit both shoe choices once so a doorway does not rebuild and resettle the whole garment.
                Visible = node is OrderedCharacterMesh { CampusFootwear: true } || SourceVisible(node, visibilityRoot) ? 1 : 0
            });
        }

        fixed (Source* meshes = CollectionsMarshal.AsSpan(sources))
        {
            fixed (Joint* roles = joints)
            {
                var input = new Input
                {
                    Sources = (nint)meshes,
                    Joints = (nint)roles,
                    World = Runtime is null ? Transform3D.Identity : _rig.GlobalTransform,
                    Left = left,
                    Right = right,
                    Count = sources.Count,
                    Bones = joints.Length,
                    StageOwner = _rig.GetInstanceId(),
                    Hip = hip
                };

                NativeCharacter.BindGarment(Runtime, _rig.Handle, (int)_fit, ref input);
                _captureCount = input.CaptureCount;
            }
        }

        for (var i = 0; i < body.Count; i++)
        {
            if (sources[garments.Count + i].Affected == 0)
                continue;

            MeshInstance3D node = candidates[body[i]].Mesh;

            if (node is OrderedCharacterMesh { CampusFootwear: true })
                continue;

            node.VisibilityChanged += SourceVisibilityChanged;
            _sources.Add(new SourceMesh(node, sources[garments.Count + i].Visible != 0));
        }

        for (var i = 0; i < garments.Count; i++)
        {
            if (sources[i].Affected == 0)
                continue;

            _replacements.Add(garments[i]);
        }

        if (Runtime is null)
            _pendingHip = hip;
        else
            ApplyReplacements(hip);
    }

    private void AttachCampusBinding()
    {
        var input = new Input
        {
            World = _rig.GlobalTransform
        };

        NativeCharacter.BindGarment(Runtime, _rig.Handle, (int)Operation.Attach, ref input);
        _captureCount = input.CaptureCount;
        ApplyReplacements(_pendingHip);
        _pendingHip = -1;
    }

    private void ApplyReplacements(int hip)
    {
        _boundHip = hip;

        foreach (Replacement replacement in _replacements)
        {
            var skin = (Skin)replacement.Skin.Duplicate();
            skin.AddBind(hip, Transform3D.Identity);
            CharacterShadows.RebindGarment(replacement.Node, replacement.Dynamic, skin);

            if (_campus && replacement.Node is OrderedCharacterMesh mesh)
                mesh.SubmitDraws(0, 0, false);
        }
    }

    private enum SkinRole
    {
        Fallback = 0,
        Body = -1,
        ShortChain = -2,
        Excluded = -3
    }

    [Flags]
    private enum JointRoles
    {
        Leg = 1 << Role.Leg,
        LowerLeg = 1 << Role.LowerLeg,
        Arm = 1 << Role.Arm
    }

    private readonly record struct Candidate(MeshInstance3D Mesh, Skin Skin);

    private readonly record struct SkinGroup(ulong Skin, int Group = (int)SkinRole.Body, JointRoles Roles = default)
    {
        internal int Select(bool skirt, bool raised)
        {
            if (Group > 0)
                return Group;

            // Raised panels without skirt bones retain authored skinning and must not contribute body samples.
            if (skirt)
                return (int)(raised && Group != (int)SkinRole.ShortChain ? SkinRole.Excluded : SkinRole.Fallback);

            bool sample = (Roles & JointRoles.LowerLeg) != 0 || (Roles & (JointRoles.Leg | JointRoles.Arm)) == JointRoles.Leg;

            return (int)(sample ? SkinRole.Body : SkinRole.Excluded);
        }
    }

    private readonly record struct GroupInput(nint Joints, nint Bindings, int Count);

    internal enum Drape
    {
        Normal = 0,
        Seated = 3,
        Pivot = 4,
        Hanging = 5,
        RunningStride = 6
    }

    private enum Operation
    {
        Contacts = 1,
        Groups = 2,
        Attach = 7,
        Redrape = 8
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
        internal ulong StageOwner;
    }

    private readonly record struct Replacement(MeshInstance3D Node, Mesh Original, Skin Skin, ArrayMesh Dynamic);
}