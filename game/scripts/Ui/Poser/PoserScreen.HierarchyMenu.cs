using AAReborn.Poser;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int HierarchyMenuWidth = 129;
    private readonly VBoxContainer _addActions = new();
    private readonly VBoxContainer _itemActions = new();

    private readonly PanelContainer _menu = new()
    {
        Name = "HierarchyMenu",
        CustomMinimumSize = new Vector2(HierarchyMenuWidth, 0),
        MouseFilter = MouseFilterEnum.Stop
    };

    private readonly Control _menuLayer = new()
    {
        Visible = false,
        MouseFilter = MouseFilterEnum.Stop,
        FocusMode = FocusModeEnum.All,
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
    };

    private readonly StyleBoxEmpty _menuNormal = new();
    private Button _dissolveGroupAction = null!;
    private Control? _menuFocusOwner;
    private StyleBox _menuHover = null!;
    private Guid _menuParent;
    private FocusBehaviorRecursiveEnum _previousMenuFocus;

    private static string AddCaption(PoserItemKind kind)
    {
        return kind switch
        {
            PoserItemKind.Object => "Add object…",
            PoserItemKind.Character => "Add character…",
            PoserItemKind.Light => "Add light",
            PoserItemKind.Camera => "Add camera",
            PoserItemKind.Group => "Add group",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private void HierarchyInput(InputEvent input)
    {
        TrackHierarchyTouch(input);

        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } click)
            return;

        OpenHierarchyMenu(click.Position);
        _tree.AcceptEvent();
    }

    private void BuildHierarchyMenu()
    {
        AddChild(_menuLayer);
        _menuLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _menuLayer.AddChild(_menu);
        _menu.AddThemeStyleboxOverride("panel", GetThemeStylebox("panel", "PopupMenu"));
        _menuLayer.GuiInput += DismissOutside;

        foreach (VBoxContainer actions in new[]
        {
            _addActions,
            _itemActions
        })
        {
            actions.AddThemeConstantOverride("separation", 0);
            _menu.AddChild(actions);
        }

        _menuHover = (StyleBox)GetThemeStylebox("hover", "PopupMenu").Duplicate();
        float verticalPadding = GetThemeConstant("v_separation", "PopupMenu") * 0.5f;

        foreach (StyleBox style in new[]
        {
            _menuNormal,
            _menuHover
        })
        {
            style.ContentMarginLeft = EditorTheme.PanelHorizontalMargin;
            style.ContentMarginRight = EditorTheme.PanelHorizontalMargin;
            style.ContentMarginTop = verticalPadding;
            style.ContentMarginBottom = verticalPadding;
        }

        AddItemAction(_addActions, PoserItemKind.Group);
        AddItemAction(_addActions, PoserItemKind.Object);
        AddItemAction(_addActions, PoserItemKind.Character);
        AddItemAction(_addActions, PoserItemKind.Light);
        AddItemAction(_addActions, PoserItemKind.Camera);
        AddItemAction(_itemActions, PoserItemKind.Group);
        MenuAction(_itemActions, "Duplicate", DuplicateFromMenu);
        _dissolveGroupAction = MenuAction(_itemActions, "Dissolve Group", DissolveFromMenu);
        MenuAction(_itemActions, "Remove", RemoveFromMenu);

        void AddItemAction(VBoxContainer menu, PoserItemKind kind)
        {
            MenuAction(menu, AddCaption(kind), () => AddFromMenu(kind));
        }

        void DismissOutside(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
            {
                _menuLayer.AcceptEvent();
                CloseHierarchyMenu();
            }
        }
    }

    private Button MenuAction(VBoxContainer choices, string caption, Action action)
    {
        var button = new Button
        {
            Text = caption,
            Alignment = HorizontalAlignment.Left
        };

        button.AddThemeStyleboxOverride("normal", _menuNormal);
        button.AddThemeStyleboxOverride("hover", _menuHover);
        button.AddThemeStyleboxOverride("pressed", _menuHover);
        choices.AddChild(button);
        button.Pressed += action;

        return button;
    }

    private void OpenHierarchyMenu(Vector2 treePosition)
    {
        TreeItem? row = _tree.GetItemAtPosition(treePosition);
        Guid target = row is not null && HitsHierarchyItem(row, treePosition) ? RowId(row) : Guid.Empty;
        ShowHierarchyMenu(_tree.GetGlobalTransform() * treePosition, target);
    }

    private bool HitsHierarchyItem(TreeItem row, Vector2 position)
    {
        Rect2 cell = _tree.GetItemAreaRect(row, 0);
        Rect2 button = _tree.GetItemAreaRect(row, 0, 0);
        var depth = 1;

        for (TreeItem parent = row.GetParent(); parent != _treeRoot; parent = parent.GetParent())
            depth++;

        float indent = depth * _tree.GetThemeConstant("item_margin") + _tree.GetThemeConstant("inner_item_margin_left");
        Font font = _tree.GetThemeFont("font");
        Vector2 label = font.GetStringSize(row.GetText(0), fontSize: _tree.GetThemeFontSize("font_size"));
        int iconWidth = row.GetIconMaxWidth(0);
        float contentWidth = iconWidth + _tree.GetThemeConstant("icon_h_separation") + label.X;
        bool rtl = _tree.IsLayoutRtl();
        float x = rtl ? cell.End.X - position.X : position.X - cell.Position.X;
        float available = rtl ? cell.End.X - button.End.X : button.Position.X - cell.Position.X;
        float height = Mathf.Max(iconWidth, label.Y);

        return x >= indent && x < Mathf.Min(indent + contentWidth, available - _tree.GetThemeConstant("button_margin")) && Mathf.Abs(position.Y - cell.GetCenter().Y) <= height / 2;
    }

    private void ShowHierarchyMenu(Vector2 globalPosition, Guid target)
    {
        _menuParent = target;
        bool group = _scene.Items.TryGetValue(target, out SceneEntry? entry) && entry.Item.Kind == PoserItemKind.Group;
        _dissolveGroupAction.Visible = group;
        OpenMenu(target == Guid.Empty ? _addActions : _itemActions, globalPosition, _tree);
    }

    private void OpenMenu(VBoxContainer choices, Vector2 globalPosition, Control focusOwner)
    {
        EndInteraction();
        _menuFocusOwner = focusOwner is Button && !focusOwner.HasFocus(true) ? null : focusOwner;
        _previousMenuFocus = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _menuLayer.Show();
        DisplayMenu(choices, _menuLayer.GetGlobalTransform().AffineInverse() * globalPosition);
    }

    private void DisplayMenu(VBoxContainer choices, Vector2 position)
    {
        _addActions.Visible = choices == _addActions;
        _itemActions.Visible = choices == _itemActions;
        Button first = choices.GetChild<Button>(0);
        Button last = choices.GetChild<Button>(-1);
        first.FocusPrevious = first.FocusNeighborTop = first.GetPathTo(last);
        last.FocusNext = last.FocusNeighborBottom = last.GetPathTo(first);
        _menuLayer.FocusNeighborBottom = _menuLayer.GetPathTo(first);
        _menuLayer.FocusNeighborTop = _menuLayer.GetPathTo(last);
        _menu.ResetSize();
        _menu.Position = position.Clamp(Vector2.Zero, (Size - _menu.Size).Max(Vector2.Zero));
        _menuLayer.GrabFocus(true);
    }

    private void CloseHierarchyMenu()
    {
        if (!_menuLayer.Visible)
            return;

        _menuLayer.Hide();
        FocusBehaviorRecursive = _previousMenuFocus;
        _menuFocusOwner?.GrabFocus(true);
    }

    private void AddFromMenu(PoserItemKind kind)
    {
        Guid parent = _menuParent;
        _menuParent = Guid.Empty;
        CloseHierarchyMenu();

        switch (kind)
        {
            case PoserItemKind.Group:
                AddItem(new PoserItem
                {
                    Kind = kind,
                    Name = "Group",
                    ParentId = parent
                });

                break;
            case PoserItemKind.Object:
                ChooseObject(parent);

                break;
            case PoserItemKind.Character:
                OpenCharacterBrowser(parent);

                break;
            case PoserItemKind.Light:
                AddLight(parent);

                break;
            case PoserItemKind.Camera:
                AddCamera(parent);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private void RemoveFromMenu()
    {
        CloseHierarchyMenu();

        if (_scene.Items.TryGetValue(_menuParent, out SceneEntry? entry))
            RemoveBranch(entry);
    }

    private void DuplicateFromMenu()
    {
        CloseHierarchyMenu();

        if (!_scene.Items.TryGetValue(_menuParent, out SceneEntry? source))
            return;

        PoserItem copy = source.Item with
        {
            Id = Guid.NewGuid(),
            Name = source.Item.Name + " copy"
        };

        var edit = new SceneEdit(source.Index + 1, null, copy)
        {
            Descendants = source.CopyChildren(copy.Id)
        };

        Record(edit);
        RestoreEdit(edit, copy);
    }
}