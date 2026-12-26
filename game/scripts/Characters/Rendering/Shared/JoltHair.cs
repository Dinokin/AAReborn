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
    private ushort _hairGroups;
    private ushort _hairMasks;
    private int _nextPart;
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

        using (var hierarchy = new CharacterModel.FrameHierarchy(root, Transform3D.Identity))
        {
            hierarchy.CopyHairReferences(root, rig, reference);
        }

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

    internal bool MatchesOutfit(CharacterSkeleton incoming, int sharedBones)
    {
        if (_dirty || _bodyVersion != body.GetVersion() || body.FindBone("a01_J_Neck_03") >= sharedBones)
            return false;

        if (Colliders is not null)
            foreach (BpsBody collider in Colliders.Bodies)
            {
                if (!UsesCollider(collider))
                    continue;

                int bone = body.FindBone(collider.Name);

                if (bone >= sharedBones || (bone < 0 && incoming.FindBone(collider.Name) >= 0))
                    return false;
            }

        return true;
    }

    internal void AcceptBodyLayout()
    {
        _bodyVersion = body.GetVersion();
    }

    internal bool AcceptSliderPose()
    {
        if (_dirty)
            return false;

        var changed = false;

        foreach (HairLockModifier part in _parts)
        {
            ulong version = part.Rig.GetVersion();
            changed |= part.Version != version;
            part.Version = version;
        }

        return changed;
    }

    internal bool UsesChangedBones(HashSet<int> changed)
    {
        if (_dirty || _parts.Count == 0 || changed.Count == 0)
            return false;

        const int stackBoneLimit = 2048;
        int count = body.GetBoneCount();
        Span<int> parents = count <= stackBoneLimit ? stackalloc int[count] : new int[count];
        body.ReadParentIndices(parents);

        if (Affected("a01_J_Neck_03", parents))
            return true;

        if (Colliders is null)
            return false;

        foreach (BpsBody collider in Colliders.Bodies)
        {
            if (UsesCollider(collider) && Affected(collider.Name, parents))
                return true;
        }

        return false;

        bool Affected(string name, Span<int> hierarchy)
        {
            int bone = body.FindBone(name);

            while (bone >= 0)
            {
                if (changed.Contains(bone))
                    return true;

                // Subsequent colliders can stop where their paths meet an already checked branch.
                int parent = hierarchy[bone];
                hierarchy[bone] = -1;
                bone = parent;
            }

            return false;
        }
    }

    internal void Reset()
    {
        _nextPart = 0;
        Runtime?.Change(Part.Hair, ActionKind.Reset);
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
            Runtime?.Change(Part.Hair, ActionKind.Invalidate);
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

    internal void PrepareRig(CharacterSkeleton rig, bool allowBinding)
    {
        // Hair skeletons are siblings processed in attachment order. Recheck after reordering or a refit.
        if (_nextPart != 0 && !_dirty && _bodyVersion == body.GetVersion())
        {
            HairLockModifier expected = _parts[_nextPart];

            if (expected.Rig == rig && expected.Version == rig.GetVersion())
            {
                _nextPart++;

                if (_nextPart == _parts.Count)
                    _nextPart = 0;

                return;
            }
        }

        Prepare(allowBinding);

        if (!_dirty && _parts.Count > 1 && _parts[0].Rig == rig)
            _nextPart = 1;
    }

    internal void Prepare(bool allowBinding)
    {
        _nextPart = 0;

        if (Runtime is null)
            return;

        if (!_dirty && NeedsRefit())
            Refit();

        bool enabled = Active && (!_dirty || allowBinding);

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