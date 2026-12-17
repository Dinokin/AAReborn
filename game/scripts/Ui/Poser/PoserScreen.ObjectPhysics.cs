using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly List<MovingProp> _movingProps = [];
    private bool _cameraOnlyColliders;
    private bool _draggingPropBranch;
    private bool _propsActive, _propsRunning;

    private void SetupProp(SceneEntry entry)
    {
        if (entry.Item.Kind != PoserItemKind.Object || entry.Visual is null || !entry.Pivot.IsVisibleInTree())
            return;

        entry.PropBody = PoserObjectPhysics.Create(entry.Pivot, entry.Visual, entry.Item.Movable);

        if (entry.PropBody is StaticBody3D fixedBody)
            for (SceneEntry? parent = _byId.GetValueOrDefault(entry.Item.ParentId); parent is not null; parent = _byId.GetValueOrDefault(parent.Item.ParentId))
            {
                if (parent.PropBody is not RigidBody3D carrier)
                    continue;

                carrier.AddCollisionExceptionWith(fixedBody);

                break;
            }

        if (entry.PropBody is not RigidBody3D body)
            return;

        // Parents must publish their simulated transform before a child converts its world pose to local space.
        int index = _movingProps.FindIndex(prop => entry.Pivot.IsAncestorOf(prop.Entry.Pivot));
        _movingProps.Insert(index < 0 ? _movingProps.Count : index, new MovingProp(entry, body));
        body.Freeze = !_propsRunning;
    }

    private void RemoveProp(SceneEntry entry)
    {
        if (entry.PropBody is not { } body)
            return;

        if (body is RigidBody3D)
        {
            _movingProps.RemoveAll(prop => prop.Entry == entry);
            entry.Pivot.Transform = entry.Item.LocalTransform;
        }

        entry.Pivot.RemoveChild(body);
        body.QueueFree();
        entry.PropBody = null;
    }

    private void RebuildPropBranch(SceneEntry entry)
    {
        if (!_propsActive)
            return;

        RemoveProp(entry);
        SetupProp(entry);

        for (TreeItem? row = entry.Row.GetFirstChild(); row is not null; row = row.GetNext())
            RebuildPropBranch(_byId[RowId(row)]);
    }

    private void StopProps()
    {
        if (!_propsActive)
            return;

        foreach (SceneEntry entry in _byId.Values)
            RemoveProp(entry);

        _propsActive = false;
        _propsRunning = false;
        _cameraOnlyColliders = false;
    }

    private void SetPropPlayback(bool running)
    {
        if (_propsRunning == running)
            return;

        _propsRunning = running;

        if (running)
            _cameraOnlyColliders = false;

        if (!_propsActive)
        {
            PreparePropColliders();

            return;
        }

        if (!running)
            CopyPropTransforms();

        foreach (MovingProp prop in _movingProps)
        {
            if (running)
            {
                prop.Body.Freeze = false;
                prop.Body.LinearVelocity = prop.LinearVelocity;
                prop.Body.AngularVelocity = prop.AngularVelocity;
            }
            else
            {
                prop.LinearVelocity = prop.Body.LinearVelocity;
                prop.AngularVelocity = prop.Body.AngularVelocity;
                prop.Body.Freeze = true;
                // Input and photo capture can pause between physics ticks, before the next solver pose is published.
                PhysicsServer3D.BodySetState(prop.Body.GetRid(), PhysicsServer3D.BodyState.Transform, prop.Body.GlobalTransform);
            }
        }
    }

    private void PreparePropColliders(bool forCameraOnly = false)
    {
        _propsActive = true;
        _cameraOnlyColliders = forCameraOnly;

        foreach (TreeItem row in DescendantRows(_treeRoot))
            SetupProp(_byId[RowId(row)]);
    }

    private void CopyPropTransforms()
    {
        foreach (MovingProp prop in _movingProps)
        {
            Transform3D pose = prop.Body.GlobalTransform;
            var target = new Transform3D(pose.Basis * prop.Stretch, pose.Origin);

            if (!prop.Entry.Pivot.GlobalTransform.IsEqualApprox(target))
                prop.Entry.Pivot.GlobalTransform = target;
        }
    }

    private void ResetPropPositions()
    {
        foreach (MovingProp prop in _movingProps)
        {
            prop.Entry.Pivot.Transform = prop.Entry.Item.LocalTransform;
            Transform3D pose = prop.Entry.Pivot.GlobalTransform;
            prop.Body.GlobalTransform = new Transform3D(pose.Basis * prop.Stretch.Inverse(), pose.Origin);
            prop.LinearVelocity = Vector3.Zero;
            prop.AngularVelocity = Vector3.Zero;
            prop.Body.LinearVelocity = Vector3.Zero;
            prop.Body.AngularVelocity = Vector3.Zero;
            prop.Body.Sleeping = false;
        }
    }

    private sealed class MovingProp(SceneEntry entry, RigidBody3D body)
    {
        internal readonly RigidBody3D Body = body;
        internal readonly SceneEntry Entry = entry;
        internal readonly Basis Stretch = body.GlobalBasis.Inverse() * entry.Pivot.GlobalBasis;
        internal Vector3 LinearVelocity, AngularVelocity;
    }
}