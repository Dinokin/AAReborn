using AAReborn.Formats.AA2U.Cards;
using AAReborn.Ui.Editors;
using Godot;
using static AAReborn.Ui.Editors.EditorDialogs;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int StylePickerWidth = 130;
    private static readonly Vector2I AddStyleDialogSize = new(300, 0);
    private OptionButton _stylePicker = null!;

    private void BuildPreviewStylePicker(HBoxContainer footer)
    {
        _stylePicker = new OptionButton
        {
            CustomMinimumSize = new Vector2(StylePickerWidth, EditorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            AccessibilityName = "Card style",
            FitToLongestItem = false
        };

        footer.AddChild(_stylePicker);
        _stylePicker.ItemSelected += SelectCardStyle;
    }

    private void RefreshPreviewStyles()
    {
        _stylePicker.Clear();

        for (var index = 0; index < Document.StyleCount; index++)
            _stylePicker.AddItem(Document.StyleName(index), index);

        _stylePicker.Select(Document.StyleIndex);
        _stylePicker.TooltipText = _stylePicker.GetItemText(Document.StyleIndex);
        _stylePicker.Disabled = _saving || _stylePicker.ItemCount <= 1;
    }

    private void SelectCardStyle(long index)
    {
        ResetModelRuleSelection();
        Document.SelectStyle(_stylePicker.GetItemId((int)index));
        PhotoChanged();
        ReloadControls();
    }

    private void BuildStyles()
    {
        for (var index = 0; index < Document.StyleCount; index++)
            BuildStyleRow(index, Document.StyleName(index));

        var add = new Button
        {
            Text = "Add style",
            CustomMinimumSize = new Vector2(0, EditorControlHeight),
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

        LineEdit entry = OverridePathEdit("StyleName", name, "");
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
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        row.AddChild(remove);
        remove.Pressed += Remove;

        void Remove()
        {
            Change(document => document.RemoveStyle(index), true);
        }
    }

    private void OpenAddStyle()
    {
        CardSheet sheet = OpenCardSheet("Add style", AddStyleDialogSize);

        var name = new LineEdit
        {
            PlaceholderText = "New style name",
            AccessibilityName = "New style name",
            MaxLength = AauCardMetadata.MaximumStyleNameLength,
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        sheet.Content.AddChild(name);
        Button add = DialogAction(sheet, "Add style");
        add.Disabled = true;
        add.Pressed += AddStyle;
        name.TextSubmitted += _ => AddStyle();
        name.TextChanged += UpdateName;
        name.GrabFocus();

        void UpdateName(string text)
        {
            add.Disabled = string.IsNullOrWhiteSpace(text);
            sheet.Error.Hide();
        }

        void AddStyle()
        {
            if (add.Disabled)
                return;

            try
            {
                Change(document => document.DuplicateStyle(name.Text), true);
                sheet.Close();
            }
            catch (InvalidDataException error)
            {
                sheet.ShowError(error.Message);
                name.GrabFocus();
            }
        }
    }
}