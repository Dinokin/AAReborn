using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeCharacter;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair(CharacterSkeleton body)
{
    private readonly List<HairLockModifier> _parts = [];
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

            _dirty = true;
            _enabled = null;
            field = value;
        }
    }

    internal BpsModel? Colliders { get; set; }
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

    internal void Attach(CharacterSkeleton rig, BpsModel physics, XxFrame root)
    {
        var reference = new Transform3D[rig.GetBoneCount()];
        Capture(root, Transform3D.Identity, true);

        var part = new HairLockModifier
        {
            Simulation = this,
            Rig = rig,
            Physics = physics,
            Reference = reference
        };

        _parts.Add(part);
        rig.AddChild(part);
        Refit();

        void Capture(XxFrame frame, Transform3D parent, bool isRoot)
        {
            Transform3D transform = isRoot && !frame.AauTransformParent ? parent : NativeAnimation.Compose(parent, frame.Transform);
            int bone = rig.FindBone(frame.Name);

            if (bone >= 0 && reference[bone] == default)
                reference[bone] = transform;

            foreach (XxFrame child in frame.Children)
                Capture(child, transform, isRoot && frame.AauTransformParent);
        }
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

        try
        {
            Bind();
            _bodyVersion = body.GetVersion();
            _dirty = false;
        }
        catch
        {
            Runtime.Change(Part.Hair, ActionKind.Release);

            throw;
        }
    }
}

internal sealed partial class HairLockModifier : Node
{
    internal BpsModel Physics = null!;
    internal Transform3D[] Reference = null!;
    internal CharacterSkeleton Rig = null!;
    internal JoltHair Simulation = null!;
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