using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using static AAReborn.Rendering.Characters.Shared.Native.NativeCharacter;

namespace AAReborn.Rendering.Characters.Shared.Physics;

internal sealed partial class JoltGarment : Node
{
    internal static readonly StringName CollisionGroup = new("_aa_cloth_geometry");
    private readonly List<Replacement> _replacements = [];
    private readonly List<SourceMesh> _sources = [];
    private bool _campus;
    private int _captureCount;
    private bool _checkVisibility;
    private bool _dirty = true;
    private Drape _fit;
    private bool _redrape;
    private CharacterSkeleton _rig = null!;
    private bool _running = true;
    private ulong _version;

    internal NativeCharacter? Runtime
    {
        get;
        set
        {
            if (field == value)
                return;

            if (field is not null || (!_campus && !AwaitingPose))
            {
                Clear();
                _dirty = true;
            }

            field = value;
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

            if (_campus)
            {
                if (value)
                {
                    RestoreMeshes();
                }
                else if (!_dirty && !AwaitingPose && _replacements.Count > 0)
                {
                    ApplyReplacements(_boundHip);
                    Runtime?.Change(Part.Garment, ActionKind.Reset);
                }
            }
            else
            {
                if (value)
                    Clear();

                Refit();
            }

            UpdateMode();
        }
    }

    internal bool AwaitingPose => _pendingHip >= 0;

    private bool CheckTreeVisibility => !_campus && Runtime is not null && !AwaitingPose;

    internal void SetDrape(Drape fit)
    {
        // Switching directly between seated poses must drape the cloth over the new leg positions.
        if (fit != Drape.Seated && _fit == fit)
            return;

        _fit = fit;

        if (_campus)
            _redrape = !_dirty;
        else
            Refit();
    }

    public override void _Ready()
    {
        _rig = GetParent<CharacterSkeleton>();
        _rig.GetParent().ChildOrderChanged += Refit;

        if (!_campus)
        {
            _rig.VisibilityChanged += SourceVisibilityChanged;

            if (!AwaitingPose)
                Refit();
        }
    }

    public override void _ExitTree()
    {
        _rig.GetParent().ChildOrderChanged -= Refit;

        if (!_campus)
            _rig.VisibilityChanged -= SourceVisibilityChanged;

        Clear();
        _jointRoles = null;
        RequestReady();
    }

    public override void _Notification(int what)
    {
        if (_campus)
            return;

        if (what == NotificationDisabled)
            Clear();
        else if (what == NotificationEnabled)
            Refit();
    }

    internal bool MarkDirty()
    {
        if (_dirty)
            return false;

        _dirty = true;

        return true;
    }

    internal void Refit()
    {
        if (MarkDirty())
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

    internal void PrepareBinding(bool campus, bool simulate = true)
    {
        _campus = campus;
        _rig = GetParent<CharacterSkeleton>();

        if (simulate && !Authored && _running)
            Bind();
    }

    internal bool PendingMesh(OrderedCharacterMesh mesh)
    {
        foreach (Replacement replacement in _replacements)
        {
            if (replacement.Node == mesh)
                return true;
        }

        return false;
    }

    private void SourceVisibilityChanged()
    {
        if (_campus || AwaitingPose)
            _checkVisibility = true;
        else
            Refit();
    }

    private static bool SourceVisible(MeshInstance3D mesh, Node? model)
    {
        if (model is null)
            return mesh.IsVisibleInTree();

        // Room visibility changes must not rebuild a character's collision geometry.
        for (Node node = mesh; node != model; node = node.GetParent())
        {
            if (node is Node3D { Visible: false })
                return false;
        }

        return true;
    }

    internal void Prepare()
    {
        if (Authored || !_running || Runtime is null)
            return;

        if (_checkVisibility && !_dirty)
        {
            _checkVisibility = false;
            Node? model = CheckTreeVisibility ? null : _rig.GetParent();

            foreach (SourceMesh source in _sources)
            {
                if (source.Visible != SourceVisible(source.Mesh, model))
                {
                    Refit();

                    break;
                }
            }
        }

        bool refit = _dirty || _version != _rig.GetVersion();

        if (AwaitingPose || refit)
            try
            {
                if (refit)
                {
                    _redrape = false;
                    Bind();
                }
                else
                {
                    AttachCampusBinding();
                }
            }
            catch
            {
                _dirty = true;

                if (_replacements.Count == 0)
                    Runtime.Change(Part.Garment, ActionKind.Release);

                Clear();

                throw;
            }

        if (_redrape)
        {
            if (_replacements.Count > 0)
                BindGarment(Runtime, _rig.Handle, (int)Operation.Redrape, ref _fit);

            _redrape = false;
        }
    }

    private void RestoreMeshes()
    {
        foreach (Replacement replacement in _replacements)
        {
            if (!IsInstanceValid(replacement.Node) || replacement.Node.Mesh != replacement.Dynamic)
                continue;

            CharacterShadows.RebindGarment(replacement.Node, replacement.Original, replacement.Skin);
        }
    }

    private void Clear()
    {
        if (_replacements.Count > 0)
        {
            Runtime?.Change(Part.Garment, ActionKind.Release);
            RestoreMeshes();
        }

        _pendingHip = -1;
        _replacements.Clear();
        _captureCount = 0;

        foreach (SourceMesh source in _sources)
        {
            if (IsInstanceValid(source.Mesh))
                source.Mesh.VisibilityChanged -= SourceVisibilityChanged;
        }

        _sources.Clear();
    }

    private readonly record struct SourceMesh(MeshInstance3D Mesh, bool Visible);
}