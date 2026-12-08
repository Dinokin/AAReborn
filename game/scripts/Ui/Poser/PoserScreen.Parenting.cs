using AAReborn.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private enum DropSection
    {
        None = -100,
        Before = -1,
        On = 0,
        After = 1,
        FirstChild = 2
    }

    private readonly record struct HierarchyDrop(SceneEntry Entry, SceneEntry? Parent, int Index);
    private sealed record MovedBranchEdit(int PreviousIndex, int NextIndex, PoserItem PreviousItem, PoserItem NextItem) : SceneEdit(PreviousIndex, PreviousItem, NextItem);
    private sealed record DissolvedGroupEdit(int GroupIndex, PoserItem Group, DissolvedChild[] Children) : SceneEdit(GroupIndex, Group, null);
    private readonly record struct DissolvedChild(PoserItem Before, PoserItem After);
    private Guid _menuParent;

    private static Guid RowId(TreeItem row)
    {
        return Guid.Parse(row.GetMetadata(0).AsString());
    }

    private static TreeItem? AfterBranch(TreeItem row)
    {
        for (TreeItem? ancestor = row; ancestor is not null; ancestor = ancestor.GetParent())
            if (ancestor.GetNext() is { } sibling)
                return sibling;

        return null;
    }

    private static IEnumerable<TreeItem> DescendantRows(TreeItem parent)
    {
        var end = AfterBranch(parent);
        for (var row = parent.GetFirstChild(); row is not null && row != end; row = row.GetNextInTree())
            yield return row;
    }

    private List<PoserItem> SnapshotChildren(TreeItem row)
    {
        var items = new List<PoserItem>(row == _treeRoot ? _byId.Count : row.GetChildCount());
        foreach (var child in DescendantRows(row))
            items.Add(SnapshotItem(_byId[RowId(child)]));

        return items;
    }

    private SceneEntry? ParentAt(Vector2 position)
    {
        var row = _tree.GetItemAtPosition(position);

        return row is null || row == _treeRoot ? null : _byId[RowId(row)];
    }

    private Variant DragItem(Vector2 position)
    {
        if (_tree.GetButtonIdAtPosition(position) >= 0 || ParentAt(position) is not { } entry)
            return default;

        _heldFinger = -1;
        _tree.SetDragPreview(new Label { Text = entry.Item.Name });
        return entry.Row;
    }

    private bool CanDropItem(Vector2 position, Variant payload)
    {
        return FindDrop(position, payload) is not null;
    }

    private void DropItem(Vector2 position, Variant payload)
    {
        if (FindDrop(position, payload) is { } drop)
            MoveItem(drop);
    }

    private HierarchyDrop? FindDrop(Vector2 position, Variant payload)
    {
        if (payload.VariantType != Variant.Type.Object || payload.AsGodotObject() is not TreeItem row || row.GetTree() != _tree || row == _treeRoot)
            return null;

        _tree.DropModeFlags = (int)(Tree.DropModeFlagsEnum.OnItem | Tree.DropModeFlagsEnum.Inbetween);
        var target = _tree.GetItemAtPosition(position);
        TreeItem parentRow;
        int index;
        switch ((DropSection)_tree.GetDropSectionAtPosition(position))
        {
            case DropSection.Before:
                parentRow = target!.GetParent();
                index = target.GetIndex();
                break;
            case DropSection.After:
                parentRow = target!.GetParent();
                index = target.GetIndex() + 1;
                break;
            case DropSection.On:
                parentRow = target!;
                index = target!.GetChildCount();
                break;
            case DropSection.FirstChild:
                parentRow = target!;
                index = 0;
                break;
            case DropSection.None when target is null:
                parentRow = _treeRoot;
                index = _treeRoot.GetChildCount();
                break;
            default:
                return null;
        }

        var entry = _byId[RowId(row)];
        var parent = parentRow == _treeRoot ? null : _byId[RowId(parentRow)];
        if (parent is not null && (parent == entry || entry.Pivot.IsAncestorOf(parent.Pivot)))
            return null;
        if (row.GetParent() == parentRow)
        {
            int current = row.GetIndex();
            if (current < index)
                index--;
            if (current == index)
                return null;
        }

        return new(entry, parent, index);
    }

    private void MoveItem(HierarchyDrop drop)
    {
        EndInteraction();
        var item = drop.Entry.Item;
        var parentId = drop.Parent?.Item.Id ?? Guid.Empty;
        if (item.ParentId != parentId)
        {
            var local = AuthoredWorldTransform(drop.Entry);
            if (drop.Parent is not null)
                local = AuthoredWorldTransform(drop.Parent).AffineInverse() * local;
            if (!local.IsFinite() || local.Basis.Determinant() == 0)
            {
                Notice("Cannot preserve this item's transform under that parent.");
                return;
            }
            item = item.RelativeTo(parentId, local);
        }
        Record(new MovedBranchEdit(drop.Entry.Row.GetIndex(), drop.Index, drop.Entry.Item, item));
        ApplyBranchMove(drop.Entry, drop.Parent, item, drop.Index);
        RefreshFilteredHierarchy();
        Select(drop.Entry);
    }

    private void DissolveFromMenu()
    {
        CloseHierarchyMenu();
        if (!_byId.TryGetValue(_menuParent, out var group) || group.Item.Kind != PoserItemKind.Group)
            return;

        var children = new DissolvedChild[group.Row.GetChildCount()];
        var groupTransform = group.Item.LocalTransform;
        int index = 0;
        for (var row = group.Row.GetFirstChild(); row is not null; row = row.GetNext())
        {
            var child = _byId[RowId(row)].Item;
            var local = groupTransform * child.LocalTransform;
            if (!local.IsFinite() || local.Basis.Determinant() == 0)
            {
                Notice("Cannot dissolve this group while preserving its children's transforms.");
                return;
            }
            children[index] = new(child, child.RelativeTo(group.Item.ParentId, local));
            index++;
        }
        var edit = new DissolvedGroupEdit(group.Row.GetIndex(), group.Item, children);
        Record(edit);
        ApplyDissolve(edit, restoring: false);
    }

    private void ApplyDissolve(DissolvedGroupEdit edit, bool restoring)
    {
        if (restoring)
        {
            var group = Insert(edit.Group, edit.Index);
            TreeItem? previous = null;
            foreach (var child in edit.Children)
            {
                var entry = _byId[child.Before.Id];
                if (previous is null)
                {
                    entry.Row.GetParent().RemoveChild(entry.Row);
                    group.Row.AddChild(entry.Row);
                }
                else
                {
                    entry.Row.MoveAfter(previous);
                }
                ReparentBranch(entry, group, child.Before);
                previous = entry.Row;
            }
            RefreshFilteredHierarchy();
            Select(group);
        }
        else
        {
            var group = _byId[edit.Group.Id];
            var parent = _byId.GetValueOrDefault(edit.Group.ParentId);
            bool selectionMoved = false;
            foreach (var child in edit.Children)
            {
                var entry = _byId[child.After.Id];
                entry.Row.MoveBefore(group.Row);
                ReparentBranch(entry, parent, child.After);
                selectionMoved |= _selected == entry;
            }
            Remove(group);
            RefreshFilteredHierarchy();
            if (selectionMoved && _selected is not null)
                Select(_selected, _inspectorPanel);
        }
    }

    private Transform3D AuthoredWorldTransform(SceneEntry entry)
    {
        if (_movingProps.Count == 0)
            return entry.Pivot.GlobalTransform;

        var transform = entry.Item.LocalTransform;
        while (_byId.TryGetValue(entry.Item.ParentId, out var parent))
        {
            transform = parent.Item.LocalTransform * transform;
            entry = parent;
        }

        return transform;
    }

    private void ApplyBranchMove(SceneEntry entry, SceneEntry? parent, PoserItem item, int index)
    {
        var parentRow = parent?.Row ?? _treeRoot;
        bool reparent = entry.Row.GetParent() != parentRow;
        int siblings = parentRow.GetChildCount();
        _selecting = true;
        if (siblings == 0)
        {
            entry.Row.GetParent().RemoveChild(entry.Row);
            parentRow.AddChild(entry.Row);
        }
        else if (index == siblings)
        {
            entry.Row.MoveAfter(parentRow.GetChild(siblings - 1));
        }
        else if (!reparent && index > entry.Row.GetIndex())
        {
            entry.Row.MoveAfter(parentRow.GetChild(index));
        }
        else
        {
            entry.Row.MoveBefore(parentRow.GetChild(index));
        }
        _selecting = false;
        if (reparent)
            ReparentBranch(entry, parent, item);
    }

    private void ReparentBranch(SceneEntry entry, SceneEntry? parent, PoserItem item)
    {
        entry.Pivot.Reparent((Node?)parent?.Pivot ?? _stage, keepGlobalTransform: false);
        UpdateEntry(entry, item, refreshHierarchy: false);
    }
}
