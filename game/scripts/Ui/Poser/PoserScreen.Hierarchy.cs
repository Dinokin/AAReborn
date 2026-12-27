using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Rendering.Poser.Objects;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly LineEdit _search = new()
    {
        PlaceholderText = "Search hierarchy",
        AccessibilityName = "Search hierarchy",
        ClearButtonEnabled = true,
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    private readonly Tree _tree = new()
    {
        Name = "SceneHierarchy",
        HideRoot = true,
        AllowRmbSelect = false
    };

    private string _hierarchyQuery = "";
    private SceneEntry? _selected;
    private bool _selecting;

    private TreeItem _treeRoot = null!;

    private PanelContainer BuildHierarchy()
    {
        var hierarchy = new PanelContainer
        {
            Name = "HierarchyPanel"
        };

        _editorUi.AddChild(hierarchy);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", EditorTheme.PropertiesSeparation);
        hierarchy.AddChild(stack);
        var searchBar = new HBoxContainer();
        stack.AddChild(searchBar);

        var add = new Button
        {
            Text = "+",
            TooltipText = "Add item",
            AccessibilityName = "Add item"
        };

        searchBar.AddChild(add);
        searchBar.AddChild(_search);
        add.Pressed += OpenAddMenu;
        _search.TextChanged += FilterHierarchy;
        _tree.SizeFlagsVertical = SizeFlags.ExpandFill;
        stack.AddChild(_tree);
        _tree.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _tree.AddThemeConstantOverride("draw_guides", 0);
        _tree.AddThemeConstantOverride("v_separation", 2);
        _tree.AddThemeConstantOverride("h_separation", 6);
        _treeRoot = _tree.CreateItem();
        _tree.ButtonClicked += ToggleRowVisibility;
        _tree.ItemSelected += TreeSelection;
        _tree.GuiInput += HierarchyInput;
        _tree.SetDragForwarding(Callable.From<Vector2, Variant>(DragItem), Callable.From<Vector2, Variant, bool>(CanDropItem), Callable.From<Vector2, Variant>(DropItem));

        return hierarchy;

        void OpenAddMenu()
        {
            ShowHierarchyMenu(add.GlobalPosition + new Vector2(0, add.Size.Y), Guid.Empty);
        }
    }

    private void FilterHierarchy(string search)
    {
        _hierarchyQuery = search.Trim();

        for (TreeItem? row = _treeRoot.GetFirstChild(); row is not null; row = row.GetNext())
            FilterBranch(row);

        if (_selected is { Row.Visible: false })
            Select(null);
    }

    private bool FilterBranch(TreeItem row)
    {
        var childMatches = false;

        for (TreeItem? child = row.GetFirstChild(); child is not null; child = child.GetNext())
            childMatches |= FilterBranch(child);

        SceneEntry entry = _scene.Items[RowId(row)];
        bool expand = _hierarchyQuery.Length != 0 && childMatches;

        if (expand && row.Collapsed)
        {
            entry.ExpandedForSearch = true;
            row.Collapsed = false;
        }
        else if (!expand && entry.ExpandedForSearch)
        {
            entry.ExpandedForSearch = false;
            row.Collapsed = true;
        }

        row.Visible = childMatches || entry.Item.Name.Contains(_hierarchyQuery, StringComparison.OrdinalIgnoreCase);

        return row.Visible;
    }

    private void RefreshFilteredHierarchy()
    {
        if (_hierarchyQuery.Length != 0)
            FilterHierarchy(_hierarchyQuery);
    }

    private void AddItem(PoserItem item, Node3D? visual = null)
    {
        if (item.ParentId != Guid.Empty && !_scene.Items.ContainsKey(item.ParentId))
        {
            visual?.Free();
            Notice("The parent was removed before the item could be added.");

            return;
        }

        SceneEntry entry = Insert(item, -1, visual);

        if (entry.Error.Length != 0)
        {
            Remove(entry);

            throw new InvalidDataException(entry.Error);
        }

        Record(new SceneEdit(entry.Index, null, item));

        if (item.Kind == PoserItemKind.Character)
            RefreshCharacterRelativeCamera();

        RefreshFilteredHierarchy();
        Select(entry);
    }

    private SceneEntry Insert(PoserItem item, int index, Node3D? visual = null)
    {
        SceneEntry? parent = item.ParentId == Guid.Empty ? null : _scene.Items[item.ParentId];
        TreeItem row = _tree.CreateItem(parent?.Row ?? _treeRoot, index);
        row.SetMetadata(0, item.Id.ToString());

        row.SetIcon(0, EditorIcons.Get(item.Kind switch
        {
            PoserItemKind.Object => "object",
            PoserItemKind.Character => "Body",
            PoserItemKind.Light => "light",
            PoserItemKind.Camera => "photo",
            PoserItemKind.Group => "load",
            _ => throw new InvalidDataException("Unknown scene item.")
        }));

        row.SetIconMaxWidth(0, 16);
        row.SetTextOverrunBehavior(0, TextServer.OverrunBehavior.TrimEllipsis);
        row.AddButton(0, EditorIcons.Get(item.Hidden ? "eye-off" : "eye"));

        var entry = new SceneEntry(item, _scene.AddPivot(parent, item), row);
        _scene.Track(entry, parent, index);

        if (item.Kind == PoserItemKind.Light && item.LightKind == PoserLightKind.Environment)
            _ambientDirty = true;

        _scene.InstallVisual(entry, visual);
        ApplyTransform(entry);

        if (_scene.PropsActive)
            _scene.SetupProp(entry);

        UpdateRow(entry);

        return entry;
    }

    private static void UpdateRow(SceneEntry entry)
    {
        entry.Row.SetText(0, entry.Item.Name);
        entry.Row.SetTooltipText(0, entry.Error.Length == 0 ? entry.Item.Kind.ToString() : entry.Error);
        UpdateRowVisibility(entry);
    }

    private static void UpdateRowVisibility(SceneEntry entry)
    {
        bool visible = entry.Pivot.IsVisibleInTree();
        string action = entry.Item.Hidden ? "Show" : "Hide";
        var tooltip = $"{action} {entry.Item.Name}";

        if (entry.Pivot.GetParentNode3D() is { } parent && !parent.IsVisibleInTree())
            tooltip += " (parent hidden)";

        entry.Row.SetButton(0, 0, EditorIcons.Get(entry.Item.Hidden ? "eye-off" : "eye"));
        entry.Row.SetButtonTooltipText(0, 0, tooltip);
        entry.Row.SetButtonDescription(0, 0, tooltip);
        entry.Row.SetButtonColor(0, 0, new Color(1, 1, 1, visible ? 0.85f : 0.55f));

        if (entry.Error.Length != 0)
            entry.Row.SetCustomColor(0, Colors.SandyBrown);
        else if (!visible)
            entry.Row.SetCustomColor(0, new Color("aba9a5"));
        else
            entry.Row.ClearCustomColor(0);
    }

    private void ToggleRowVisibility(TreeItem row, long column, long id, long mouseButton)
    {
        if (mouseButton != (long)MouseButton.Left)
            return;

        PoserItem item = _scene.Items[RowId(row)].Item;

        EditItem(item with
        {
            Hidden = !item.Hidden
        });
    }

    private void TreeSelection()
    {
        if (!_selecting && _tree.GetSelected() is { } row && Guid.TryParse(row.GetMetadata(0).AsString(), out Guid id))
            Select(_scene.Items[id]);
    }

    private void Select(SceneEntry? entry)
    {
        FinishDrag();

        if (entry is { Row.Visible: false })
            ClearHierarchySearch();

        _selected = entry;
        _selecting = true;

        if (entry is null)
        {
            _tree.DeselectAll();
        }
        else
        {
            entry.Row.GetParent().UncollapseTree();
            entry.Row.Select(0);
        }

        _selecting = false;
        RefreshInspector();
        PresentGizmo();
    }

    private void ClearHierarchySearch()
    {
        if (_search.Text.Length == 0 && _hierarchyQuery.Length == 0)
            return;

        _search.Clear();

        if (_hierarchyQuery.Length != 0)
            FilterHierarchy("");
    }

    private void Remove(SceneEntry entry)
    {
        _ambientDirty = true;
        _previewPending = true;

        if (entry.Contains(_selected))
            Select(null);

        foreach (SceneEntry child in entry.Descendants())
            _scene.Forget(child);

        entry.Parent.Remove(entry);
        _scene.Forget(entry);

        if (_pins.Count != 0)
            RefreshInspector();

        entry.Row.Free();
        PoserStage<SceneEntry>.ReleasePivot(entry);
    }

    private void RemoveSelected()
    {
        if (_selected is { } entry)
            RemoveBranch(entry);
    }

    private void RemoveBranch(SceneEntry entry)
    {
        var edit = new SceneEdit(entry.Index, entry.Item, null);
        Record(edit);
        RemoveForHistory(edit, entry);
    }

    private static void ApplyTransform(SceneEntry entry)
    {
        entry.Pivot.Transform = entry.Item.LocalTransform;
    }

    private void UpdateEntry(SceneEntry entry, PoserItem item, Node3D? replacement = null, bool refreshHierarchy = true)
    {
        PoserItem previous = entry.Item;
        entry.Item = item;

        bool boneChanged = previous.ParentBone != item.ParentBone;

        if (item.ParentId != previous.ParentId || boneChanged)
            _scene.ReparentPivot(entry, _scene.Items.GetValueOrDefault(item.ParentId));

        bool replace = replacement is not null || previous.Source != item.Source || previous.HostSource != item.HostSource || previous.LightKind != item.LightKind || previous.RequiresWardrobeChange(item);
        PoserObjectParts.Change partChange = _scene.UpdateVisual(entry, previous, replace, replacement);
        bool moved = item.Position != previous.Position || item.Rotation != previous.Rotation || item.Scale != previous.Scale || item.Shear != previous.Shear || item.ParentId != previous.ParentId || boneChanged;

        if (moved)
            ApplyTransform(entry);

        bool visibilityChanged = previous.Hidden != item.Hidden || previous.ParentId != item.ParentId;

        if (visibilityChanged || (item.Kind == PoserItemKind.Light && (previous.LightKind == PoserLightKind.Environment || item.LightKind == PoserLightKind.Environment)))
            _ambientDirty = true;

        if (previous.Hidden != item.Hidden)
            entry.Pivot.Visible = !item.Hidden;

        if (!replace && entry.Player is { } propPlayer && (boneChanged || (partChange & PoserObjectParts.Change.Transform) != 0))
        {
            propPlayer.Release(boneChanged);
            propPlayer.Bind(_playback.Sources, Notice);
            _playback.Resample(propPlayer, _frame >= _lastFrame);
        }

        if (moved || visibilityChanged || previous.AnimatedCollision != item.AnimatedCollision || (replace && item.Kind == PoserItemKind.Object))
            _scene.RebuildPropBranch(entry);
        else if (partChange != PoserObjectParts.Change.None && _scene.PropsActive)
            RefreshPartCollision(entry, partChange);

        if ((partChange != PoserObjectParts.Change.None || boneChanged) && !replace && _scene.PendingPartCollision != entry)
        {
            _motionCamera.Clearance.Frame = double.NaN;
            RefreshPerformanceCamera();
        }
        else if (moved || visibilityChanged || replace || previous.Pose.Face != item.Pose.Face)
        {
            RefreshPerformanceBranch(entry, previous, replace);
        }

        if (visibilityChanged || replace || item.Name != previous.Name)
            UpdateRow(entry);

        if (refreshHierarchy && (previous.ParentId != item.ParentId || previous.Name != item.Name))
            RefreshFilteredHierarchy();

        if (visibilityChanged && !entry.Children.IsEmpty)
            foreach (SceneEntry child in entry.Descendants())
                UpdateRowVisibility(child);

        if (_selected == entry || visibilityChanged)
        {
            UpdatePreview();
            PresentGizmo();
        }
    }

    private void EditItem(PoserItem item)
    {
        SceneEntry entry = _scene.Items[item.Id];

        if (entry.Item == item)
        {
            if (entry.Player is not null && !entry.Pivot.Transform.IsEqualApprox(item.LocalTransform))
            {
                ApplyTransform(entry);
                PresentGizmo();
            }

            return;
        }

        Record(new SceneEdit(entry.Index, entry.Item, item));
        UpdateEntry(entry, item);
    }

    private static Guid RowId(TreeItem row) => Guid.Parse(row.GetMetadata(0).AsString());

    private sealed class SceneEntry(PoserItem item, Node3D pivot, TreeItem row) : PoserInstance(item, pivot)
    {
        internal readonly TreeItem Row = row;
        internal bool ExpandedForSearch;
    }
}