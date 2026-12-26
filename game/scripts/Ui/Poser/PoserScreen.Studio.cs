using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly Dictionary<ToolPanel, Button> _pinButtons = [];
    private readonly Dictionary<ToolPanel, Guid> _pins = [];
    private readonly Label _selectionLabel = new();
    private readonly Dictionary<ToolPanel, VBoxContainer> _tools = [];

    private readonly VBoxContainer _viewportRail = new()
    {
        Position = new Vector2(8, 8)
    };

    private VBoxContainer? _buildingPanel;
    private bool _fitPopup;
    private bool _transformFolded;
    private Viewport.DefaultCanvasItemTextureFilter? _windowFilter;
    private SceneEntry? Inspected => Target(ToolPanel.Inspector);

    private bool ShowFocusTools => CameraTrack is not null && _tools.TryGetValue(ToolPanel.Animation, out VBoxContainer? panel) && panel.IsVisibleInTree();

    private SceneEntry? Target(ToolPanel tool) => _pins.TryGetValue(tool, out Guid id) ? _byId.GetValueOrDefault(id) : _selected;

    private void QueuePopupFit()
    {
        _fitPopup = true;
    }

    private void RestoreWindowFilter(Window window)
    {
        if (_windowFilter is not { } filter)
            return;

        window.CanvasItemDefaultTextureFilter = filter;
        _windowFilter = null;
    }

    private void FitPopup()
    {
        _fitPopup = false;
        Window window = GetWindow();

        if (Window.GetFocusedWindow() is not PopupMenu menu || !menu.IsEmbedded() || !IsAncestorOf(menu) || menu.GetParent().GetWindow() != window)
        {
            RestoreWindowFilter(window);

            return;
        }

        // Godot rounds the embedded texture up before stretching it back over fractional screen bounds.
        // Match the covered pixel centers so the compositor samples every texel exactly once.
        Vector2 scale = window.GetFinalTransform().Scale;
        Vector2I origin = menu.Position;
        Vector2I pixels = PixelEdge(origin + menu.Size) - PixelEdge(origin);
        RenderingServer.ViewportSetSize(menu.GetViewportRid(), pixels.X, pixels.Y);
        _windowFilter ??= window.CanvasItemDefaultTextureFilter;
        window.CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest;

        Vector2I PixelEdge(Vector2I point)
        {
            const float subpixel = 1f / 256;
            Vector2 edge = (point * scale).Snapped(Vector2.One * subpixel);

            return (Vector2I)(edge - Vector2.One * .5f).Ceil();
        }
    }

    private void StyleStudio()
    {
        const int gap = 4;
        const int inset = 6;
        const int stepperWidth = 12;
        const int stepperIcon = 10;

        Theme.DefaultFontSize = 14;
        Theme.SetFontSize("font_size", "PopupMenu", Theme.DefaultFontSize);
        Theme.SetConstant("separation", "VBoxContainer", gap);
        Theme.SetConstant("separation", "HBoxContainer", gap);
        Theme.SetConstant("scrollbar_h_separation", "ScrollContainer", gap);
        Theme.SetConstant("buttons_width", "SpinBox", stepperWidth);
        Theme.SetConstant("icon_max_width", "SpinBox", stepperIcon);

        foreach (string state in new[]
        {
            "normal", "focus"
        })
        {
            StyleBox input = Theme.GetStylebox(state, "LineEdit");
            input.ContentMarginLeft = gap;
            input.ContentMarginRight = gap;
        }

        Theme.SetColor("font_selected_color", "TabContainer", CreatorScreen.Accent);
        Theme.SetColor("font_unselected_color", "TabContainer", CreatorScreen.Muted);
        Theme.SetColor("font_hovered_color", "TabContainer", CreatorScreen.Ink);
        Color surface = ((StyleBoxFlat)Theme.GetStylebox("panel", "Panel")).BgColor;
        StyleBoxFlat panel = Surface(surface, gap, 3);
        Theme.SetStylebox("panel", "PanelContainer", panel);
        Theme.SetStylebox("panel", "Panel", panel);
        Theme.SetStylebox("panel", "TabContainer", Surface(surface, inset, gap));
        StyleBoxFlat tab = Surface(surface, CreatorScreen.PanelHorizontalMargin, gap);
        Theme.SetStylebox("tab_selected", "TabContainer", tab);
        Theme.SetStylebox("tab_hovered", "TabContainer", tab);
        Theme.SetStylebox("tab_unselected", "TabContainer", Surface(CreatorScreen.InputFill, CreatorScreen.PanelHorizontalMargin, gap));

        static StyleBoxFlat Surface(Color color, int horizontal, int vertical) => new()
        {
            BgColor = color,
            ContentMarginLeft = horizontal,
            ContentMarginRight = horizontal,
            ContentMarginTop = vertical,
            ContentMarginBottom = vertical
        };
    }

    private static Button Command(Container parent, string title, Action run)
    {
        var button = new Button
        {
            Text = title,
            AccessibilityName = title,
            TooltipText = title
        };

        parent.AddChild(button);
        button.Pressed += run.Invoke;

        return button;
    }

    private static PopupMenu StudioMenu(HBoxContainer row, string title, string? caption = null)
    {
        var button = new MenuButton
        {
            Text = caption ?? title,
            AccessibilityName = title,
            Flat = true,
            SwitchOnHover = true
        };

        // Show shortcut hints, but let _Input respect text focus and modal dialogs.
        button.SetDisableShortcuts(true);
        row.AddChild(button);

        return button.GetPopup();
    }

    private void BuildPanelMenu(HBoxContainer row, string title, ReadOnlySpan<ToolPanel> tools)
    {
        PopupMenu menu = StudioMenu(row, title);

        foreach (ToolPanel tool in tools)
            menu.AddCheckItem(tool.ToString(), (int)tool);

        menu.AboutToPopup += UpdateChecks;
        menu.IdPressed += id => TogglePanel((ToolPanel)id);

        void UpdateChecks()
        {
            for (var index = 0; index < menu.ItemCount; index++)
                menu.SetItemChecked(index, IsOpen((ToolPanel)menu.GetItemId(index)));
        }
    }

    private void BuildStudioBar(HBoxContainer row)
    {
        PopupMenu file = StudioMenu(row, "File");
        file.AddItem("New stage");
        file.AddItem("Open stage…");
        file.AddItem("Save stage");
        file.AddItem("Apply AA2U scene…");
        file.AddItem("Picture album…");
        file.AddItem("Return to title");
        Action[] commands = [NewScene, ChooseScene, SaveScene, ChooseAauScene, OpenAlbum, ReturnToTitle];
        file.IndexPressed += index => commands[index]();

        _editMenu = StudioMenu(row, "Edit");
        _editMenu.AddItem("Undo", (int)EditAction.Undo, (Key)KeyModifierMask.MaskCtrl | Key.Z);
        _editMenu.AddItem("Redo", (int)EditAction.Redo, (Key)KeyModifierMask.MaskCtrl | Key.Y);
        Action[] edits = [Undo, Redo];
        _editMenu.IdPressed += id => edits[id]();

        PopupMenu view = StudioMenu(row, "View");
        view.AddItem("Hide UI");
        view.IndexPressed += _ => HideEditorUi();
        BuildPanelMenu(row, "Panels", Enum.GetValues<ToolPanel>());
        Command(row, "Animation", ToggleAnimation).Flat = true;

        row.AddChild(new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        });

        PopupMenu menu = StudioMenu(row, "Layout", "Layout ▾");
        menu.AboutToPopup += ListLayouts;
        menu.IndexPressed += SelectLayout;
        Command(row, "Capture", Capture).Flat = true;

        void Capture()
        {
            if (Inspected?.Item.Kind == PoserItemKind.Camera)
                TakePhoto();
            else
                Notice("Select a camera to capture. Use + in Scene to add one.");
        }

        void ListLayouts()
        {
            menu.Clear();
            menu.AddItem("Reset layout");
            menu.AddItem("Save layout as…");

            foreach (string name in _layouts.GetSections())
            {
                if (name != LastLayout && name != LibrarySection)
                    menu.AddItem(name);
            }
        }

        void SelectLayout(long index)
        {
            if (index != 1)
            {
                LoadLayout(index == 0 ? "" : menu.GetItemText((int)index));

                return;
            }

            var dialog = new ConfirmationDialog
            {
                Title = "Save or update layout",
                OkButtonText = "Save"
            };

            AddChild(dialog);

            var field = new LineEdit
            {
                PlaceholderText = "Layout name",
                AccessibilityName = "Layout name"
            };

            dialog.AddChild(field);
            dialog.Confirmed += Save;
            dialog.Canceled += dialog.QueueFree;
            dialog.PopupCentered(new Vector2I(340, 100));
            field.GrabFocus();

            void Save()
            {
                string name = field.Text.Trim();

                if (name.Length == 0 || name.StartsWith('@') || name.AsSpan().ContainsAny('[', ']', '\n'))
                    Notice("Choose a layout name without brackets or a leading @.");
                else
                    SaveLayout(name);

                dialog.QueueFree();
            }
        }
    }

    private void BuildRail()
    {
        _canvas.AddChild(_viewportRail);

        foreach (PoseTool tool in Enum.GetValues<PoseTool>())
        {
            string icon = tool switch
            {
                PoseTool.Move => "move",
                PoseTool.Rotate => "rotate",
                PoseTool.Scale => "scale",
                PoseTool.Ik => "ik",
                _ => throw new ArgumentOutOfRangeException(nameof(tool))
            };

            string title = tool == PoseTool.Ik ? "IK" : tool.ToString();

            var button = new Button
            {
                Icon = CreatorIcons.Get(icon),
                IconAlignment = HorizontalAlignment.Center,
                AccessibilityName = title,
                TooltipText = title,
                CustomMinimumSize = Vector2.One * CreatorScreen.CategoryButtonHeight,
                MouseDefaultCursorShape = CursorShape.PointingHand
            };

            button.AddThemeConstantOverride("icon_max_width", CreatorScreen.ToolbarIconSize);
            _viewportRail.AddChild(button);
            button.Pressed += Choose;

            void Choose()
            {
                if (PosingActor is { } actor)
                {
                    FinishDrag();
                    _jointControls!.Pick(actor.SelectedJoint, tool);

                    return;
                }

                if (_selected is null || tool == PoseTool.Ik || (tool == PoseTool.Scale && !_selected.Item.CanScale))
                    return;

                FinishDrag();
                _tool = (ModelRuleTool)tool;
                _characterTab = CharacterTab.Properties;
                Select(_selected);
            }
        }

        _selectionLabel.Position = _viewportRail.Position + new Vector2(CreatorScreen.CategoryButtonHeight + CreatorScreen.PanelHorizontalMargin, 0);
        _selectionLabel.CustomMinimumSize = new Vector2(0, CreatorScreen.CategoryButtonHeight);
        _selectionLabel.VerticalAlignment = VerticalAlignment.Center;
        _selectionLabel.MouseFilter = MouseFilterEnum.Ignore;
        _canvas.AddChild(_selectionLabel);
    }

    private void BuildPin(Container page, ToolPanel tool)
    {
        var header = new HBoxContainer();
        page.AddChild(header);

        if (tool == ToolPanel.Inspector)
        {
            header.AddChild(_inspectorKind);
            header.AddChild(_inspectorName);
            _relinkCharacter = CreatorScreen.ToolbarAction(header, "Relink character…", "load", RelinkCharacter);
        }

        Button pin = Command(header, "Pin", TogglePin);
        _pinButtons.Add(tool, pin);
        pin.Flat = true;

        if (tool != ToolPanel.Inspector)
        {
            pin.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            pin.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            pin.Alignment = HorizontalAlignment.Left;
        }

        void TogglePin()
        {
            if (!_pins.Remove(tool) && _selected is not null)
                _pins[tool] = _selected.Item.Id;

            RefreshInspector();
            PresentGizmo();
        }
    }

    private void RefreshRail()
    {
        PoserCharacter? posing = PosingActor;
        int active = posing is null ? (int)_tool : (int)posing.JointTool;

        for (var index = 0; index <= (int)PoseTool.Ik; index++)
        {
            Button toolButton = _viewportRail.GetChild<Button>(index);
            toolButton.Visible = index != (int)PoseTool.Ik || posing is not null;
            toolButton.Disabled = _selected is null || (index == (int)ModelRuleTool.Scale && !_selected.Item.CanScale);
            toolButton.ThemeTypeVariation = _selected is not null && index == active ? CreatorScreen.ActiveNavigationTheme : "";
        }
    }

    private void RefreshTools()
    {
        if (_pages.Count == 0)
            return;

        _selectionLabel.Text = _selected?.Item.Name ?? "";

        if (_tool == ModelRuleTool.Scale && _selected?.Item.CanScale != true)
            _tool = ModelRuleTool.Move;

        RefreshRail();

        foreach ((ToolPanel tool, Button button) in _pinButtons)
        {
            SceneEntry? target = Target(tool);
            bool pinned = _pins.ContainsKey(tool);
            bool valid = target?.Visual is PoserCharacter;

            if (tool == ToolPanel.Inspector)
            {
                valid = target is not null;
                _inspectorKind.Text = target?.Item.Kind.ToString() ?? (pinned ? "Missing item" : "Select an item");
                _inspectorName.Text = target?.Item.Name ?? "";
                _inspectorName.Visible = valid;
                _relinkCharacter.Visible = target?.Item.Kind == PoserItemKind.Character;
                button.Text = pinned ? "Unpin" : "Pin";
                button.Visible = pinned || valid;
                button.ThemeTypeVariation = pinned ? CreatorScreen.ActiveNavigationTheme : CreatorScreen.InactiveNavigationTheme;
            }
            else
            {
                button.Text = pinned ? $"Unpin · {target?.Item.Name ?? "Missing"}" : valid ? $"Pin · {target!.Item.Name}" : "Select a character";
            }

            button.Disabled = !pinned && !valid;
            button.TooltipText = button.AccessibilityName = button.Text;
        }

        bool canPose = CanTransferPose(Target(ToolPanel.Poses));
        _savePose.Disabled = !canPose;
        _loadPose.Disabled = !canPose;
        _applyPose.Disabled = !canPose || _library.GetSelectedItems().Length == 0;

        foreach ((ToolPanel tool, VBoxContainer body) in _tools)
        {
            foreach (Node node in body.GetChildren())
            {
                body.RemoveChild(node);

                if (node == _transport)
                {
                    AddChild(node);
                    _transport.Hide();
                }
                else
                {
                    node.QueueFree();
                }
            }

            if (!IsOpen(tool))
                continue;

            _buildingPanel = body;

            switch (tool)
            {
                case ToolPanel.Environment:
                    EnvironmentInspector();

                    break;
                case ToolPanel.Animation:
                    _transport.Reparent(body, false);
                    _transport.Show();
                    PlayerInspector(_performance ?? new PoserPerformance());

                    break;
                default:
                    throw new InvalidOperationException();
            }

            _buildingPanel = null;
        }
    }

    private void ToggleAnimation()
    {
        TogglePanel(ToolPanel.Animation);
    }

    private enum EditAction
    {
        Undo,
        Redo
    }
}