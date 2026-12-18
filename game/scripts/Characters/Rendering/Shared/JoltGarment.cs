using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltGarment : Node
{
    private readonly List<Replacement> _replacements = [];
    private readonly List<MeshInstance3D> _sources = [];
    private int _captureCount;
    private bool _dirty = true;
    private int _hip;
    private float _legLength;
    private CharacterSkeleton _rig = null!;
    private bool _running = true;

    private RayCast3D? _stage;
    private ulong _version;

    internal NativeCharacter? Runtime
    {
        get;
        set
        {
            if (field == value)
                return;

            Clear();
            field = value;
            _dirty = true;
            UpdateMode();
        }
    }

    internal bool Authored
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;

            if (value)
                Clear();

            Refit();
            UpdateMode();
        }
    }

    internal void EnableStage(uint layer)
    {
        _stage = new RayCast3D { Enabled = false, CollisionMask = layer };
        AddChild(_stage);
    }

    internal Contact StageContact()
    {
        if (_stage is null || !_running || _replacements.Count == 0)
            return default;

        Transform3D world = _rig.GlobalTransform;
        _stage.GlobalPosition = world * _rig.GetBoneGlobalPose(_hip).Origin;
        _stage.TargetPosition = Vector3.Down * world.Basis.Y.Length() * _legLength;
        _stage.ForceRaycastUpdate();

        return _stage.IsColliding() ? new Contact(world.AffineInverse() * _stage.GetCollisionPoint(), _stage.GetCollisionNormal()) : default;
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

    public override void _Notification(int what)
    {
        if (what == NotificationDisabled)
            Clear();
        else if (what == NotificationEnabled)
            Refit();
    }

    internal void Refit()
    {
        if (_dirty)
            return;

        _dirty = true;
        Runtime?.Change(Part.Garment, ActionKind.Invalidate);
    }

    internal void SetRunning(bool running)
    {
        if (_running == running)
            return;

        _running = running;

        if (running)
            Refit();

        UpdateMode();
    }

    private void UpdateMode()
    {
        Runtime?.Change(Part.Garment, _running && !Authored ? ActionKind.Run : ActionKind.Suspend);
    }

    internal void CapturePose(Dictionary<string, Transform3D> joints)
    {
        if (_captureCount == 0 || _dirty || Authored || _version != _rig.GetVersion() || Runtime is null)
            return;

        var offsets = new JointOffset[_captureCount];
        int count = Runtime.CaptureGarment(_rig.Handle, offsets);

        for (var i = 0; i < count; i++)
            joints[_rig.GetBoneName(offsets[i].Index)] = new Transform3D(Basis.Identity, offsets[i].Offset);
    }

    internal void Prepare()
    {
        if (Authored || !_running || Runtime is null)
            return;

        if (_dirty || _version != _rig.GetVersion())
            try
            {
                Bind();
            }
            catch
            {
                _dirty = true;

                if (_replacements.Count == 0)
                    Runtime.Change(Part.Garment, ActionKind.Release);

                Clear();

                throw;
            }
    }

    private void Clear()
    {
        if (_replacements.Count > 0)
            Runtime?.Change(Part.Garment, ActionKind.Release);

        foreach (Replacement replacement in _replacements)
        {
            if (!IsInstanceValid(replacement.Node) || replacement.Node.Mesh != replacement.Dynamic)
                continue;

            replacement.Node.Mesh = replacement.Original;
            CharacterSurface.Rebind(replacement.Node, replacement.Skin);
        }

        _replacements.Clear();
        _captureCount = 0;

        foreach (MeshInstance3D mesh in _sources)
        {
            if (IsInstanceValid(mesh))
                mesh.VisibilityChanged -= Refit;
        }

        _sources.Clear();
    }

    internal readonly record struct Contact(Vector3 Point, Vector3 Normal);
}