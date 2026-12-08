using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    internal const string LeftEar = "Left ear";
    internal const string RightEar = "Right ear";
    private const string ChestBone = "a01_J_Spin_020";
    private ImmutableArray<CharacterAccessory> _accessories = [];
    private List<AccessoryMount?>? _accessoryMounts;
    private Dictionary<string, PackedScene?>? _accessoryScenes;

    internal CharacterAccessory? CreateDefaultAccessory(string source)
    {
        string bone = Creator.AccessoryCatalog.ArchiveSource(source)?.Bone ?? (AccessoryAssets.EarPosition(source).HasValue ? LeftEar : ChestBone);
        return FindAccessoryBone(bone) is null || AccessoryScene(source) is null ? null : new(source, bone, Vector3.Zero, Vector3.Zero, Vector3.One, false);
    }

    private AccessoryMount? AccessoryAt(int index)
    {
        if (_accessoryMounts is null || (uint)index >= (uint)_accessoryMounts.Count || _accessoryMounts[index] is not { } mount || !IsInstanceValid(mount))
            return null;

        return mount;
    }

    internal bool FocusAccessory(int index)
    {
        if (AccessoryAt(index) is not { } mount)
            return false;

        _focus = mount.GizmoTransform.Origin;
        UpdateCamera();

        return true;
    }

    internal string[] GetAccessoryBones()
    {
        if (_model is null)
            return [];

        var names = new HashSet<string>(StringComparer.Ordinal);
        if (FindAccessoryBone(LeftEar) is not null)
            names.Add(LeftEar);
        if (FindAccessoryBone(RightEar) is not null)
            names.Add(RightEar);
        for (int child = 0, count = _model.GetChildCount(); child < count; child++)
        {
            if (_model.GetChild(child) is Skeleton3D skeleton)
                for (int bone = 0, bones = skeleton.GetBoneCount(); bone < bones; bone++)
                    names.Add(skeleton.GetBoneName(bone));
        }

        return [.. names];
    }

    internal void SetAccessories(ImmutableArray<CharacterAccessory> items)
    {
        _accessories = items;
        if (_model is null || (items.IsEmpty && _accessoryMounts is null))
            return;

        var mounts = _accessoryMounts ??= new(items.Length);
        while (mounts.Count > items.Length)
        {
            int last = mounts.Count - 1;
            RemoveAccessoryMount(mounts[last]);
            mounts.RemoveAt(last);
        }

        for (int index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var mount = index < mounts.Count ? mounts[index] : null;
            if (mount is not null && IsInstanceValid(mount) && mount.Item.Source == item.Source && mount.Item.Bone == item.Bone && mount.IsBound())
            {
                if (mount.Item != item)
                {
                    mount.Apply(item);
                    if (PhotoPhysicsPaused)
                        mount.SetPhysicsProcess(false);
                }
                continue;
            }

            RemoveAccessoryMount(mount);
            mount = null;
            if (FindAccessoryBone(item.Bone) is { } target && AccessoryScene(item.Source) is { } scene)
            {
                if (_displayEnvironment.Sky is null)
                    ConfigureAccessoryLighting(_displayEnvironment);

                mount = new AccessoryMount { BoneName = target.Skeleton.GetBoneName(target.Index) };
                var visual = scene.Instantiate<Node3D>();
                mount.Build(item, visual);
                if (!item.Source.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                    CharacterShadows.AttachAccessoryCasters(visual, _camera);
                target.Skeleton.AddChild(mount);
                if (PhotoPhysicsPaused)
                    mount.SetPhysicsProcess(false);
            }
            if (index < mounts.Count)
                mounts[index] = mount;
            else
                mounts.Add(mount);
        }
    }

    private PackedScene? AccessoryScene(string source)
    {
        _accessoryScenes ??= new(StringComparer.OrdinalIgnoreCase);
        if (!_accessoryScenes.TryGetValue(source, out var scene))
        {
            scene = AccessoryAssets.Load(source, _ruleOverrides);
            _accessoryScenes.Add(source, scene);
        }

        return scene;
    }

    internal CardModelOverrides? AccessoryOverrides => _ruleOverrides;

    internal Godot.Collections.Dictionary<int, Color>? AccessoryDyeSlots(string source)
    {
        return AccessoryScene(source) is { } scene && scene.HasMeta(AccessoryAssets.DyeSlots)
            ? scene.GetMeta(AccessoryAssets.DyeSlots).AsGodotDictionary<int, Color>() : null;
    }

    private static void RemoveAccessoryMount(AccessoryMount? mount)
    {
        if (mount is not null && IsInstanceValid(mount))
            mount.Free();
    }

    internal readonly record struct AccessoryBone(Skeleton3D Skeleton, int Index);

    private AccessoryBone? FindAccessoryBone(string bone)
    {
        return _model is null ? null : FindAccessoryBone(_model, bone);
    }

    internal static AccessoryBone? FindAccessoryBone(Node3D model, string bone)
    {
        if (bone is LeftEar or RightEar)
        {
            if (model.GetNodeOrNull<Skeleton3D>("FaceRig") is not { } face)
                return null;

            ReadOnlySpan<string> frames = bone == LeftEar
                ? ["A00_O_mimiL", "S00_O_mimiL", "A00_O_mimi", "S00_O_mimi", "A00_N_kao", "S00_N_kao"]
                : ["A00_O_mimiR", "S00_O_mimiR", "A00_O_mimi", "S00_O_mimi", "A00_N_kao", "S00_N_kao"];
            foreach (var frame in frames)
            {
                int index = face.FindBone(frame);
                if (index >= 0)
                    return new(face, index);
            }
            return null;
        }

        for (int child = 0, count = model.GetChildCount(); child < count; child++)
        {
            if (model.GetChild(child) is not Skeleton3D skeleton)
                continue;

            int index = skeleton.FindBone(bone);
            if (index >= 0)
                return new(skeleton, index);
        }

        return null;
    }

    internal sealed partial class AccessoryMount : BoneAttachment3D
    {
        private const float SpringStrength = 150f;
        private const float Damping = 8f;
        private const float RestLength = 0.18f;
        private readonly Node3D _placement = new();
        private readonly Node3D _swing = new();
        private Transform3D _socket = Transform3D.Identity;
        private Vector3 _tip;
        private Vector3 _velocity;
        private bool _initialized;
        private readonly record struct DyeSurface(MeshInstance3D Mesh, int Surface, AccessoryDyeSlot Slot, StandardMaterial3D Original);
        private List<DyeSurface>? _dyeSurfaces;
        internal CharacterAccessory Item { get; private set; } = null!;
        internal Transform3D GizmoTransform => GlobalTransform * _socket.TranslatedLocal(Item.Position);

        internal bool IsBound()
        {
            return GetParent() is Skeleton3D rig && BoneIdx >= 0 && BoneIdx < rig.GetBoneCount() && rig.GetBoneName(BoneIdx) == BoneName;
        }

        internal void Build(CharacterAccessory item, Node3D visual)
        {
            if (item.Bone is LeftEar or RightEar && AccessoryAssets.EarPosition(item.Source) is { } earPosition)
            {
                var basis = item.Bone == RightEar ? Basis.FlipX : Basis.Identity;
                _socket = new(basis, basis * earPosition);
            }

            AddChild(_placement);
            _placement.AddChild(_swing);
            _swing.AddChild(visual);
            if (visual.HasMeta(AccessoryAssets.DyeSlots))
            {
                foreach (MeshInstance3D mesh in visual.FindChildren("*", "MeshInstance3D", true, false))
                {
                    for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
                    {
                        if (mesh.Mesh.SurfaceGetMaterial(surface) is not StandardMaterial3D material || !material.HasMeta(AccessoryAssets.DyeSlot))
                            continue;
                        _dyeSurfaces ??= [];
                        _dyeSurfaces.Add(new(mesh, surface, (AccessoryDyeSlot)material.GetMeta(AccessoryAssets.DyeSlot).AsInt32(), material));
                    }
                }
            }
            Apply(item);
        }

        internal void Apply(CharacterAccessory item)
        {
            var previous = Item;
            if (_dyeSurfaces is not null && (previous is null ? !item.Colors.IsEmpty : previous.Colors != item.Colors))
            {
                foreach (var binding in _dyeSurfaces)
                {
                    if (!item.Colors.TryGetValue(binding.Slot, out uint color))
                    {
                        binding.Mesh.SetSurfaceOverrideMaterial(binding.Surface, null);
                        continue;
                    }
                    if (binding.Mesh.GetSurfaceOverrideMaterial(binding.Surface) is not StandardMaterial3D dyed)
                    {
                        dyed = (StandardMaterial3D)binding.Original.Duplicate();
                        binding.Mesh.SetSurfaceOverrideMaterial(binding.Surface, dyed);
                    }
                    dyed.AlbedoColor = CharacterModel.ReadAppearanceColor(color) with { A = binding.Original.AlbedoColor.A };
                }
            }
            Item = item;
            if (previous is not null && previous.Position == item.Position && previous.Rotation == item.Rotation && previous.Scale == item.Scale && previous.Physics == item.Physics)
                return;

            var rotation = Basis.FromEuler(item.Rotation * (Mathf.Pi / 180f));
            _placement.Transform = _socket * new Transform3D(rotation * Basis.FromScale(item.Scale), item.Position);
            ResetSwing();
            SetPhysicsProcess(item.Physics);
        }

        internal void ResetSwing()
        {
            _initialized = false;
            _swing.Basis = Basis.Identity;
        }

        public override void _Ready()
        {
            SetPhysicsProcess(Item.Physics);
        }

        public override void _PhysicsProcess(double delta)
        {
            // Simulate the hanging tip in world coordinates while the piercing follows its bone exactly.
            var rest = _placement.GlobalTransform;
            var target = rest * (Vector3.Down * RestLength);
            if (!_initialized)
            {
                _initialized = true;
                _tip = target;
                _velocity = Vector3.Zero;
                return;
            }

            float seconds = (float)delta;
            _velocity = (_velocity + (target - _tip) * (SpringStrength * seconds)) * Mathf.Exp(-Damping * seconds);
            _tip += _velocity * seconds;
            var direction = _tip - rest.Origin;
            if (direction.IsZeroApprox() || rest.Basis.Determinant() == 0)
                return;

            var localDirection = (rest.Basis.Inverse() * direction).Normalized();
            _swing.Quaternion = new(Vector3.Down, localDirection);
        }
    }
}
