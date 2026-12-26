using AAReborn.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private Guid _menuParent;

    private static Guid RowId(TreeItem row) => Guid.Parse(row.GetMetadata(0).AsString());

    private static TreeItem? AfterBranch(TreeItem row)
    {
        for (TreeItem? ancestor = row; ancestor is not null; ancestor = ancestor.GetParent())
        {
            if (ancestor.GetNext() is { } sibling)
                return sibling;
        }

        return null;
    }

    private static IEnumerable<TreeItem> DescendantRows(TreeItem parent)
    {
        TreeItem? end = AfterBranch(parent);

        for (TreeItem? row = parent.GetFirstChild(); row is not null && row != end; row = row.GetNextInTree())
            yield return row;
    }

    private List<PoserItem> SnapshotChildren(TreeItem row)
    {
        var items = new List<PoserItem>(row == _treeRoot ? _byId.Count : row.GetChildCount());

        foreach (TreeItem child in DescendantRows(row))
            items.Add(_byId[RowId(child)].Item);

        return items;
    }

    private SceneEntry? ParentAt(Vector2 position)
    {
        TreeItem? row = _tree.GetItemAtPosition(position);

        return row is null || row == _treeRoot ? null : _byId[RowId(row)];
    }

    private Variant DragItem(Vector2 position)
    {
        if (_tree.GetButtonIdAtPosition(position) >= 0 || ParentAt(position) is not { } entry)
            return default;

        _heldFinger = -1;

        _tree.SetDragPreview(new Label
        {
            Text = entry.Item.Name
        });

        return entry.Row;
    }

    private bool CanDropItem(Vector2 position, Variant payload) => FindDrop(position, payload) is not null;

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
        TreeItem? target = _tree.GetItemAtPosition(position);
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

        SceneEntry entry = _byId[RowId(row)];
        SceneEntry? parent = parentRow == _treeRoot ? null : _byId[RowId(parentRow)];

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

        return new HierarchyDrop(entry, parent, index);
    }

    private void MoveItem(HierarchyDrop drop)
    {
        EndInteraction();
        PoserItem item = drop.Entry.Item;
        Guid parentId = drop.Parent?.Item.Id ?? Guid.Empty;

        if (item.ParentId != parentId)
        {
            Transform3D local = drop.Entry.Pivot.GlobalTransform;

            if (drop.Parent is not null)
                local = drop.Parent.Pivot.GlobalTransform.AffineInverse() * local;

            if (!local.IsFinite() || local.Basis.Determinant() == 0)
            {
                Notice("Cannot preserve this item's transform under that parent.");

                return;
            }

            item = item.RelativeTo(parentId, local);
        }

        CommitMove(drop, item);
    }

    private void CommitMove(HierarchyDrop drop, PoserItem item, bool snap = false)
    {
        SceneEntry entry = drop.Entry;
        PoserItem previous = entry.Item;
        int index = entry.Row.GetIndex();
        bool sameParentAttachment = previous.ParentId == item.ParentId && item.ParentBone.Length != 0 && previous != item;
        Node3D? grip = !snap && previous.ParentBone.Length == 0 != (item.ParentBone.Length == 0)
            ? entry.Player?.Current?.Binding?.Grip ?? entry.Player?.BlendSource?.Grip
            : null;
        Transform3D before = grip is null ? default : GripPlacement(grip, entry.Pivot);

        if (sameParentAttachment)
            UpdateEntry(entry, item);
        else
            ApplyBranchMove(entry, drop.Parent, item, drop.Index);

        if (grip is not null)
        {
            // Switching between sampled and resting root motion must not move the visible handle.
            Transform3D after = GripPlacement(grip, entry.Pivot);

            if (!before.IsEqualApprox(after) && after.Basis.Determinant() != 0)
            {
                item = item.RelativeTo(item.ParentId, item.LocalTransform * before * after.AffineInverse());
                entry.Item = item;
                ApplyTransform(entry);
                RebuildPropBranch(entry);
                RefreshPerformanceCamera();
            }
        }

        if (sameParentAttachment)
        {
            Record(new SceneEdit(index, previous, item));
            RefreshInspector();

            return;
        }

        Record(new MovedBranchEdit(index, drop.Index, previous, item));
        RefreshFilteredHierarchy();
        Select(entry);
    }

    private void DissolveFromMenu()
    {
        CloseHierarchyMenu();

        if (!_byId.TryGetValue(_menuParent, out SceneEntry? group) || group.Item.Kind != PoserItemKind.Group)
            return;

        var children = new DissolvedChild[group.Row.GetChildCount()];
        Transform3D groupTransform = group.Item.LocalTransform;
        var index = 0;

        for (TreeItem? row = group.Row.GetFirstChild(); row is not null; row = row.GetNext())
        {
            PoserItem child = _byId[RowId(row)].Item;
            Transform3D local = groupTransform * child.LocalTransform;

            if (!local.IsFinite() || local.Basis.Determinant() == 0)
            {
                Notice("Cannot dissolve this group while preserving its children's transforms.");

                return;
            }

            children[index] = new DissolvedChild(child, child.RelativeTo(group.Item.ParentId, local));
            index++;
        }

        var edit = new DissolvedGroupEdit(group.Row.GetIndex(), group.Item, children);
        Record(edit);
        ApplyDissolve(edit, false);
    }

    private void ApplyDissolve(DissolvedGroupEdit edit, bool restoring)
    {
        if (restoring)
        {
            SceneEntry group = Insert(edit.Group, edit.Index);
            TreeItem? previous = null;

            foreach (DissolvedChild child in edit.Children)
            {
                SceneEntry entry = _byId[child.Before.Id];

                if (previous is null)
                {
                    entry.Row.GetParent().RemoveChild(entry.Row);
                    group.Row.AddChild(entry.Row);
                }
                else
                {
                    entry.Row.MoveAfter(previous);
                }

                UpdateEntry(entry, child.Before, refreshHierarchy: false);
                previous = entry.Row;
            }

            RefreshFilteredHierarchy();
            Select(group);
        }
        else
        {
            SceneEntry group = _byId[edit.Group.Id];
            var selectionMoved = false;

            foreach (DissolvedChild child in edit.Children)
            {
                SceneEntry entry = _byId[child.After.Id];
                entry.Row.MoveBefore(group.Row);
                UpdateEntry(entry, child.After, refreshHierarchy: false);
                selectionMoved |= _selected == entry;
            }

            Remove(group);
            RefreshFilteredHierarchy();

            if (selectionMoved && _selected is not null)
                Select(_selected);
        }
    }

    private void ApplyBranchMove(SceneEntry entry, SceneEntry? parent, PoserItem item, int index)
    {
        TreeItem parentRow = parent?.Row ?? _treeRoot;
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
            UpdateEntry(entry, item, refreshHierarchy: false);
    }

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
}