using AAReborn.Formats.AA2U;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal class PoserInstance(PoserItem item, Node3D pivot) : PoserBranch(item)
{
    internal readonly Node3D Pivot = pivot;
    internal readonly ulong PivotId = pivot.GetInstanceId();
    internal PoserObjectPhysics.Deformation? Deformation;
    internal string Error = "";
    internal PoserObjectParts? Parts;
    internal Performer? Player;
    internal StaticBody3D? PropBody;
    internal Node3D? Visual;
    internal Node3D? Grip => Player?.Current?.Binding?.Grip ?? Player?.BlendSource?.Grip;

    internal static Transform3D GripPlacement(Node3D grip, Node3D pivot)
    {
        Transform3D placement = grip.Transform;

        for (Node3D ancestor = grip.GetParentNode3D(); ancestor != pivot; ancestor = ancestor.GetParentNode3D())
            placement = ancestor.Transform * placement;

        return placement;
    }

    internal PoserPose CapturePose(Performer? paused)
    {
        if (paused is null)
            return Item.Pose;

        return Item.Pose with
        {
            Face = paused.PausedFace(),
            FaceSample = paused.CaptureFace(),
            Adjustments = default,
            PhysicsPaused = true,
            Joints = new Dictionary<string, Transform3D>(((PoserCharacter)Visual!).Adjustments, StringComparer.Ordinal)
        };
    }

    internal PoserItem CaptureStill(bool previewing)
    {
        PoserItem visible = VisibleTransform();

        if (Visual is not PoserCharacter actor)
            return Player is not null && Parts is { } parts ? parts.Capture(visible) : visible;

        if (previewing && Player is { } player)
        {
            player.CaptureJoints();

            return visible with
            {
                Pose = CapturePose(player),
                FaceOptions = player.AnimatedGaze
                    ? visible.FaceOptions with
                    {
                        Gaze = PoserGazeMode.Manual
                    }
                    : visible.FaceOptions
            };
        }

        return visible.Pose.PhysicsPaused
            ? visible
            : visible with
            {
                Pose = actor.PausePhysics(visible.Pose)
            };
    }

    internal PoserItem VisibleTransform()
    {
        if (Player is null)
            return Item;

        Transform3D transform = Pivot.Transform;

        return transform.IsEqualApprox(Item.LocalTransform) ? Item : Item.RelativeTo(Item.ParentId, transform);
    }

    internal PoserItem? ApplyPropFrames(AauPhotoPose.Prop prop)
    {
        PoserObjectParts frames = Parts ??= PoserObjectParts.Index(Visual!);
        var overrides = Item.Parts.ToBuilder();
        var matched = false;

        for (var index = 0; index < frames.Count; index++)
        {
            if (!prop.Joints.TryGetValue(frames.Name(index), out Transform3D transform))
                continue;

            var part = PoserPart.FromOffset(transform, Item.Parts.GetValueOrDefault(index).Hidden);
            matched = true;

            if (part == PoserPart.Identity)
                overrides.Remove(index);
            else
                overrides[index] = part;
        }

        return matched
            ? Item with
            {
                Parts = overrides.ToImmutable()
            }
            : null;
    }

    internal PoserItem? AttachedTo(PoserInstance parent, string bone, bool snap)
    {
        var actor = (PoserCharacter)parent.Visual!;
        Transform3D grip = actor.Rig.GetBoneWorldPose(actor.Rig.FindBone(bone));

        if (grip.Basis.Determinant() == 0)
            return null;

        Transform3D world = Pivot.GlobalTransform;
        Transform3D local = snap ? new Transform3D(Basis.FromScale(world.Basis.Scale / grip.Basis.Scale.Abs()), Vector3.Zero) : grip.AffineInverse() * world;

        return Item.RelativeTo(parent.Item.Id, local) with
        {
            ParentBone = bone
        };
    }
}