using AAReborn.Ui.Editors;
using Godot;
using Godot.Collections;
using Array = System.Array;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const string LastLayout = "@last";
    private const string LayoutFile = "user://poser-layouts.cfg";

    private const int TabTarget = 100;

    private readonly Control _canvas = new()
    {
        MouseFilter = MouseFilterEnum.Ignore,
        CustomMinimumSize = new Vector2(260, 160),
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        SizeFlagsVertical = SizeFlags.ExpandFill
    };

    private readonly SplitContainer _columns = Split(false);
    private readonly SplitContainer _dockRows = Split(true);

    private readonly ColorRect _dropHint = new()
    {
        Color = new Color(EditorTheme.Accent, .36f),
        MouseFilter = MouseFilterEnum.Ignore,
        Visible = false
    };

    private readonly ConfigFile _layouts = new();
    private readonly System.Collections.Generic.Dictionary<ToolPanel, Control> _pages = [];
    private readonly System.Collections.Generic.Dictionary<DockSide, SplitContainer> _sides = [];
    private readonly System.Collections.Generic.Dictionary<TabContainer, Window> _windows = [];

    private static SplitContainer Split(bool vertical)
    {
        var split = new SplitContainer
        {
            Vertical = vertical,
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };

        split.AddThemeConstantOverride("separation", 5);

        return split;
    }

    private void BuildStudio(PanelContainer toolbar, PanelContainer hierarchy)
    {
        var workspace = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        _editorUi.AddChild(workspace);
        _editorUi.MoveChild(workspace, 0);
        workspace.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        toolbar.Reparent(workspace, false);
        workspace.AddChild(_dockRows);
        AddSide(DockSide.Top, _dockRows);
        _dockRows.AddChild(_columns);
        AddSide(DockSide.Bottom, _dockRows);
        AddSide(DockSide.Left, _columns);
        _columns.AddChild(_canvas);
        AddSide(DockSide.Right, _columns);
        _canvas.ItemRectChanged += FitStage;
        PrepareDockDrop();
        BuildRail();
        _layouts.Load(LayoutFile);
        Page(ToolPanel.Scene, hierarchy);
        Page(ToolPanel.Inspector, BuildInspector());
        Page(ToolPanel.Poses, BuildLibrary());

        foreach (ToolPanel tool in new[]
        {
            ToolPanel.Animation,
            ToolPanel.Environment
        })
        {
            var body = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            _tools.Add(tool, body);
            Page(tool, body, true);
        }

        LoadLayout(LastLayout);

        void AddSide(DockSide side, SplitContainer parent)
        {
            const int inspectorWidth = 360;
            const int panelWidth = 336;

            SplitContainer edge = Split(!parent.Vertical);
            parent.AddChild(edge);
            _sides.Add(side, edge);
            edge.SizeFlagsStretchRatio = .31f;

            if (!parent.Vertical)
                edge.CustomMinimumSize = new Vector2(side == DockSide.Right ? inspectorWidth : panelWidth, 0);
        }

        void Page(ToolPanel tool, Control content, bool scroll = false)
        {
            var page = new VBoxContainer
            {
                Name = tool.ToString()
            };

            _pages.Add(tool, page);

            if (content.GetParent() is { } previous)
                previous.RemoveChild(content);

            if (tool is ToolPanel.Inspector or ToolPanel.Poses)
                BuildPin(page, tool);

            Container holder = page;

            if (scroll)
            {
                holder = new ScrollContainer
                {
                    SizeFlagsVertical = SizeFlags.ExpandFill
                };

                page.AddChild(holder);
            }

            content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            content.SizeFlagsVertical = SizeFlags.ExpandFill;
            holder.AddChild(content);
        }
    }

    private void FitStage()
    {
        if (!_canvas.IsInsideTree())
            return;

        _view.Position = _editorUi.Visible ? _canvas.GlobalPosition - GlobalPosition : Vector2.Zero;
        _view.Size = _editorUi.Visible ? _canvas.Size : Size;
    }

    private void ShowWorkspace(bool visible)
    {
        foreach ((TabContainer tabs, Window window) in _windows)
            window.Visible = visible && tabs.Visible;

        _markers.Visible = visible && PosingActor is not null;
        FitStage();
    }

    private TabContainer NewDock(DockSide side, Rect2I bounds = default)
    {
        var tabs = new TabContainer
        {
            DragToRearrangeEnabled = true,
            TabsRearrangeGroup = 1,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ClipTabs = true,
            ClipContents = true
        };

        var menu = new PopupMenu();
        tabs.AddChild(menu);
        tabs.SetPopup(menu);
        menu.AddItem("Split left", (int)DockAction.Left);
        menu.AddItem("Split right", (int)DockAction.Right);
        menu.AddItem("Split above", (int)DockAction.Top);
        menu.AddItem("Split below", (int)DockAction.Bottom);
        menu.AddItem("Float", (int)DockAction.Float);
        menu.AddSeparator();
        menu.AddItem("Close panel", (int)DockAction.Close);
        menu.IdPressed += MovePanel;
        menu.AboutToPopup += ListTargets;
        tabs.ChildOrderChanged += QueueDockUpdate;

        if (side == DockSide.Window)
        {
            var window = new Window
            {
                Visible = false,
                Title = "Poser",
                ForceNative = !OperatingSystem.IsAndroid() && DisplayServer.HasFeature(DisplayServer.Feature.Subwindows),
                Theme = Theme,
                MinSize = new Vector2I(260, 160),
                Size = new Vector2I(420, 560)
            };

            _windows.Add(tabs, window);
            AddChild(window);
            window.AddChild(tabs);
            tabs.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            window.CloseRequested += Redock;
            window.FocusExited += EndInteraction;
            window.WindowInput += HandleKey;

            void HandleKey(InputEvent input)
            {
                if (CancelFaceDrag(input))
                    window.SetInputAsHandled();
                else if (input is InputEventKey && window.GuiGetFocusOwner() is not LineEdit)
                    _Input(input);
            }

            if (bounds.HasArea() && !window.IsEmbedded())
            {
                int screen = DisplayServer.GetScreenFromRect(bounds);
                Rect2I usable = DisplayServer.ScreenGetUsableRect(screen < 0 ? GetWindow().CurrentScreen : screen);
                window.Size = bounds.Size.Min(usable.Size - new Vector2I(0, 40));
                window.Position = bounds.Position.Clamp(usable.Position + new Vector2I(0, 40), usable.End - window.Size);
                window.Show();
            }
            else
            {
                window.PopupCentered();
            }
        }
        else
        {
            _sides[side].AddChild(tabs);
        }

        return tabs;

        void Redock()
        {
            TabContainer target = NewDock(DockSide.Right);
            Control current = tabs.GetCurrentTabControl();

            while (tabs.GetTabCount() > 0)
            {
                bool hidden = tabs.IsTabHidden(0);
                tabs.GetTabControl(0).Reparent(target, false);
                HideTab(target, target.GetTabCount() - 1, hidden);
            }

            target.CurrentTab = target.GetTabIdxFromControl(current);

            RefreshDocks();
        }

        void ListTargets()
        {
            const int fixedItems = 7;

            while (menu.ItemCount > fixedItems)
                menu.RemoveItem(fixedItems);

            foreach ((ToolPanel tool, Control page) in _pages)
            {
                if (page.GetParent() != tabs && IsOpen(tool))
                    menu.AddItem($"Tab with {tool}", TabTarget + (int)tool);
            }
        }

        void MovePanel(long id)
        {
            Control page = tabs.GetCurrentTabControl();
            ToolPanel tool = Enum.Parse<ToolPanel>(page.Name);

            if (id == (int)DockAction.Close)
            {
                TogglePanel(tool);

                return;
            }

            TabContainer target;

            if (id >= TabTarget)
                target = (TabContainer)_pages[(ToolPanel)(id - TabTarget)].GetParent();
            else
                target = NewDock((DockAction)id switch
                {
                    DockAction.Left => DockSide.Left,
                    DockAction.Right => DockSide.Right,
                    DockAction.Top => DockSide.Top,
                    DockAction.Bottom => DockSide.Bottom,
                    DockAction.Float => DockSide.Window,
                    _ => throw new ArgumentOutOfRangeException(nameof(id))
                });

            page.Reparent(target, false);
            target.CurrentTab = target.GetTabIdxFromControl(page);
            RefreshDocks();
        }
    }

    private void PrepareDockDrop()
    {
        _view.AddChild(_dropHint);
        _view.SetDragForwarding(default, Callable.From<Vector2, Variant, bool>(Preview), Callable.From<Vector2, Variant>(Drop));
        _view.MouseExited += _dropHint.Hide;

        bool Preview(Vector2 point, Variant payload)
        {
            if (DraggedPage(payload) is null)
                return false;

            Rect2 preview = Side(point) switch
            {
                DockSide.Left => new Rect2(0, 0, .25f, 1),
                DockSide.Right => new Rect2(.75f, 0, .25f, 1),
                DockSide.Top => new Rect2(0, 0, 1, .25f),
                DockSide.Bottom => new Rect2(0, .75f, 1, .25f),
                DockSide.Window => new Rect2(.25f, .25f, .5f, .5f),
                _ => throw new InvalidOperationException()
            };

            _dropHint.Position = preview.Position * _view.Size;
            _dropHint.Size = preview.Size * _view.Size;
            _dropHint.Show();

            return true;
        }

        DockSide Side(Vector2 point)
        {
            Vector2 fraction = point / _view.Size - Vector2.One * .5f;

            if (fraction.Abs().MaxAxisIndex() == Vector2.Axis.X && Mathf.Abs(fraction.X) >= .25f)
                return fraction.X < 0 ? DockSide.Left : DockSide.Right;

            if (Mathf.Abs(fraction.Y) >= .25f)
                return fraction.Y < 0 ? DockSide.Top : DockSide.Bottom;

            return DockSide.Window;
        }

        Control? DraggedPage(Variant payload)
        {
            if (payload.VariantType != Variant.Type.Dictionary)
                return null;

            Dictionary tab = payload.AsGodotDictionary();

            if (!tab.TryGetValue("tab_type", out Variant kind) || kind.AsString() != "tab_container_tab")
                return null;

            TabBar? bar = GetNodeOrNull<TabBar>(tab["from_path"].AsNodePath());

            if (bar is null || !IsAncestorOf(bar))
                return null;

            Node? parent = bar.GetParent();

            while (parent is not null && parent != this && parent is not TabContainer)
                parent = parent.GetParent();

            return parent is TabContainer tabs ? tabs.GetTabControl(tab["tab_index"].AsInt32()) : null;
        }

        void Drop(Vector2 point, Variant payload)
        {
            _dropHint.Hide();

            if (DraggedPage(payload) is not { } page)
                return;

            page.Reparent(NewDock(Side(point)), false);
            RefreshDocks();
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd)
            _dropHint.Hide();
    }

    private void QueueDockUpdate()
    {
        if (IsInsideTree())
            Callable.From(RefreshDocks).CallDeferred();
    }

    private void RefreshDocks()
    {
        if (!IsInsideTree())
            return;

        foreach (SplitContainer side in _sides.Values)
        {
            var visible = false;

            foreach (Node child in side.GetChildren())
            {
                if (child is TabContainer tabs)
                    visible |= UpdateTabs(tabs);
            }

            side.Visible = visible;
        }

        foreach ((TabContainer tabs, Window window) in _windows.ToArray())
        {
            if (tabs.GetTabCount() == 0)
            {
                _windows.Remove(tabs);
                window.Hide();
                window.QueueFree();

                continue;
            }

            window.Visible = UpdateTabs(tabs) && _editorUi.Visible;

            if (window.Visible)
                window.Title = $"Poser · {tabs.GetCurrentTabControl().Name}";
        }

        static bool UpdateTabs(TabContainer tabs)
        {
            if (tabs.GetTabCount() == 0)
            {
                tabs.Hide();
                tabs.QueueFree();

                return false;
            }

            int first = -1;

            for (var i = 0; i < tabs.GetTabCount(); i++)
            {
                if (!tabs.IsTabHidden(i))
                {
                    first = i;

                    break;
                }
            }

            tabs.Visible = first >= 0;

            if (first >= 0 && (tabs.CurrentTab < 0 || tabs.IsTabHidden(tabs.CurrentTab)))
                tabs.CurrentTab = first;

            return tabs.Visible;
        }
    }

    private bool IsOpen(ToolPanel tool)
    {
        if (!_pages.TryGetValue(tool, out Control? page) || page.GetParent() is not TabContainer tabs)
            return false;

        return !tabs.IsTabHidden(tabs.GetTabIdxFromControl(page));
    }

    private void TogglePanel(ToolPanel tool)
    {
        if (IsOpen(tool) && _pages[tool].GetParent() is TabContainer tabs && tabs.GetCurrentTabControl() != _pages[tool])
        {
            SetPanel(tool, true);

            return;
        }

        SetPanel(tool, !IsOpen(tool));
        RefreshInspector();
    }

    private void SetPanel(ToolPanel tool, bool show)
    {
        Control page = _pages[tool];
        var tabs = (TabContainer)page.GetParent();
        int index = tabs.GetTabIdxFromControl(page);
        HideTab(tabs, index, !show);

        if (show)
            tabs.CurrentTab = index;

        RefreshDocks();
    }

    private static void HideTab(TabContainer tabs, int index, bool hidden)
    {
        TabBar bar = tabs.GetTabBar();
        bar.DeselectEnabled = true;
        tabs.SetTabHidden(index, hidden);
        bar.DeselectEnabled = false;
    }

    private void SaveLayout(string name)
    {
        if (_pages.Count == 0)
            return;

        if (_layouts.HasSection(name))
            _layouts.EraseSection(name);

        var group = 0;
        _layouts.SetValue(name, "columns", _columns.SplitOffsets);
        _layouts.SetValue(name, "rows", _dockRows.SplitOffsets);

        foreach ((DockSide side, SplitContainer edge) in _sides)
        {
            _layouts.SetValue(name, side.ToString(), edge.SplitOffsets);

            foreach (Node child in edge.GetChildren())
            {
                if (child is TabContainer tabs && tabs.GetTabCount() > 0)
                    SaveGroup(side, tabs, default);
            }
        }

        foreach ((TabContainer tabs, Window window) in _windows)
            SaveGroup(DockSide.Window, tabs, new Rect2I(window.Position, window.Size));

        if (_layouts.Save(LayoutFile) != Error.Ok)
            Notice("Could not save the workspace layout.");

        void SaveGroup(DockSide side, TabContainer tabs, Rect2I bounds)
        {
            for (var i = 0; i < tabs.GetTabCount(); i++)
            {
                string key = tabs.GetTabControl(i).Name;
                _layouts.SetValue(name, key, new Vector4I((int)side, group, i, tabs.IsTabHidden(i) ? -1 : i == tabs.CurrentTab ? 1 : 0));

                if (side == DockSide.Window)
                    _layouts.SetValue(name, key + "Bounds", bounds);
            }

            group++;
        }
    }

    private void LoadLayout(string name)
    {
        bool saved = _layouts.HasSection(name);

        foreach (Control page in _pages.Values)
            page.GetParent()?.RemoveChild(page);

        foreach (SplitContainer side in _sides.Values)
        {
            foreach (Node child in side.GetChildren())
            {
                if (child is TabContainer)
                {
                    side.RemoveChild(child);
                    child.QueueFree();
                }
            }
        }

        foreach (Window window in _windows.Values)
        {
            window.Hide();
            window.QueueFree();
        }

        _windows.Clear();
        var positions = new List<PanelPosition>(_pages.Count);

        foreach (ToolPanel tool in _pages.Keys)
        {
            Vector4I position = tool switch
            {
                ToolPanel.Scene => new Vector4I((int)DockSide.Right, 0, 0, 1),
                ToolPanel.Inspector => new Vector4I((int)DockSide.Right, 1, 0, 1),
                ToolPanel.Poses => new Vector4I((int)DockSide.Right, 2, 0, 1),
                ToolPanel.Animation or ToolPanel.Environment => new Vector4I((int)DockSide.Left, 4, (int)tool, -1),
                _ => throw new ArgumentOutOfRangeException(nameof(tool))
            };

            if (saved && _layouts.GetValue(name, tool.ToString(), position).AsVector4I() is { } restored && Enum.IsDefined((DockSide)restored.X))
                position = restored;

            positions.Add(new PanelPosition(tool, position));
        }

        positions.Sort(ComparePosition);
        TabContainer? tabs = null;
        int lastGroup = -1;

        foreach ((ToolPanel tool, Vector4I position) in positions)
        {
            if (tabs is null || position.Y != lastGroup)
            {
                Rect2I bounds = saved ? _layouts.GetValue(name, tool + "Bounds", new Rect2I()).AsRect2I() : default;
                tabs = NewDock((DockSide)position.X, bounds);
                lastGroup = position.Y;

                tabs.SizeFlagsStretchRatio = tool switch
                {
                    ToolPanel.Scene => .55f,
                    ToolPanel.Poses => .33f,
                    _ => 1
                };
            }

            tabs.AddChild(_pages[tool]);
            int index = tabs.GetTabCount() - 1;
            HideTab(tabs, index, position.W < 0);

            if (position.W > 0)
                tabs.CurrentTab = index;
        }

        RefreshDocks();
        RestoreOffsets(_columns, "columns");
        RestoreOffsets(_dockRows, "rows");

        foreach ((DockSide side, SplitContainer edge) in _sides)
            RestoreOffsets(edge, side.ToString());

        RefreshInspector();

        void RestoreOffsets(SplitContainer split, string key)
        {
            split.SplitOffsets = saved ? _layouts.GetValue(name, key, Array.Empty<int>()).AsInt32Array() : [];
        }

        static int ComparePosition(PanelPosition a, PanelPosition b)
        {
            int group = a.Placement.Y.CompareTo(b.Placement.Y);

            return group == 0 ? a.Placement.Z.CompareTo(b.Placement.Z) : group;
        }
    }

    private enum ToolPanel
    {
        Scene = 0,
        Inspector = 1,
        Poses = 2,
        Animation = 6,
        Environment = 7
    }

    private enum DockSide
    {
        Left = 0,
        Right = 1,
        Top = 2,
        Bottom = 3,
        Window = 4
    }

    private enum DockAction
    {
        Left,
        Right,
        Top,
        Bottom,
        Float,
        Close
    }

    private readonly record struct PanelPosition(ToolPanel Tool, Vector4I Placement);
}