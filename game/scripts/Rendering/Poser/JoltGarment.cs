using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class JoltGarment : Node
{
    private readonly List<ulong> _cpuSkins = [];
    private readonly List<Replacement> _replacements = [];
    private readonly List<MeshInstance3D> _sources = [];
    private readonly RayCast3D _stage = new() { Enabled = false, CollisionMask = PoserObjectPhysics.ObjectLayer };
    private int _captureCount;
    private bool _dirty = true;
    private int _hip;
    private float _legLength;
    private bool _reset;
    private CharacterSkeleton _rig = null!;
    private bool _running = true;
    private ulong _version;

    public override void _Ready()
    {
        _rig = GetParent<CharacterSkeleton>();
        ProcessPhysicsPriority = int.MaxValue - 1;

        if (_stage.GetParent() is null)
            AddChild(_stage);

        _rig.GetParent().ChildOrderChanged += Refit;
        _rig.VisibilityChanged += Refit;
        SetPhysicsProcess(_running);
    }

    public override void _ExitTree()
    {
        _rig.GetParent().ChildOrderChanged -= Refit;
        _rig.VisibilityChanged -= Refit;
        Clear();
        RequestReady();
    }

    private void Refit()
    {
        _dirty = true;
    }

    internal void SetRunning(bool running)
    {
        _running = running;
        SetPhysicsProcess(running);
    }

    internal void ResetPose()
    {
        if (IsInsideTree() && !_running)
            Clear();
        else
            _reset = true;
    }

    internal unsafe void CapturePose(Dictionary<string, Transform3D> joints)
    {
        if (_dirty || _captureCount == 0 || _version != _rig.GetVersion())
            return;

        var offsets = new JointOffset[_captureCount];

        fixed (JointOffset* output = offsets)
        {
            int count = _rig.Send(CharacterSkeleton.Command.CaptureGarment, offsets.Length, output);

            for (var index = 0; index < count; index++)
                joints[_rig.GetBoneName(offsets[index].Index)] = new Transform3D(Basis.Identity, offsets[index].Offset);
        }
    }

    public override unsafe void _PhysicsProcess(double delta)
    {
        if (_dirty || _version != _rig.GetVersion())
        {
            Bind();
            _reset = false;
        }

        if (_replacements.Count == 0)
            return;

        Transform3D world = _rig.GlobalTransform;
        _stage.GlobalPosition = world * _rig.GetBoneGlobalPose(_hip).Origin;
        _stage.TargetPosition = Vector3.Down * world.Basis.Y.Length() * _legLength;
        _stage.ForceRaycastUpdate();
        bool supported = _stage.IsColliding();
        var frame = new Frame(world, _reset ? 0 : delta, supported ? world.AffineInverse() * _stage.GetCollisionPoint() : default, supported ? _stage.GetCollisionNormal() : default);
        _rig.Send(CharacterSkeleton.Command.StepGarment, fields: &frame);
        _reset = false;

        foreach (ulong skin in _cpuSkins)
            _rig.GeometryChanged(skin);
    }

    private unsafe void Clear()
    {
        _dirty = true;

        if (_replacements.Count != 0)
            _rig.Send(CharacterSkeleton.Command.ClearGarment);

        foreach (MeshInstance3D mesh in _sources)
        {
            if (IsInstanceValid(mesh))
                mesh.VisibilityChanged -= Refit;
        }

        _sources.Clear();

        foreach (Replacement replacement in _replacements)
        {
            if (!IsInstanceValid(replacement.Node) || replacement.Node.Mesh != replacement.Dynamic)
                continue;

            replacement.Node.Mesh = replacement.Original;
            CharacterSurface.Rebind(replacement.Node, replacement.Skin);
        }

        _cpuSkins.Clear();
        _replacements.Clear();
        _captureCount = 0;
    }

    private readonly record struct Frame(Transform3D World, double Elapsed, Vector3 StagePoint, Vector3 StageNormal);
    private readonly record struct JointOffset(int Index, Vector3 Offset);
}