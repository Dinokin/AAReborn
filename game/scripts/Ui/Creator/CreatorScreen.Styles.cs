using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int StylePickerWidth = 130;
    private static readonly Vector2I AddStyleDialogSize = new(340, 130);
    private OptionButton _stylePicker = null!;

    private void BuildPreviewStylePicker(HBoxContainer footer)
    {
        var label = Text(footer, "Style", ChromeLabelFontSize);
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        label.Modulate = Muted;
        _stylePicker = new OptionButton
        {
            CustomMinimumSize = new(StylePickerWidth, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            AccessibilityName = "Card style",
            FitToLongestItem = false
        };
        _stylePicker.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(_stylePicker);
        _stylePicker.ItemSelected += SelectCardStyle;
    }

    private void RefreshPreviewStyles()
    {
        _stylePicker.Clear();
        for (int index = 0; index < Document.StyleCount; index++)
            _stylePicker.AddItem(Document.StyleName(index), index);

        _stylePicker.Select(Document.StyleIndex);
        _stylePicker.TooltipText = _stylePicker.GetItemText(Document.StyleIndex);
        _stylePicker.Disabled = _saving || _stylePicker.ItemCount <= 1;
    }

    private void SelectCardStyle(long index)
    {
        Document.SelectStyle(_stylePicker.GetItemId((int)index));
        ReloadControls();
    }

    private void BuildStyles()
    {
        for (int index = 0; index < Document.StyleCount; index++)
            BuildStyleRow(index, Document.StyleName(index));

        var add = new Button
        {
            Text = "Add style",
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin
        };
        _properties.AddChild(add);
        add.Pressed += OpenAddStyle;
    }

    private void BuildStyleRow(int index, string name)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", PropertiesSeparation);
        _properties.AddChild(row);

        var entry = OverridePathEdit("StyleName", name, "");
        entry.Editable = false;
        entry.AccessibilityName = "Style name";
        entry.TooltipText = name;
        row.AddChild(entry);

        var remove = new Button
        {
            Text = "Remove",
            AccessibilityName = $"Remove {name}",
            Disabled = index == 0,
            TooltipText = index == 0 ? "The default style is required." : $"Remove {name}",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        row.AddChild(remove);
        remove.Pressed += Remove;

        void Remove()
        {
            Change(document => document.RemoveStyle(index), rebuild: true);
        }
    }

    private void OpenAddStyle()
    {
        var dialog = new ConfirmationDialog
        {
            Title = "Add style",
            OkButtonText = "Add style",
            DialogHideOnOk = false,
            Theme = Theme
        };
        AddChild(dialog);
        var fields = new VBoxContainer();
        fields.AddThemeConstantOverride("separation", PropertiesSeparation);
        dialog.AddChild(fields);
        var name = new LineEdit
        {
            PlaceholderText = "New style name",
            AccessibilityName = "New style name",
            MaxLength = AauCardMetadata.MaximumStyleNameLength,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        fields.AddChild(name);
        var errorLabel = Text(fields, "");
        errorLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        errorLabel.Hide();
        var add = dialog.GetOkButton();
        add.Disabled = true;
        dialog.Confirmed += AddStyle;
        dialog.RegisterTextEnter(name);
        dialog.Canceled += dialog.QueueFree;
        name.TextChanged += UpdateName;
        ModalDialogInput.PopupCentered(dialog, AddStyleDialogSize);
        name.GrabFocus();

        void UpdateName(string text)
        {
            add.Disabled = string.IsNullOrWhiteSpace(text);
            errorLabel.Hide();
        }

        void AddStyle()
        {
            if (add.Disabled)
                return;

            try
            {
                Change(document => document.DuplicateStyle(name.Text), rebuild: true);
                dialog.Hide();
                dialog.QueueFree();
            }
            catch (InvalidDataException error)
            {
                errorLabel.Text = error.Message;
                errorLabel.Show();
                name.GrabFocus();
            }
        }
    }
}
