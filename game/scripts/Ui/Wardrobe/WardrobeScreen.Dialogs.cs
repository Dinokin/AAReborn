using AAReborn.Characters.Appearance;
using Godot;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen
{
    private const int CompactWidth = 368;
    private const int ChoiceHeight = 40;
    private const int RowGap = 4;
    private const int MaxRows = 6;
    private ColorRect? _modal;
    private Control? _previousFocus;

    private void BeginModal(Color shade)
    {
        if (_modal is not null)
            Dismiss();

        _previousFocus = GetViewport().GuiGetFocusOwner();
        _previousFocus?.ReleaseFocus();

        foreach (Node node in GetChildren())
            node.ProcessMode = ProcessModeEnum.Disabled;

        _modal = new ColorRect
        {
            Name = "Modal",
            Color = shade
        };

        SetProcessInput(true);
        _modal.GuiInput += CloseOutside;
        AddChild(_modal);
        _modal.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PresetCue?.Invoke(MenuSound.List);
    }

    private Panel Dialog(string title, int height, int width = 500)
    {
        BeginModal(new Color("10284470"));
        Panel panel = Section(_modal!, "Dialog", new Rect2((1280 - width) / 2, (720 - height) / 2, width, height));
        UiLayout.Anchor(panel, LayoutPreset.Center);
        panel.MouseFilter = MouseFilterEnum.Stop;
        Caption(panel, title, new Rect2(20, 10, width - 40, 44), 21);
        Button cancel = Command(panel, "Cancel", TextFor("common.cancel", "Cancel"), width <= CompactWidth ? new Rect2(16, height - 54, 106, ChoiceHeight) : new Rect2(24, height - 64, 168, 46));
        cancel.Pressed += Dismiss;
        cancel.GrabFocus(true);

        return panel;
    }

    private void CloseOutside(InputEvent input)
    {
        if (input is not (InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } or InputEventScreenTouch { Pressed: true, LongPress: false }))
            return;

        _modal!.AcceptEvent();
        Dismiss();
    }

    private void Dismiss()
    {
        SetProcessInput(false);
        RemoveChild(_modal!);
        _modal!.QueueFree();
        _modal = null;

        foreach (Node node in GetChildren())
            node.ProcessMode = ProcessModeEnum.Inherit;

        _previousFocus?.GrabFocus(true);
        _previousFocus = null;
    }

    public override void _Input(InputEvent input)
    {
        if (_modal is null || !input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        Dismiss();
    }

    private static int ListHeight(int count) => Math.Min(count, MaxRows) * (ChoiceHeight + RowGap) - RowGap;

    private VBoxContainer ChoiceList(string title, int count)
    {
        int height = ListHeight(count);
        Panel panel = Dialog(title, height + 132, CompactWidth);

        return AddList(panel, new Rect2(16, 66, CompactWidth - 32, height));
    }

    private static VBoxContainer AddList(Panel panel, Rect2 bounds)
    {
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };

        Place(panel, scroll, bounds);

        var list = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        list.AddThemeConstantOverride("separation", RowGap);
        scroll.AddChild(list);

        return list;
    }

    private static Button ListButton(VBoxContainer list, string title, bool selected)
    {
        var button = new Button
        {
            MouseFilter = MouseFilterEnum.Pass,
            Text = title,
            ToggleMode = true,
            ButtonPressed = selected,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0, ChoiceHeight)
        };

        list.AddChild(button);

        if (selected)
            button.GrabFocus(true);

        return button;
    }

    private VBoxContainer Dropdown(Button trigger, int count)
    {
        BeginModal(Colors.Transparent);

        var panel = new Panel
        {
            Name = "Dropdown",
            MouseFilter = MouseFilterEnum.Stop
        };

        StyleBoxFlat paper = Box(new Color("f4f9ff"), 11, Edge);
        paper.ShadowColor = new Color("081f48aa");
        paper.ShadowSize = 10;
        panel.AddThemeStyleboxOverride("panel", paper);

        const int padding = 6;
        int height = ListHeight(count);
        int panelHeight = height + padding * 2;
        Vector2 origin = trigger.GlobalPosition - _modal!.GlobalPosition;
        float top = origin.Y + trigger.Size.Y + RowGap;

        if (top + panelHeight > _modal.Size.Y)
            top = origin.Y - RowGap - panelHeight;

        Place(_modal, panel, new Rect2(origin.X, top, trigger.Size.X, panelHeight));

        return AddList(panel, new Rect2(padding, padding, panel.Size.X - padding * 2, height));
    }

    private void ChooseStyle()
    {
        VBoxContainer list = Dropdown(_style, _edits.Count);

        for (var index = 0; index < _edits.Count; index++)
        {
            int selected = index;
            ListButton(list, _edits.Name(index), index == _edits.Selected).Pressed += Select;

            void Select()
            {
                Dismiss();

                if (_edits.Selected != selected)
                    SelectLook(selected);
            }
        }
    }

    private void NameDialog(string title, int limit, Action<string, Label> submit)
    {
        Panel panel = Dialog(title, 192, CompactWidth);
        LineEdit field = Field(panel, title, new Rect2(16, 64, CompactWidth - 32, 42), limit);
        field.Name = "Name";
        Label error = Caption(panel, "", new Rect2(16, 106, CompactWidth - 32, 30));
        error.AddThemeColorOverride("font_color", Colors.DarkRed);
        Button save = Command(panel, "Done", title, new Rect2(200, 138, 152, ChoiceHeight));
        Emphasize(save);
        save.Pressed += Accept;
        field.TextSubmitted += _ => Accept();
        field.GrabFocus();
        field.Edit();

        void Accept()
        {
            submit(field.Text.Trim(), error);
        }
    }

    private void CopyOutfit()
    {
        VBoxContainer list = ChoiceList(W("copyTo", "Copy outfit to"), _slots.Length - 1);

        foreach (WardrobeSlot destination in Enum.GetValues<WardrobeSlot>())
        {
            if (destination == _useCase)
                continue;

            ListButton(list, $"{SlotName(_useCase)}  →  {SlotName(destination)}", false).Pressed += Copy;

            void Copy()
            {
                Outfits[(int)destination] = CurrentOutfit;
                Dismiss();
                SelectSlot(destination);
            }
        }
    }

    private void Confirm(string title, string message, Action action)
    {
        Panel panel = Dialog(title, 244);
        Label label = Caption(panel, message, new Rect2(24, 64, 452, 105), 19);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        Button confirm = Command(panel, "Done", TextFor("common.confirm", "Confirm"), new Rect2(294, 180, 182, 46));
        Emphasize(confirm);
        confirm.Pressed += Accept;

        void Accept()
        {
            Dismiss();
            action();
        }
    }

    private void ConfirmAll()
    {
        Confirm(W("all", "Apply to all"), W("allPrompt", "Replace all four default outfits for everyone of the same gender?"), ApplyAll);
    }

    private void ApplyAll()
    {
        Apply(true);
    }

    private void ApplySingle()
    {
        Apply(false);
    }

    private void Apply(bool all)
    {
        try
        {
            Applied?.Invoke(_edits.Apply(), all);
        }
        catch (InvalidDataException)
        {
            Message(W("unsupported", "This card’s styles could not be saved."));
        }
    }

    private void Message(string message)
    {
        Panel panel = Dialog(TextFor("roster.wardrobe", "Wardrobe"), 178, CompactWidth);
        Caption(panel, message, new Rect2(16, 56, CompactWidth - 32, 66)).AutowrapMode = TextServer.AutowrapMode.WordSmart;
        panel.GetNode<Button>("Cancel").Text = TextFor("common.close", "Close");
    }
}