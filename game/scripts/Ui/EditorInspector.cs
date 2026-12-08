using Godot;
using static AAReborn.Ui.Creator.CreatorScreen;

namespace AAReborn.Ui;

internal sealed partial class EditorInspector : Panel
{
    private const int ScrollbarGap = 3;
    private const int SeparatorTop = InspectorPadding + CategoryButtonHeight + PropertiesSeparation;
    private const int TabsTop = SeparatorTop + PropertiesSeparation * 2;
    internal const int ContentWidth = InspectorWidth - InspectorPadding * 2;
    internal HBoxContainer Toolbar { get; private set; } = null!;
    internal HBoxContainer Tabs { get; } = new() { Visible = false };
    internal ScrollContainer Scroll { get; } = new() { Name = "PropertiesScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    internal VBoxContainer Properties { get; } = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly MarginContainer _margin = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };

    public override void _Ready()
    {
        Toolbar = ToolbarRow(this);
        Toolbar.Position = new(InspectorPadding, InspectorPadding);
        Toolbar.Size = new(ContentWidth, CategoryButtonHeight);
        AddChild(new HSeparator { Position = new(InspectorPadding, SeparatorTop), Size = new(ContentWidth, PropertiesSeparation) });
        Tabs.Position = new(InspectorPadding, TabsTop);
        Tabs.Size = new(ContentWidth, SectionTabHeight);
        Tabs.AddThemeConstantOverride("separation", PropertiesSeparation);
        AddChild(Tabs);
        Scroll.AddThemeConstantOverride("scrollbar_h_separation", ScrollbarGap);
        AddChild(Scroll);
        Scroll.AddChild(_margin);
        Properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        _margin.AddChild(Properties);
        _margin.MinimumSizeChanged += Fit;
    }

    internal void Fit()
    {
        var workspace = GetParentAreaSize();
        Position = new(workspace.X - InspectorWidth - FloatingInset, FloatingInset);
        float propertyTop = Tabs.Visible ? TabsTop + SectionTabHeight + PropertiesSeparation : TabsTop;
        float availableHeight = Mathf.Max(0, workspace.Y - FloatingInset * 2 - propertyTop - InspectorPadding);
        float contentHeight = _margin.GetCombinedMinimumSize().Y;
        float propertyHeight = Mathf.Min(contentHeight, availableHeight);
        float propertyWidth = ContentWidth;
        if (contentHeight > availableHeight)
            propertyWidth += Scroll.GetVScrollBar().GetCombinedMinimumSize().X + ScrollbarGap;
        Scroll.Position = new(InspectorPadding, propertyTop);
        Scroll.Size = new(propertyWidth, propertyHeight);
        Size = new(InspectorWidth, propertyTop + propertyHeight + InspectorPadding);
    }
}
