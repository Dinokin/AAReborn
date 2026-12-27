using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private SceneEntry? ParentAt(Vector2 position)
    {
        TreeItem? row = _tree.GetItemAtPosition(position);

        return row is null || row == _treeRoot ? null : _scene.Items[RowId(row)];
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
                index = _scene.Hierarchy.Children.Length;

                break;
            default:
                return null;
        }

        SceneEntry entry = _scene.Items[RowId(row)];
        SceneEntry? parent = parentRow == _treeRoot ? null : _scene.Items[RowId(parentRow)];

        if (entry.Contains(parent))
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
        int index = entry.Index;
        bool sameParentAttachment = previous.ParentId == item.ParentId && item.ParentBone.Length != 0 && previous != item;
        Node3D? grip = !snap && previous.ParentBone.Length == 0 != (item.ParentBone.Length == 0) ? entry.Grip : null;
        Transform3D before = grip is null ? default : PoserInstance.GripPlacement(grip, entry.Pivot);

        if (sameParentAttachment)
            UpdateEntry(entry, item);
        else
            ApplyBranchMove(entry, drop.Parent, item, drop.Index);

        if (grip is not null)
        {
            // Switching between sampled and resting root motion must not move the visible handle.
            Transform3D after = PoserInstance.GripPlacement(grip, entry.Pivot);

            if (!before.IsEqualApprox(after) && after.Basis.Determinant() != 0)
            {
                item = item.RelativeTo(item.ParentId, item.LocalTransform * before * after.AffineInverse());
                entry.Item = item;
                ApplyTransform(entry);
                _scene.RebuildPropBranch(entry);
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

        if (!_scene.Items.TryGetValue(_menuParent, out SceneEntry? group) || group.Item.Kind != PoserItemKind.Group)
            return;

        if (group.Dissolve() is not { } children)
        {
            Notice("Cannot dissolve this group while preserving its children's transforms.");

            return;
        }

        var edit = new DissolvedGroupEdit(group.Index, group.Item, children);
        Record(edit);
        ApplyDissolve(edit, false);
    }

    private void ApplyDissolve(DissolvedGroupEdit edit, bool restoring)
    {
        if (restoring)
        {
            SceneEntry group = Insert(edit.Group, edit.Index);
            ReadOnlySpan<PoserBranch> children = group.Parent.MoveRange(group.Index + 1, edit.Children.Length, group, 0);

            for (var index = 0; index < children.Length; index++)
            {
                var entry = (SceneEntry)children[index];
                MoveRow(entry, group.Row, index == 0);
                UpdateEntry(entry, edit.Children[index].Before, refreshHierarchy: false);
            }

            RefreshFilteredHierarchy();
            Select(group);
        }
        else
        {
            SceneEntry group = _scene.Items[edit.Group.Id];
            ReadOnlySpan<PoserBranch> children = group.MoveRange(0, edit.Children.Length, group.Parent, group.Index);
            var selectionMoved = false;

            for (var index = 0; index < children.Length; index++)
            {
                var entry = (SceneEntry)children[index];
                _selecting = true;
                entry.Row.MoveBefore(group.Row);
                _selecting = false;
                UpdateEntry(entry, edit.Children[index].After, refreshHierarchy: false);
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
        PoserHierarchy destination = parent ?? _scene.Hierarchy;
        bool reparent = entry.Parent != destination;
        entry.Move(destination, index);
        MoveRow(entry, parent?.Row ?? _treeRoot, destination.Children.Length == 1);

        if (reparent)
            UpdateEntry(entry, item, refreshHierarchy: false);
    }

    private void MoveRow(SceneEntry entry, TreeItem parentRow, bool parentRowEmpty)
    {
        _selecting = true;

        if (parentRowEmpty)
        {
            entry.Row.GetParent().RemoveChild(entry.Row);
            parentRow.AddChild(entry.Row);
        }
        else if (entry.Index == 0)
        {
            entry.Row.MoveBefore(((SceneEntry)entry.Parent.Children[1]).Row);
        }
        else
        {
            entry.Row.MoveAfter(((SceneEntry)entry.Parent.Children[entry.Index - 1]).Row);
        }

        _selecting = false;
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
}