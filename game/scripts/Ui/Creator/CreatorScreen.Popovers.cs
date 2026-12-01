using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int PopoverInset = 12;
    private const int PopoverGap = 12;
    private const int PopoverPadding = 8;
    private Control? _creatorPopover;
    private Button? _popoverTrigger;
    private FocusBehaviorRecursiveEnum _popoverFocusBehavior;

    private float InspectorPopoverTop => _inspectorPanel.Position.Y + _sectionTabs.Position.Y;

    private VBoxContainer OpenCreatorPopover(Button trigger, Vector2 popoverSize, float? top = null)
    {
        CloseCreatorPopover(false);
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
                CloseCreatorPopover(hideFocus: true);
                GetViewport().SetInputAsHandled();
            }
        };

        var panel = new PanelContainer
        {
            Name = "CreatorPopover",
            Size = popoverSize,
            MouseFilter = MouseFilterEnum.Stop
        };
        var border = new Color("525967");
        var style = Box(Surface, border);
        panel.AddThemeStyleboxOverride("panel", style);
        overlay.AddChild(panel);
        float maximumX = Size.X - popoverSize.X - PopoverInset;
        float maximumY = Size.Y - popoverSize.Y - PopoverInset;
        float desiredX = _inspectorPanel.Position.X - popoverSize.X - PopoverGap;
        float x = Mathf.Clamp(desiredX, PopoverInset, maximumX);
        float y = Mathf.Clamp(top ?? trigger.GetGlobalRect().Position.Y - GlobalPosition.Y, PopoverInset, maximumY);
        panel.Position = new(x, y);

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

    private void CloseCreatorPopover(bool restoreFocus = true, bool hideFocus = false)
    {
        if (_creatorPopover is not { } overlay)
        {
            return;
        }

        _creatorPopover = null;
        FocusBehaviorRecursive = _popoverFocusBehavior;
        _thumbnailGeneration++;
        _thumbnailWorker?.ReplaceRequests([]);
        _catalogThumbnails.RemoveAll(
            thumbnail => overlay.IsAncestorOf(thumbnail.Button));
        _catalogScrolls.RemoveWhere(
            scroll => overlay.IsAncestorOf(scroll));
        _continuousControls.RemoveAll(
            control => !IsInstanceValid(control) || overlay.IsAncestorOf(control));
        overlay.Hide();
        RemoveChild(overlay);
        overlay.QueueFree();
        EndContinuousEdit();
        ScheduleCatalogThumbnails();

        var trigger = _popoverTrigger;
        _popoverTrigger = null;
        if (trigger is not null && IsInstanceValid(trigger) && trigger.IsInsideTree() && !trigger.IsQueuedForDeletion())
        {
            trigger.SetPressedNoSignal(false);
            if (restoreFocus)
            {
                trigger.GrabFocus(hideFocus);
            }
        }
    }
}
