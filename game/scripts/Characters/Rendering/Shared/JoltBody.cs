using System.Runtime.InteropServices;
using AAReborn.Content.Original;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal enum ChestSoftness : byte
{
    Soft = 0,
    Medium = 1,
    Hard = 2
}

internal sealed partial class JoltBody : Node
{
    private readonly List<Decoration> _decorations = [];
    private readonly List<MeshInstance3D> _sources = [];

    private bool _dirty = true;
    private CharacterSkeleton _rig = null!;
    private Settings _settings = new(1, GluteAnimationSides.None);
    private ulong _version;

    internal bool Running { get; private set; } = true;

    internal NativeCharacter? Runtime
    {
        get;
        set
        {
            field = value;
            _dirty = true;

            if (value is null)
                return;

            value.Change(Part.Body, Running ? ActionKind.Run : ActionKind.Suspend);
        }
    }

    internal GluteAnimationSides AnimatedSides
    {
        set => SetSettings(_settings with { Mask = value });
    }

    internal void SetChestSoftness(ChestSoftness softness)
    {
        float flexibility = softness switch
        {
            ChestSoftness.Soft => 1.3f,
            ChestSoftness.Medium => 1f,
            ChestSoftness.Hard => 0.65f,
            _ => 1f
        };

        SetSettings(_settings with { Flexibility = flexibility });
    }

    private void SetSettings(Settings settings)
    {
        if (_settings == settings)
            return;

        _settings = settings;

        if (!_dirty)
            Runtime?.Bind(Part.Body, _rig.Handle, (int)Operation.Settings, ref _settings);
    }

    internal void SetRunning(bool running)
    {
        if (Running == running)
            return;

        Running = running;

        if (running)
            Runtime?.Change(Part.Body, ActionKind.Run);
        else
            Clear();

    }

    internal void Refit()
    {
        if (_dirty)
            return;

        _dirty = true;
        Runtime?.Change(Part.Body, ActionKind.Invalidate);
    }

    public override void _Ready()
    {
        _rig = GetParent<CharacterSkeleton>();
        _rig.GetParent().ChildOrderChanged += Refit;
        _rig.VisibilityChanged += Refit;
        Refit();
    }

    public override void _ExitTree()
    {
        _rig.GetParent().ChildOrderChanged -= Refit;
        _rig.VisibilityChanged -= Refit;
        Clear();
        RequestReady();
    }

    private void Clear()
    {
        Runtime?.Change(Part.Body, ActionKind.Release);

        foreach (Decoration piece in _decorations)
        {
            if (IsInstanceValid(piece.Node) && piece.Node.Mesh == piece.Dynamic)
                piece.Node.Mesh = piece.Original;
        }

        _decorations.Clear();

        foreach (MeshInstance3D source in _sources)
        {
            if (IsInstanceValid(source))
                source.VisibilityChanged -= Refit;
        }

        _sources.Clear();
        _dirty = true;
    }

    private Region ResolveRegion(string side, bool chest)
    {
        string stem = chest ? $"a01_J_Mune{side}_0" : $"a01_J_Siri{side}_0";
        int root = _rig.FindBone(stem + (chest ? "1" : "10"));
        int tip = _rig.FindBone(stem + (chest ? "2" : "20"));
        int start = _rig.FindBone(chest ? $"a01_J_Arm{side}_01" : $"a01_J_Upleg{side}_010");
        int end = _rig.FindBone(chest ? $"a01_J_Ude{side}_01" : $"a01_J_Leg{side}_01");

        return new Region(root, tip, start, end, chest ? GluteAnimationSides.None : side == "L" ? GluteAnimationSides.Left : GluteAnimationSides.Right);
    }

    private Role? SelectMesh(MeshInstance3D node, Skin skin)
    {
        string lower = node.Name.ToString().ToLowerInvariant();
        bool ribbon = lower.Contains("ribon") || lower.Contains("ribbon") || lower.Contains("strap") || lower.Contains("necktie");
        bool ornament = ribbon || lower.Contains("pendant") || lower.Contains("charm") || lower.Contains("earring");

        if (!ornament)
            return lower.Contains("_body") ? Role.Body : Role.Clothing;

        for (int bind = 0, count = skin.GetBindCount(); bind < count; bind++)
        {
            int bone = skin.GetBindBone(bind);

            if (bone < 0)
                continue;

            string joint = _rig.GetBoneName(bone);

            if (joint.Contains("_SK_") || joint.Contains("_kami"))
                return null;
        }

        return node.Mesh is ArrayMesh ? ribbon ? Role.Ribbon : Role.Pendant : null;
    }

