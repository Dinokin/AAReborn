using System.Collections.Immutable;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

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

    internal void Apply(ImmutableDictionary<int, PoserPart> parts, ImmutableDictionary<int, PoserPart>? previous = null)
    {
        if (previous is not null)
            foreach (int index in previous.Keys)
                if (!parts.ContainsKey(index))
                    Set(index, PoserPart.Identity);

        foreach ((int index, PoserPart part) in parts)
            if (previous is null || !previous.TryGetValue(index, out PoserPart before) || before != part)
                Set(index, part);
    }

    private void Set(int index, PoserPart part)
    {
        if ((uint)index >= _frames.Count)
            return;

        Frame frame = _frames[index];
        frame.Node.Transform = frame.Rest * part.Offset;
        frame.Node.Visible = frame.Visible && !part.Hidden;
    }

    private readonly record struct Frame(Node3D Node, string Name, Transform3D Rest, int Parent, bool Visible);
}