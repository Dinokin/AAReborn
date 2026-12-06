using AAReborn.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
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
            items.Add(_byId[RowId(child)].Item);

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
        if (payload.VariantType != Variant.Type.Object || payload.AsGodotObject() is not TreeItem row || row.GetTree() != _tree || row == _treeRoot)
            return false;

        _tree.DropModeFlags = (int)Tree.DropModeFlagsEnum.OnItem;
        return CanReparent(_byId[RowId(row)], ParentAt(position));
    }

    private void DropItem(Vector2 position, Variant payload)
    {
        if (CanDropItem(position, payload))
            ReparentItem(_byId[RowId((TreeItem)payload.AsGodotObject())], ParentAt(position));
    }

    private static bool CanReparent(SceneEntry entry, SceneEntry? parent)
    {
        return entry.Item.ParentId != (parent?.Item.Id ?? Guid.Empty) && (parent is null || (entry != parent && !entry.Pivot.IsAncestorOf(parent.Pivot)));
    }

    private void ReparentItem(SceneEntry entry, SceneEntry? parent)
    {
        if (!CanReparent(entry, parent))
            return;

        EndInteraction();
        var local = entry.Pivot.GlobalTransform;
        if (parent is not null)
            local = parent.Pivot.GlobalTransform.AffineInverse() * local;
        if (!local.IsFinite() || local.Basis.Determinant() == 0)
        {
            Notice("Cannot preserve this item's transform under that parent.");
            return;
        }
        var item = entry.Item.RelativeTo(parent?.Item.Id ?? Guid.Empty, local);
        Record(new(entry.Row.GetIndex(), entry.Item, item));
        MoveBranch(entry, parent, -1);
        UpdateEntry(entry, item);
        Select(entry);
    }

    private void MoveBranch(SceneEntry entry, SceneEntry? parent, int index)
    {
        var parentRow = parent?.Row ?? _treeRoot;
        _selecting = true;
        entry.Row.GetParent().RemoveChild(entry.Row);
        var sibling = index >= 0 && index < parentRow.GetChildCount() ? parentRow.GetChild(index) : null;
        parentRow.AddChild(entry.Row);
        if (sibling is not null)
            entry.Row.MoveBefore(sibling);
        _selecting = false;
        entry.Pivot.Reparent((Node?)parent?.Pivot ?? _stage, keepGlobalTransform: false);
    }

    private void ParentField(SceneEntry entry)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        row.AddChild(new Label { Text = "Parent" });
        var parent = _byId.GetValueOrDefault(entry.Item.ParentId);
        var picker = new MenuButton
        {
            Text = parent?.Item.Name ?? "None",
            AccessibilityName = "Parent",
            Flat = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        row.AddChild(picker);
        var menu = picker.GetPopup();
        menu.AboutToPopup += Fill;
        menu.IndexPressed += Choose;

        void Fill()
        {
            menu.Clear();
            menu.AddRadioCheckItem("None");
            menu.SetItemChecked(0, entry.Item.ParentId == Guid.Empty);
            for (var candidate = _treeRoot.GetFirstChild(); candidate is not null;)
            {
                if (candidate == entry.Row)
                {
                    candidate = AfterBranch(candidate);
                    continue;
                }
                menu.AddRadioCheckItem(candidate.GetText(0));
                int index = menu.ItemCount - 1;
                menu.SetItemMetadata(index, candidate.GetMetadata(0));
                menu.SetItemChecked(index, candidate == parent?.Row);
                candidate = candidate.GetNextInTree();
            }
        }

        void Choose(long index)
        {
            ReparentItem(entry, index == 0 ? null : _byId[Guid.Parse(menu.GetItemMetadata((int)index).AsString())]);
        }
    }
}
