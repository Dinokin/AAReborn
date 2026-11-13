using Godot;

public partial class CreatorScreen
{
    private const int PreferenceColumns = 2;

    private void BuildPreferences()
    {
        GroupTitle("Sexual Preferences");
        var grid = new GridContainer
        {
            Columns = PreferenceColumns,
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 8);
        _properties.AddChild(grid);
        foreach (var preference in CreatorPersonality.Preferences)
        {
            string key = CreatorPersonality.PreferenceKey(preference.Value);
            var button = new Button
            {
                Name = $"Preference{(int)preference.Value}",
                Text = preference.Label,
                ToggleMode = true,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                ButtonPressed = Document.Get(key) != 0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(145, 34),
            };

            void OnToggled(bool enabled)
            {
                uint value = enabled ? 1u : 0u;
                Change(
                    document => document.Set(key, value));
            }

            button.AddThemeFontSizeOverride("font_size", 12);
            button.Toggled += OnToggled;
            grid.AddChild(button);
        }

        foreach (var item in CreatorPersonality.Items)
        {
            BuildItem(item.Value, item.Label);
        }
    }

    private void BuildItem(CreatorItem item, string label)
    {
        Text(_properties, label);
        var row = new HBoxContainer();
        _properties.AddChild(row);
        var edit = new LineEdit
        {
            Name = $"{item}Item",
            Text = Document.GetItem(item),
            AccessibilityName = label,
            MaxLength = CreatorPersonality.MaximumItemCharacters,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 34),
        };
        var random = new Button
        {
            Name = $"Random{item}Item",
            Text = "Random",
            AccessibilityName = $"Random {label}",
            MouseDefaultCursorShape = CursorShape.PointingHand,
            CustomMinimumSize = new Vector2(74, 34),
        };

        void OnTextChanged(string value)
        {
            Change(
                document => document.SetItem(item, value));
        }

        void OnRandom()
        {
            try
            {
                string value = Document.CreateRandomItem(item);
                Change(
                    document => document.SetItem(item, value));
                edit.Text = value;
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
