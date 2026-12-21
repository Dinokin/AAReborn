using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int PopoverInset = 12;
    private const int PopoverGap = 12;
    private const int PopoverPadding = 8;
    private Control? _creatorPopover;
    private FocusBehaviorRecursiveEnum _popoverFocusBehavior;
    private Button? _popoverTrigger;
    private bool _popoverTriggerHadVisibleFocus;

    private float InspectorPopoverTop => _inspectorPanel.Position.Y + _sectionTabs.Position.Y;

    private VBoxContainer OpenCreatorPopover(Button trigger, Vector2 popoverSize, float? top = null)
    {
        CloseCreatorPopover(false);
        _popoverTriggerHadVisibleFocus = trigger.HasFocus(true);
        _popoverFocusBehavior = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _popoverTrigger = trigger;
        trigger.SetPressedNoSignal(true);

        var overlay = new Control
        {
            Name = "CreatorPopoverOverlay",
            MouseFilter = MouseFilterEnum.Stop,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
        };

        _creatorPopover = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        overlay.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle })
            {
                CloseCreatorPopover(false);
                GetViewport().SetInputAsHandled();
            }
        };

        return PopulateEditorPopover(overlay, _inspectorPanel, popoverSize, top ?? trigger.GetGlobalRect().Position.Y - GlobalPosition.Y);
    }

    internal static VBoxContainer PopulateEditorPopover(Control overlay, Control inspector, Vector2 popoverSize, float top)
    {
        var panel = new PanelContainer
        {
            Name = "CreatorPopover",
            Size = popoverSize,
            MouseFilter = MouseFilterEnum.Stop
        };

        StyleBoxFlat style = Box(Surface, ControlBorder);
        panel.AddThemeStyleboxOverride("panel", style);
        overlay.AddChild(panel);
        float maximumX = overlay.Size.X - popoverSize.X - PopoverInset;
        float maximumY = overlay.Size.Y - popoverSize.Y - PopoverInset;
        float desiredX = inspector.Position.X - popoverSize.X - PopoverGap;
        float x = Mathf.Clamp(desiredX, PopoverInset, maximumX);
        float y = Mathf.Clamp(top, PopoverInset, maximumY);
        panel.Position = new Vector2(x, y);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", PopoverPadding);
        margin.AddThemeConstantOverride("margin_top", PopoverPadding);
        margin.AddThemeConstantOverride("margin_right", PopoverPadding);
        margin.AddThemeConstantOverride("margin_bottom", PopoverPadding);
        panel.AddChild(margin);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", PropertiesSeparation);
        margin.AddChild(content);

        return content;
    }

    private void CloseCreatorPopover(bool restoreFocus = true)
    {
        if (_creatorPopover is not { } overlay)
            return;

        _creatorPopover = null;
        FocusBehaviorRecursive = _popoverFocusBehavior;
        _thumbnailGeneration++;
        _thumbnailWorker?.ReplaceRequests([]);
        _catalogThumbnails.RemoveAll(thumbnail => overlay.IsAncestorOf(thumbnail.Button));
        _catalogScrolls.RemoveWhere(scroll => overlay.IsAncestorOf(scroll));
        _continuousControls.RemoveAll(control => !IsInstanceValid(control) || overlay.IsAncestorOf(control));
        overlay.Hide();
        RemoveChild(overlay);
        overlay.QueueFree();
        EndContinuousEdit();
        ScheduleCatalogThumbnails();

        Button? trigger = _popoverTrigger;
        _popoverTrigger = null;

        if (trigger is not null && IsInstanceValid(trigger) && trigger.IsInsideTree() && !trigger.IsQueuedForDeletion())
        {
            trigger.SetPressedNoSignal(false);

            if (restoreFocus && _popoverTriggerHadVisibleFocus)
                trigger.GrabFocus();
        }
    }
}