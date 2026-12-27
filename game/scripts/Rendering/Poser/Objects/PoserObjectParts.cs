using System.Collections.Immutable;
using AAReborn.Formats.AA2U;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser.Objects;

internal sealed class PoserObjectParts
{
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
            Node3D node = parent.GetChild<Node3D>(index);
            int frame = _frames.Count;
            _frames.Add(new Frame(node, PoserGlbObject.SpatialName(node), node.Transform, parentIndex, node.Visible));
            AddChildren(node, frame);
        }
    }

    internal string Name(int index) => _frames[index].Name;

    internal Transform3D Rest(int index) => _frames[index].Rest;

    internal int Parent(int index) => _frames[index].Parent;

    internal Node3D Node(int index) => _frames[index].Node;

    internal PoserItem? ApplyPropFrames(PoserItem item, AauPhotoPose.Prop prop)
    {
        var overrides = item.Parts.ToBuilder();
        var matched = false;

        for (var index = 0; index < Count; index++)
        {
            if (!prop.Joints.TryGetValue(Name(index), out Transform3D transform))
                continue;

            var part = PoserPart.FromOffset(transform, item.Parts.GetValueOrDefault(index).Hidden);
            matched = true;

            if (part == PoserPart.Identity)
                overrides.Remove(index);
            else
                overrides[index] = part;
        }

        return matched
            ? item with
            {
                Parts = overrides.ToImmutable()
            }
            : null;
    }

    internal PoserItem Capture(PoserItem item)
    {
        var parts = item.Parts.ToBuilder();
        ImmutableArray<PropJoint>.Builder? joints = null;

        for (var index = 0; index < _frames.Count; index++)
        {
            Frame frame = _frames[index];
            Transform3D pose = frame.Node.Transform;
            PoserPart current = item.Parts.GetValueOrDefault(index, PoserPart.Identity);

            if (!pose.IsEqualApprox(frame.Rest * current.Offset) && frame.Rest.Basis.Determinant() != 0)
                parts[index] = PoserPart.FromOffset(frame.Rest.AffineInverse() * pose, current.Hidden);

            if (frame.Node is Skeleton3D skeleton)
                CaptureJoints(skeleton, index);
        }

        return item with
        {
            Parts = parts.ToImmutable(),
            PropJoints = joints?.DrainToImmutable() ?? []
        };

        unsafe void CaptureJoints(Skeleton3D skeleton, int frame)
        {
            const int batchSize = 64;
            PropJoint* batch = stackalloc PropJoint[batchSize];
            ulong spatial = skeleton.GetInstanceId();

            for (int first = 0, count = skeleton.GetBoneCount(); first < count; first += batchSize)
            {
                int written = NativeSequence.Runtime->CaptureJoints(new NativeSequence.ObjectJoint(spatial, first), frame, batch, batchSize);

                if (written == 0)
                    continue;

                joints ??= ImmutableArray.CreateBuilder<PropJoint>(written);
                joints.AddRange();
            }
        }
    }

    internal unsafe void RestoreJoints(ImmutableArray<PropJoint> joints)
    {
        fixed (PropJoint* poses = joints.AsSpan())
        {
            for (int first = 0, end; first < joints.Length; first = end)
            {
                int frame = poses[first].Frame;
                end = first + 1;

                while (end < joints.Length && poses[end].Frame == frame)
                    end++;

                if ((uint)frame < _frames.Count && _frames[frame].Node is Skeleton3D skeleton)
                    NativeSequence.Runtime->RestoreJoints(skeleton.GetInstanceId(), poses + first, end - first);
            }
        }
    }

    internal Change Apply(ImmutableDictionary<int, PoserPart> parts, ImmutableDictionary<int, PoserPart>? previous = null)
    {
        Change changes = Change.None;

        if (previous is not null)
            foreach ((int index, PoserPart part) in previous)
            {
                if (!parts.ContainsKey(index))
                    changes |= Set(index, part, PoserPart.Identity);
            }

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

    [Flags]
    internal enum Change
    {
        None = 0,
        Visibility = 1,
        Transform = 2
    }

    private readonly record struct Frame(Node3D Node, string Name, Transform3D Rest, int Parent, bool Visible);
}