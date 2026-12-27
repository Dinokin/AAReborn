using Godot;
using static AAReborn.Ui.Editors.EditorTheme;
using static AAReborn.Ui.Editors.EditorToolbar;

namespace AAReborn.Ui.Editors;

internal sealed partial class EditorInspector : Panel
{
    private const int ScrollbarGap = 3;
    private const int SeparatorTop = InspectorPadding + CategoryButtonHeight + PropertiesSeparation;
    private const int TabsTop = SeparatorTop + PropertiesSeparation * 2;
    internal const int ContentWidth = InspectorWidth - InspectorPadding * 2;

    private readonly MarginContainer _margin = new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    internal bool Docked { get; init; }

    internal UiLayout.ControlInsets Insets { get; set; } = new(FloatingInset, FloatingInset, FloatingInset, FloatingInset);

    internal HBoxContainer Toolbar { get; private set; } = null!;

    internal HBoxContainer Tabs { get; private set; } = null!;

    internal ScrollContainer Scroll { get; } = new()
    {
        Name = "PropertiesScroll",
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        ScrollDeadzone = EditorScrollDeadzone
    };

    internal VBoxContainer Properties { get; } = new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    internal void ReleasePointerFocus(Control editor, InputEvent input)
    {
        if (input is not (InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } or InputEventScreenTouch { Pressed: false }))
            return;

        // Godot cancels the pending click if focus leaves before GUI dispatch.
        if (editor.GetViewport().GuiGetFocusOwner() is Button button && editor.IsAncestorOf(button) && !button.HasFocus(true))
            CallDeferred(MethodName.ReleaseClickedButton, button.GetInstanceId());
    }

    private void ReleaseClickedButton(ulong buttonId)
    {
        if (IsInsideTree() && GetViewport().GuiGetFocusOwner() is Button button && button.GetInstanceId() == buttonId && !button.HasFocus(true))
            button.ReleaseFocus();
    }

    public override void _Ready()
    {
        Scroll.AddThemeConstantOverride("scrollbar_h_separation", ScrollbarGap);
        Scroll.AddChild(_margin);
        _margin.AddChild(Properties);

        if (Docked)
        {
            Scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
            AddChild(Scroll);
            Scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            return;
        }

        Properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        Toolbar = ToolbarRow(this);
        Toolbar.Position = new Vector2(InspectorPadding, InspectorPadding);
        Toolbar.Size = new Vector2(ContentWidth, CategoryButtonHeight);

        AddChild(new HSeparator
        {
            Position = new Vector2(InspectorPadding, SeparatorTop),
            Size = new Vector2(ContentWidth, PropertiesSeparation)
        });

        Tabs = new HBoxContainer
        {
            Visible = false
        };

        Tabs.Position = new Vector2(InspectorPadding, TabsTop);
        Tabs.Size = new Vector2(ContentWidth, SectionTabHeight);
        Tabs.AddThemeConstantOverride("separation", PropertiesSeparation);
        AddChild(Tabs);
        AddChild(Scroll);
        _margin.MinimumSizeChanged += Fit;
    }

    internal void Fit()
    {
        Vector2 workspace = GetParentAreaSize();
        Position = new Vector2(workspace.X - InspectorWidth - Insets.Right, Insets.Top);
        float propertyTop = Tabs.Visible ? TabsTop + SectionTabHeight + PropertiesSeparation : TabsTop;
        float availableHeight = Mathf.Max(0, workspace.Y - Insets.Top - Insets.Bottom - propertyTop - InspectorPadding);
        float contentHeight = _margin.GetCombinedMinimumSize().Y;
        float propertyHeight = Mathf.Min(contentHeight, availableHeight);
        float propertyWidth = ContentWidth;

        if (contentHeight > availableHeight)
            propertyWidth += Scroll.GetVScrollBar().GetCombinedMinimumSize().X + ScrollbarGap;

        Scroll.Position = new Vector2(InspectorPadding, propertyTop);
        Scroll.Size = new Vector2(propertyWidth, propertyHeight);
        Size = new Vector2(InspectorWidth, propertyTop + propertyHeight + InspectorPadding);
    }
}