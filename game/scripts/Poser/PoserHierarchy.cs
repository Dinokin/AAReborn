using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Poser;

internal class PoserHierarchy
{
    private List<PoserBranch>? _children;
    internal ReadOnlySpan<PoserBranch> Children => CollectionsMarshal.AsSpan(_children);

    internal void Insert(PoserBranch branch, int index)
    {
        _children ??= [];

        if (index < 0)
            index = _children.Count;

        branch.Parent = this;
        _children.Insert(index, branch);
        Reindex(index);
    }

    internal void Remove(PoserBranch branch)
    {
        _children!.RemoveAt(branch.Index);
        Reindex(branch.Index);
        branch.Parent = null!;
    }

    internal ReadOnlySpan<PoserBranch> MoveRange(int start, int count, PoserHierarchy destination, int insertion)
    {
        if (count == 0)
            return [];

        ReadOnlySpan<PoserBranch> moving = Children.Slice(start, count);
        destination._children ??= new List<PoserBranch>(count);
        destination._children.InsertRange(insertion, moving);

        foreach (PoserBranch branch in moving)
            branch.Parent = destination;

        _children!.RemoveRange(start, count);
        Reindex(start);
        destination.Reindex(insertion);

        return destination.Children.Slice(insertion, count);
    }

    private void Reindex(int start)
    {
        for (int index = start; index < _children!.Count; index++)
            _children[index].Index = index;
    }

    internal IEnumerable<PoserBranch> Descendants()
    {
        PoserHierarchy branch = this;
        var index = 0;

        while (true)
        {
            if (branch._children is { } children && index < children.Count)
            {
                PoserBranch child = children[index];

                yield return child;

                branch = child;
                index = 0;
            }
            else if (branch is PoserBranch parent && branch != this)
            {
                branch = parent.Parent;
                index = parent.Index + 1;
            }
            else
            {
                yield break;
            }
        }
    }

    internal List<PoserItem> Snapshot(int capacity)
    {
        var items = new List<PoserItem>(capacity);

        foreach (PoserBranch child in Descendants())
            items.Add(child.Item);

        return items;
    }
}

internal readonly record struct DissolvedChild(PoserItem Before, PoserItem After);

internal class PoserBranch(PoserItem item) : PoserHierarchy
{
    internal PoserItem Item = item;
    internal PoserHierarchy Parent { get; set; } = null!;
    internal int Index { get; set; }

    internal void Move(PoserHierarchy parent, int index)
    {
        Parent.Remove(this);
        parent.Insert(this, index);
    }

    internal List<PoserItem>? CopyChildren(Guid copyId)
    {
        if (Children.IsEmpty)
            return null;

        List<PoserItem> children = Snapshot(Children.Length);

        var ids = new Dictionary<Guid, Guid>(children.Count + 1)
        {
            [Item.Id] = copyId
        };

        for (var index = 0; index < children.Count; index++)
        {
            PoserItem child = children[index];
            var id = Guid.NewGuid();
            ids.Add(child.Id, id);

            children[index] = child with
            {
                Id = id,
                ParentId = ids[child.ParentId]
            };
        }

        return children;
    }

    internal bool Contains(PoserBranch? branch)
    {
        while (branch is not null)
        {
            if (branch == this)
                return true;

            branch = branch.Parent as PoserBranch;
        }

        return false;
    }

    internal PoserPerformance WithoutBranch<T>(PoserPerformance performance, Dictionary<Guid, T> entries) where T : PoserBranch
    {
        ImmutableDictionary<Guid, PoserPerformerTracks> retained = performance.Performers;

        foreach (Guid actor in performance.Performers.Keys)
        {
            if (Contains(entries[actor]))
                retained = retained.Remove(actor);
        }

        return retained == performance.Performers
            ? performance
            : performance with
            {
                Performers = retained
            };
    }

    internal DissolvedChild[]? Dissolve()
    {
        var children = new DissolvedChild[Children.Length];
        Transform3D groupTransform = Item.LocalTransform;
        var index = 0;

        foreach (PoserBranch branch in Children)
        {
            PoserItem child = branch.Item;
            Transform3D local = groupTransform * child.LocalTransform;

            if (!local.IsFinite() || local.Basis.Determinant() == 0)
                return null;

            children[index] = new DissolvedChild(child, child.RelativeTo(Item.ParentId, local));
            index++;
        }

        return children;
    }
}