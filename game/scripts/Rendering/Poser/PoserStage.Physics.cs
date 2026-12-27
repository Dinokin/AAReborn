using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Objects;
using AAReborn.Rendering.Poser.Playback;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserStage<T> where T : PoserInstance
{
    internal T? PendingPartCollision;
    private bool _cameraOnlyColliders;
    private ulong _pelvisSupportId;
    internal bool PropsActive { get; private set; }

    internal ulong SupportId => PropsActive && !_cameraOnlyColliders ? _pelvisSupportId : 0;

    internal void AddSupportProbe()
    {
        var probe = new RayCast3D
        {
            Enabled = false,
            ExcludeParent = false,
            CollisionMask = PoserObjectPhysics.ObjectLayer
        };

        View.AddChild(probe);
        _pelvisSupportId = probe.GetInstanceId();
    }

    internal void SetupProp(T entry)
    {
        if (entry.Item.Kind != PoserItemKind.Object || entry.Visual is null || !entry.Pivot.IsVisibleInTree())
            return;

        entry.Deformation = entry.Item.AnimatedCollision ? new PoserObjectPhysics.Deformation() : null;
        entry.PropBody = PoserObjectPhysics.Create(entry.Pivot, entry.Visual, entry.Deformation);

        if (entry.PropBody is null)
            entry.Deformation = null;
    }

    internal void SuspendPropBranch(T entry)
    {
        RemoveProp(entry);

        foreach (T child in entry.Descendants())
            RemoveProp(child);
    }

    private void RemoveProp(T entry)
    {
        if (PendingPartCollision == entry)
            PendingPartCollision = null;

        if (entry.PropBody is not { } body)
            return;

        entry.Pivot.RemoveChild(body);
        body.QueueFree();
        entry.PropBody = null;
        entry.Deformation = null;
    }

    internal void ApplyPartCollision(T entry, PoserObjectParts.Change change)
    {
        if (change == PoserObjectParts.Change.Transform && entry.Deformation is { } deformation)
        {
            if (PendingPartCollision == entry)
                PendingPartCollision = null;

            NativeSequence.UpdateProps([deformation.Binding]);
        }
        else
        {
            RemoveProp(entry);
            SetupProp(entry);
        }
    }

    internal void RebuildPropBranch(T entry)
    {
        if (!PropsActive)
            return;

        RemoveProp(entry);
        SetupProp(entry);

        foreach (T child in entry.Children)
            RebuildPropBranch(child);
    }

    internal void StopProps()
    {
        if (!PropsActive)
            return;

        foreach (T entry in Items.Values)
        {
            RemoveProp(entry);

            if (entry.Item.Kind == PoserItemKind.Object && entry.Visual is not null)
                PoserObjectPhysics.UseVisual(entry.Visual, true);
        }

        PropsActive = false;
        _cameraOnlyColliders = false;
    }

    internal void PreparePropColliders(bool forCameraOnly = false)
    {
        _cameraOnlyColliders = forCameraOnly;

        if (PropsActive)
            return;

        PropsActive = true;

        foreach (T entry in Hierarchy.Descendants())
        {
            if (entry.Item.Kind == PoserItemKind.Object && entry.Visual is not null)
                PoserObjectPhysics.UseVisual(entry.Visual, false);

            SetupProp(entry);
        }
    }

    internal void HoldPhysics(bool held, List<PoserCharacter>? changed = null)
    {
        foreach (T entry in Characters)
        {
            if (entry.Visual is not PoserCharacter actor || (held && !actor.BodyDriven && entry.Item.Pose.PhysicsPaused))
                continue;

            if (actor.SequenceRig.Physics.Secondary.Runtime is { } runtime && runtime.Held != held)
            {
                runtime.Hold(held);
                changed?.Add(actor);
            }
        }
    }

    internal Dictionary<Guid, byte[]> CapturePhysics(bool capturePlayback)
    {
        var physics = new Dictionary<Guid, byte[]>();

        foreach ((Guid id, T entry) in Items)
        {
            if (entry.Visual is PoserCharacter actor && (actor.BodyDriven ? capturePlayback : !entry.Item.Pose.PhysicsPaused) && actor.SequenceRig.Physics.Secondary.Runtime is { } runtime)
                physics.Add(id, runtime.CaptureSimulation());
        }

        return physics;
    }

    internal bool RestorePhysics(PoserSession session, PoserPlayback playback)
    {
        var compatible = true;

        foreach ((Guid id, byte[] simulation) in session.Physics)
        {
            if (!Items.TryGetValue(id, out T? entry) || entry.Visual is not PoserCharacter actor || actor.SequenceRig.Physics.Secondary.Runtime?.RestoreSimulation(simulation) != true)
            {
                compatible = false;

                break;
            }
        }

        if (!compatible)
        {
            playback.SetPhysics(false);

            foreach (T entry in Items.Values)
            {
                if (entry.Visual is PoserCharacter actor)
                {
                    actor.SequenceRig.Physics.Refit();
                    actor.SequenceRig.ResetSprings();
                }
            }
        }

        return compatible;
    }
}