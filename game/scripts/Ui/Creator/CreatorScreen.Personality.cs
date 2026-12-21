using AAReborn.Characters.Personalities;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int PreferenceColumns = 2;
    private const int PreferenceHorizontalSeparation = 6;
    private const int PreferenceVerticalSeparation = 8;
    private static readonly Vector2 PreferenceButtonMinimumSize = new(124, 26);
    private static readonly Vector2 ItemEditMinimumSize = new(0, 26);
    private static readonly Vector2 RandomItemMinimumSize = new(60, 26);

    private void AddPropertyDivider()
    {
        AddPropertyDivider(_properties);
    }

    private static void AddPropertyDivider(Container parent)
    {
        var divider = new HSeparator();
        divider.AddThemeConstantOverride("separation", PanelBorderWidth);
        parent.AddChild(divider);
    }

    private void BuildPreferences()
    {
        var grid = new GridContainer
        {
            Columns = PreferenceColumns
        };

        grid.AddThemeConstantOverride("h_separation", PreferenceHorizontalSeparation);
        grid.AddThemeConstantOverride("v_separation", PreferenceVerticalSeparation);
        _properties.AddChild(grid);

        foreach ((CreatorPreference Preference, string Label) preference in CreatorPersonality.Preferences)
        {
            string preferenceKey = CreatorPersonality.PreferenceKey(preference.Preference);

            var preferenceButton = new Button
            {
                Name = $"Preference{(int)preference.Preference}",
                Text = preference.Label,
                ToggleMode = true,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                ButtonPressed = Document.Get(preferenceKey) != 0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = PreferenceButtonMinimumSize
            };

            void OnToggled(bool enabled)
            {
                uint preferenceFlag = enabled ? 1u : 0u;
                Change(document => document.Set(preferenceKey, preferenceFlag));
            }

            preferenceButton.Toggled += OnToggled;
            grid.AddChild(preferenceButton);
        }

        AddPropertyDivider();

        foreach ((CreatorItem Item, string Label) item in CreatorPersonality.Items)
            BuildItem(item.Item, item.Label);
    }

    private void BuildItem(CreatorItem item, string label)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        _properties.AddChild(row);
        Label caption = Text(row, label);
        caption.CustomMinimumSize = new Vector2(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;

        var edit = new LineEdit
        {
            Name = $"{item}Item",
            Text = Document.GetItem(item),
            AccessibilityName = label,
            MaxLength = CreatorPersonality.MaximumItemCharacters,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = ItemEditMinimumSize
        };

        var random = new Button
        {
            Name = $"Random{item}Item",
            Text = "Random",
            AccessibilityName = $"Random {label}",
            MouseDefaultCursorShape = CursorShape.PointingHand,
            CustomMinimumSize = RandomItemMinimumSize
        };

        void OnTextChanged(string itemText)
        {
            Change(document => document.SetItem(item, itemText));
        }

        void OnRandom()
        {
            try
            {
                string randomItemText = Document.CreateRandomItem(item);
                Change(document => document.SetItem(item, randomItemText));
                edit.Text = randomItemText;
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                ShowError(error.Message);
            }
        }

        edit.TextChanged += OnTextChanged;
        random.Pressed += OnRandom;
        row.AddChild(edit);
        row.AddChild(random);
    }
}