using Godot;

public partial class CreatorScreen
{
    private const int MaximumOverridePathCharacters = 8192;

    private void BuildAssetOverrides()
    {
        var embed = new CheckBox
        {
            Name = "EmbedCharacterAssets",
            Text = "Embed character assets",
            ButtonPressed = Document.EmbedCharacterAssets,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(embed);
        embed.Toggled += enabled => Change(
            document => document.EmbedCharacterAssets = enabled);
        GroupTitle("File overrides");
        var rows = new VBoxContainer
        {
            Name = "FileOverrideRows"
        };
        rows.AddThemeConstantOverride("separation", PropertiesSeparation);
        _properties.AddChild(rows);
        BuildFileOverrideRows(rows);
        var add = new Button
        {
            Name = "AddFileOverride",
            Text = "Add override",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        _properties.AddChild(add);
        add.Pressed += () =>
        {
            Change(
                document =>
                {
                    var appearance = document.Appearance ?? new CharacterAppearanceSettings();
                    CharacterFileOverride[] current = appearance.FileOverrides ?? [];
                    document.Appearance = appearance with
                    {
                        FileOverrides = [.. current, new("", "")]
                    };
                });
            BuildFileOverrideRows(rows);
        };
    }

    private void BuildFileOverrideRows(VBoxContainer rows)
    {
        foreach (var child in rows.GetChildren())
        {
            rows.RemoveChild(child);
            child.QueueFree();
        }

        CharacterFileOverride[] rules = Document.Appearance?.FileOverrides ?? [];
        for (int index = 0; index < rules.Length; index++)
        {
            var rule = rules[index];
            BuildFileOverrideRow(rows, index, rule);
        }
    }

    private void BuildFileOverrideRow(VBoxContainer rows, int index, CharacterFileOverride rule)
    {
        var document = Document;
        var currentRule = rule;
        var row = new VBoxContainer
        {
            Name = $"Override{index}"
        };
        row.AddThemeConstantOverride("separation", PropertiesSeparation);
        rows.AddChild(row);
        Text(row, $"Override #{index + 1}");
        var paths = new HBoxContainer
        {
            Name = "Paths"
        };
        paths.AddThemeConstantOverride("separation", PropertiesSeparation);
        row.AddChild(paths);
        var inputColumn = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        paths.AddChild(inputColumn);
        Text(inputColumn, "Input path");
        var input = OverridePathEdit("InputPath", currentRule.InputPath, "Original file");
        inputColumn.AddChild(input);
        var outputColumn = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        paths.AddChild(outputColumn);
        Text(outputColumn, "Output path");
        var output = OverridePathEdit("OutputPath", currentRule.OutputPath, "Override file");
        outputColumn.AddChild(output);
        var remove = new Button
        {
            Name = "RemoveOverride",
            Text = "Remove",
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkEnd
        };
        paths.AddChild(remove);

        void Commit()
        {
            var current = Document.Appearance?.FileOverrides;
            // Undo and row removal can retire controls before their focus-exit signal arrives.
            if (!ReferenceEquals(Document, document) || current is null || index >= current.Length || !ReferenceEquals(current[index], currentRule))
            {
                return;
            }
            var next = new CharacterFileOverride(input.Text, output.Text);
            if (next == currentRule)
            {
                return;
            }

            Change(
                changed =>
                {
                    var updated = current.ToArray();
                    updated[index] = next;
                    changed.Appearance = changed.Appearance! with
                    {
                        FileOverrides = updated
                    };
                });
            currentRule = next;
        }

        input.TextSubmitted += _ => Commit();
        input.FocusExited += Commit;
        output.TextSubmitted += _ => Commit();
        output.FocusExited += Commit;
        remove.Pressed += () =>
        {
            Change(
                changed =>
                {
                    var appearance = changed.Appearance!;
                    var updated = appearance.FileOverrides!.Where(
                        (_, rowIndex) => rowIndex != index).ToArray();
                    changed.Appearance = appearance with
                    {
                        FileOverrides = updated.Length == 0 ? null : updated
                    };
                });
            BuildFileOverrideRows(rows);
        };
    }

    private static LineEdit OverridePathEdit(string name, string value, string placeholder)
    {
        return new LineEdit
        {
            Name = name,
            Text = value,
            PlaceholderText = placeholder,
            MaxLength = MaximumOverridePathCharacters,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
    }
}
