using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair(CharacterSkeleton body)
{
    private readonly List<HairLockModifier> _parts = [];
    private readonly List<Replacement> _replacements = [];
    private ulong _bodyVersion;
    private bool _dirty = true;
    private bool? _enabled;
    private bool _running = true;

    internal NativeCharacter? Runtime
    {
        get;
        set
        {
            if (field == value)
                return;

            Restore();
            _dirty = true;
            _enabled = null;
            field = value;
        }
    }

    internal CharacterSkeleton Body => body;
    internal bool Active => _running && _parts.Count > 0 && Runtime is not null && body.IsVisibleInTree();

    private bool NeedsRefit()
    {
        if (_dirty || _bodyVersion != body.GetVersion())
            return true;

        foreach (HairLockModifier part in _parts)
        {
            if (part.Version != part.Rig.GetVersion())
                return true;
        }

        return false;
    }

    internal void Attach(CharacterSkeleton rig, List<MeshInstance3D> meshes)
    {
        var part = new HairLockModifier { Simulation = this, Rig = rig, Sources = meshes };
        _parts.Add(part);
        rig.AddChild(part);
        Refit();
    }

    internal void Detach(CharacterSkeleton rig)
    {
        for (var i = 0; i < _parts.Count; i++)
        {
            if (_parts[i].Rig != rig)
                continue;

            Release();
            _parts.RemoveAt(i);

            return;
        }
    }

    internal void Reset()
    {
        Runtime?.Change(Part.Hair, ActionKind.Reset);
    }

    internal void Refit()
    {
        if (!_dirty)
            Runtime?.Change(Part.Hair, ActionKind.Invalidate);

        _dirty = true;
    }

    internal void SetRunning(bool running)
    {
        if (_running == running)
            return;

        _running = running;

        if (!running)
            Release();
    }

    internal void Release()
    {
        if (!_dirty)
            Runtime?.Change(Part.Hair, ActionKind.Release);

        Restore();
        _dirty = true;
    }

    internal void Prepare(double delta)
    {
        if (Runtime is null)
            return;

        if (!_dirty && NeedsRefit())
            Refit();

        bool enabled = Active && (!_dirty || delta > 0);

        if (enabled != _enabled)
        {
            Runtime.Change(Part.Hair, enabled ? ActionKind.Run : ActionKind.Suspend);
            _enabled = enabled;
        }

        if (!enabled || !_dirty)
            return;

        Restore();

        try
        {
            Bind();
            _bodyVersion = body.GetVersion();
            _dirty = false;
        }
        catch
        {
            Runtime.Change(Part.Hair, ActionKind.Release);
            Restore();

            throw;
        }
    }
}

internal sealed partial class HairLockModifier : Node
{
    internal CharacterSkeleton Rig = null!;
    internal JoltHair Simulation = null!;
    internal List<MeshInstance3D> Sources = null!;
    internal ulong Version;

    public override void _Ready()
    {
        Rig.VisibilityChanged += Simulation.Reset;
        Simulation.Refit();
    }

    public override void _ExitTree()
    {
        Rig.VisibilityChanged -= Simulation.Reset;
        Simulation.Release();
        RequestReady();
    }
}