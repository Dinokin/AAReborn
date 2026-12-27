using AAReborn.Storage.Poses;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;
using static Godot.Control;

namespace AAReborn.Ui.Editors;

internal sealed record CardSheet(VBoxContainer Content, HBoxContainer Actions, Label Error, Action Close)
{
    internal void ShowError(string message)
    {
        Error.Text = message;
        Error.Show();
    }
}

internal static class EditorDialogs
{
    internal const float ModalOverlayOpacity = .35f;
    internal const int ModalOverlayZIndex = 100;
    private const int PhotoPromptPadding = 16;
    private const int PopoverPadding = 8;

    internal static readonly string[] OpenPoseFilters = [$"*{PoseFiles.Extension},*.scene,*.png ; AA2U poses and scenes ; image/png,application/json,application/octet-stream"];

    // Godot appends unmatched extensions to the entire document URI.
    internal static readonly string[] SavePoseFilters = OperatingSystem.IsAndroid() ? ["* ; Pose ; application/octet-stream"] : [$"*{PoseFiles.Extension} ; Pose"];

    internal static Button DialogAction(CardSheet sheet, string label)
    {
        var button = new Button
        {
            Text = label,
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        button.ThemeTypeVariation = AccentButtonTheme;
        sheet.Actions.AddChild(button);

        return button;
    }

    internal static StyleBoxFlat DialogPanel()
    {
        StyleBoxFlat panel = Chrome();
        panel.SetContentMarginAll(InspectorPadding);

        return panel;
    }

    internal static FileDialog CreateFileDialog(Node parent, string caption, string[] filters, FileDialog.FileModeEnum mode)
    {
        var dialog = new FileDialog
        {
            Title = caption,
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = mode,
            Filters = filters,
            UseNativeDialog = true,
            Exclusive = true
        };

        parent.AddChild(dialog);
        dialog.Canceled += dialog.QueueFree;

        return dialog;
    }

    internal static void ShowFileDialog(FileDialog dialog, Action<string> select)
    {
        dialog.FileSelected += Selected;
        dialog.PopupCenteredRatio(0.7f);

        void Selected(string path)
        {
            dialog.QueueFree();
            select(path);
        }
    }

    internal static CardSheet OpenSheet(Control owner, SheetOptions options, Action closed)
    {
        Control? previousFocus = owner.GetViewport().GuiGetFocusOwner();

        if (previousFocus is Button && !previousFocus.HasFocus(true))
            previousFocus = null;

        FocusBehaviorRecursiveEnum previousFocusBehavior = owner.FocusBehaviorRecursive;
        owner.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        owner.GetViewport().GuiReleaseFocus();

        var overlay = new ColorRect
        {
            Name = "CreatorCardSheet",
            Color = new Color(Colors.Black, ModalOverlayOpacity),
            MouseFilter = MouseFilterEnum.Stop,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled,
            ZIndex = ModalOverlayZIndex
        };

        owner.AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        overlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        StyleBoxFlat chrome = DialogPanel();

        if (options.PhotoPrompt)
            chrome.SetContentMarginAll(PhotoPromptPadding);

        panel.AddThemeStyleboxOverride("panel", chrome);
        center.AddChild(panel);

        void FitPanel()
        {
            UiLayout.ControlInsets insets = UiLayout.GameplayInsets(owner.GetWindow(), FloatingInset);
            center.OffsetLeft = insets.Left;
            center.OffsetTop = insets.Top;
            center.OffsetRight = -insets.Right;
            center.OffsetBottom = -insets.Bottom;
            panel.CustomMinimumSize = ((Vector2)options.MinimumSize).Min(center.Size);
        }

        FitPanel();
        owner.Resized += FitPanel;
        var stack = new VBoxContainer();
        int separation = options.PhotoPrompt ? InspectorPadding : PropertiesSeparation;
        stack.AddThemeConstantOverride("separation", separation);
        panel.AddChild(stack);
        var header = new HBoxContainer();
        stack.AddChild(header);
        Text(header, options.Title, TitleFontSize).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var content = new VBoxContainer();
        stack.AddChild(content);
        Label error = Text(stack, "");
        error.Name = "CreatorCardSheetError";
        error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        error.Hide();

        var actions = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End
        };

        actions.AddThemeConstantOverride("separation", separation);
        stack.AddChild(actions);

        Button dismiss;

        if (options.DismissText is null)
        {
            actions.Hide();

            dismiss = new Button
            {
                Text = "×",
                Flat = true,
                AccessibilityName = "Close",
                CustomMinimumSize = new Vector2(EditorControlHeight, EditorControlHeight)
            };

            header.AddChild(dismiss);
        }
        else
        {
            dismiss = new Button
            {
                Text = options.DismissText,
                CustomMinimumSize = new Vector2(0, EditorControlHeight)
            };

            actions.AddChild(dismiss);
        }

        dismiss.Pressed += Close;
        dismiss.GrabFocus(true);

        return new CardSheet(content, actions, error, Close);

        void Close()
        {
            owner.Resized -= FitPanel;
            overlay.Hide();
            owner.RemoveChild(overlay);
            overlay.QueueFree();
            owner.FocusBehaviorRecursive = previousFocusBehavior;
            closed();

            if (previousFocus is not null && GodotObject.IsInstanceValid(previousFocus) && previousFocus.IsVisibleInTree())
                previousFocus.GrabFocus();
        }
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
        UiLayout.ControlInsets insets = UiLayout.GameplayInsets(overlay.GetWindow());
        panel.Resized += PlacePanel;
        PlacePanel();

        void PlacePanel()
        {
            float maximumX = overlay.Size.X - panel.Size.X - insets.Right;
            float maximumY = overlay.Size.Y - panel.Size.Y - insets.Bottom;
            float desiredX = inspector.Position.X - panel.Size.X - PopoverGap;
            panel.Position = new Vector2(Mathf.Clamp(desiredX, insets.Left, maximumX), Mathf.Clamp(top, insets.Top, maximumY));
        }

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

    internal readonly record struct SheetOptions(string Title, Vector2I MinimumSize, string? DismissText = "Cancel", bool PhotoPrompt = false);
}