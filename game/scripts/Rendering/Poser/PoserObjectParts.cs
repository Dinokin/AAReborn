using System.Collections.Immutable;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed class PoserObjectParts
{
    [Flags]
    internal enum Change
    {
        None = 0,
        Visibility = 1,
        Transform = 2
    }

    private readonly List<Frame> _frames = [];

    internal int Count => _frames.Count;
    internal int Selected { get; set; }

    internal static PoserObjectParts Index(Node3D visual)
    {
        var parts = new PoserObjectParts();
        parts.AddChildren(visual, -1);

        return parts;
    }

    private void AddChildren(Node3D parent, int parentIndex)
    {
        // Preorder is stable across loads, even when the model has duplicate frame names.
        for (int index = 0, count = parent.GetChildCount(); index < count; index++)
        {
            var node = parent.GetChild<Node3D>(index);
            int frame = _frames.Count;
            _frames.Add(new Frame(node, PoserMotion.SpatialName(node), node.Transform, parentIndex, node.Visible));
            AddChildren(node, frame);
        }
    }

    internal string Name(int index)
    {
        return _frames[index].Name;
    }

    internal Transform3D Rest(int index)
    {
        return _frames[index].Rest;
    }

    internal int Parent(int index)
    {
        return _frames[index].Parent;
    }

    internal Node3D Node(int index)
    {
        return _frames[index].Node;
    }

    internal PoserItem Capture(PoserItem item)
    {
        var parts = item.Parts.ToBuilder();
        var joints = ImmutableArray.CreateBuilder<PropJoint>();

        for (int index = 0; index < _frames.Count; index++)
        {
            Frame frame = _frames[index];
            Transform3D pose = frame.Node.Transform;
            PoserPart current = item.Parts.GetValueOrDefault(index, PoserPart.Identity);

            if (!pose.IsEqualApprox(frame.Rest * current.Offset) && frame.Rest.Basis.Determinant() != 0)
                parts[index] = PoserPart.FromOffset(frame.Rest.AffineInverse() * pose, current.Hidden);

            if (frame.Node is not Skeleton3D skeleton)
                continue;

            for (int bone = 0, count = skeleton.GetBoneCount(); bone < count; bone++)
            {
                Transform3D local = skeleton.GetBonePose(bone);

                if (!local.IsEqualApprox(skeleton.GetBoneRest(bone)))
                    joints.Add(new PropJoint(index, bone, local));
            }
        }

        return item with { Parts = parts.ToImmutable(), PropJoints = joints.DrainToImmutable() };
    }

    internal void RestoreJoints(ImmutableArray<PropJoint> joints)
    {
        foreach (PropJoint joint in joints)
            if ((uint)joint.Frame < _frames.Count && _frames[joint.Frame].Node is Skeleton3D skeleton && (uint)joint.Bone < skeleton.GetBoneCount())
                skeleton.SetBonePose(joint.Bone, joint.Pose);
    }

    internal Change Apply(ImmutableDictionary<int, PoserPart> parts, ImmutableDictionary<int, PoserPart>? previous = null)
    {
        Change changes = Change.None;

        if (previous is not null)
            foreach ((int index, PoserPart part) in previous)
                if (!parts.ContainsKey(index))
                    changes |= Set(index, part, PoserPart.Identity);

        foreach ((int index, PoserPart part) in parts)
            changes |= Set(index, previous?.GetValueOrDefault(index, PoserPart.Identity) ?? PoserPart.Identity, part);

        return changes;
    }

    private Change Set(int index, PoserPart previous, PoserPart part)
    {
        if ((uint)index >= _frames.Count || previous == part)
            return Change.None;

        Frame frame = _frames[index];
        Change changes = Change.None;

        if (part.Hidden != previous.Hidden)
        {
            changes = Change.Visibility;
            frame.Node.Visible = frame.Visible && !part.Hidden;
        }

        if (part.Position != previous.Position || part.Rotation != previous.Rotation || part.Scale != previous.Scale)
        {
            changes |= Change.Transform;
            frame.Node.Transform = frame.Rest * part.Offset;
        }

        return changes;
    }

    private readonly record struct Frame(Node3D Node, string Name, Transform3D Rest, int Parent, bool Visible);
}