    private unsafe void Bind()
    {
        Clear();
        _version = _rig.GetVersion();

        Region* regions = stackalloc Region[] { ResolveRegion("L", true), ResolveRegion("R", true), ResolveRegion("L", false), ResolveRegion("R", false) };
        var meshes = new List<MeshInput>();
        var selected = new List<MeshInstance3D>();

        foreach (MeshInstance3D mesh in _rig.GetParent().FindChildren("*", "MeshInstance3D", true, false))
        {
            if (mesh.GetParent() is MeshInstance3D || mesh.Skin is not { } skin || mesh.GetNodeOrNull<CharacterSkeleton>(mesh.Skeleton) != _rig)
                continue;

            mesh.VisibilityChanged += Refit;
            _sources.Add(mesh);

            if (!mesh.IsVisibleInTree() || SelectMesh(mesh, skin) is not { } role)
                continue;

            selected.Add(mesh);
            meshes.Add(new MeshInput { Mesh = mesh.Mesh.GetInstanceId(), Skin = skin.GetInstanceId(), Role = role });
        }

        Span<MeshInput> inputs = CollectionsMarshal.AsSpan(meshes);

        fixed (MeshInput* sources = inputs)
        {
            var input = new BodyInput((nint)regions, (nint)sources, 4, meshes.Count);
            Runtime!.Bind(Part.Body, _rig.Handle, (int)Operation.Settings, ref _settings);
            Runtime.Bind(Part.Body, _rig.Handle, (int)Operation.Fit, ref input);

            bool hasPieces = false;
            for (var index = 0; index < inputs.Length; index++)
            {
                if (inputs[index].Shape != PieceShape.Excluded)
                {
                    hasPieces = true;
                    if (inputs[index].Shape == PieceShape.Hanging)
                        inputs[index].Destination = SelectPiece(selected[index]);
                }
            }

            if (hasPieces)
                Runtime.Bind(Part.Body, _rig.Handle, (int)Operation.Draw, ref input);
        }

        _dirty = false;
    }

    private ulong SelectPiece(MeshInstance3D node)
    {
        var original = (ArrayMesh)node.Mesh;
        ArrayMesh dynamicMesh = JoltHair.CopyMesh(original);
        node.Mesh = dynamicMesh;
        _decorations.Add(new Decoration(node, original, dynamicMesh));

        return dynamicMesh.GetInstanceId();
    }

    internal void Prepare()
    {
        if (Runtime is null)
            return;

        if (!Running || !_rig.IsVisibleInTree())
        {
            if (_sources.Count != 0 || !_dirty)
                Clear();

            return;
        }

        if (!_dirty && _rig.GetVersion() == _version)
            return;

        try
        {
            Bind();
        }
        catch
        {
            Clear();

            throw;
        }
    }

    private enum Operation
    {
        Fit = 0,
        Draw = 1,
        Settings = 2
    }

    private enum Role
    {
        Clothing = 0,
        Body = 1,
        Ribbon = 2,
        Pendant = 3
    }

    private enum PieceShape
    {
        Excluded = 0,
        Rigid = 1,
        Hanging = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Region(int Root, int Tip, int Start, int End, GluteAnimationSides Side);

    [StructLayout(LayoutKind.Sequential)]
    private struct MeshInput
    {
        internal ulong Mesh;
        internal ulong Skin;
        internal Role Role;
        internal PieceShape Shape;
        internal ulong Destination;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BodyInput(nint Regions, nint Meshes, int RegionCount, int MeshCount);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Settings(float Flexibility, GluteAnimationSides Mask);

    private readonly record struct Decoration(MeshInstance3D Node, ArrayMesh Original, ArrayMesh Dynamic);
}