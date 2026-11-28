using AAReborn.Formats.AA2U;
using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int MaximumOverridePathCharacters = 8192;

    private void BuildOverrides()
    {
        switch (Section)
        {
            case CreatorSection.Sliders:
                BuildSliders();
                break;
            case CreatorSection.FileOverrides:
                BuildAssetOverrides();
                break;
            case CreatorSection.Styles:
                BuildStyles();
                break;
            case CreatorSection.Modules:
                BuildModules();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(Section));
        }
    }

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

        if (Document.StyleCount > 1)
            Hint($"Rules for {Document.StyleName(Document.StyleIndex)}");

        var rules = Document.AauFileRules();
        foreach (var kind in Enum.GetValues<AauFileOverrideKind>())
        {
            string title = kind switch
            {
                AauFileOverrideKind.ArchiveReplacement => "Archive replacements",
                AauFileOverrideKind.TextureReplacement => "Texture replacements",
                AauFileOverrideKind.ObjectReplacement => "Object replacements",
                AauFileOverrideKind.ArchiveRedirect => "Archive redirects",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            Text(_properties, title);
            var group = new VBoxContainer();
            group.AddThemeConstantOverride("separation", PropertiesSeparation);
            _properties.AddChild(group);
            var selected = rules.Where(
                rule => rule.Kind == kind).ToList();
            BuildAauFileRules(group, kind, selected);
        }
        if (Document.Appearance?.FileOverrides is { Length: > 0 })
        {
            GroupTitle("AAReborn file overrides");
            var rows = new VBoxContainer { Name = "FileOverrideRows" };
            rows.AddThemeConstantOverride("separation", PropertiesSeparation);
            _properties.AddChild(rows);
            BuildFileOverrideRows(rows);
        }
    }

    private void BuildAauFileRules(VBoxContainer group, AauFileOverrideKind kind, List<AauFileOverride> rules)
    {
        foreach (var child in group.GetChildren())
        {
            group.RemoveChild(child);
            child.QueueFree();
        }
        for (int index = 0; index < rules.Count; index++)
            BuildAauFileRuleRow(group, kind, rules, index);

        var add = new Button
        {
            Text = "Add override",
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin
        };
        group.AddChild(add);
        add.Pressed += () =>
        {
            rules.Add(new AauFileOverride(kind, "", ""));
            Change(
                document => document.UpdateAauFileRules(kind, rules));
            BuildAauFileRules(group, kind, rules);
        };
    }

    private void BuildAauFileRuleRow(
        VBoxContainer group,
        AauFileOverrideKind kind,
        List<AauFileOverride> rules,
        int index)
    {
        var document = Document;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", PropertiesSeparation);
        group.AddChild(row);
        var rule = rules[index];
        bool archive = kind is AauFileOverrideKind.ArchiveReplacement or AauFileOverrideKind.ArchiveRedirect;
        string sourceHint = archive ? "Archive/member" : "Original name";
        string targetHint = kind == AauFileOverrideKind.ArchiveRedirect ? "Target archive/member" : "Override file";
        var input = OverridePathEdit("Input", rule.InputPath, sourceHint);
        input.AccessibilityName = sourceHint;
        input.TooltipText = rule.InputPath;
        row.AddChild(input);
        var output = OverridePathEdit("Output", rule.OutputPath, targetHint);
        output.AccessibilityName = targetHint;
        output.TooltipText = rule.OutputPath;
        row.AddChild(output);
        var remove = new Button
        {
            Text = "Remove",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        row.AddChild(remove);

        void Commit()
        {
            if (!ReferenceEquals(Document, document) || !_properties.IsAncestorOf(row))
                return;

            string target = output.Text.Trim();
            if (kind != AauFileOverrideKind.ArchiveRedirect && target.Length > 0)
            {
                try
                {
                    string assetPath = "override/" + target;
                    AauCardMetadata.NormalizeAssetPath(assetPath);
                    target = target.Replace('/', '\\');
                }
                catch (InvalidDataException error)
                {
                    _status.Text = error.Message;
                    return;
                }
            }

            var updated = rule with
            {
                InputPath = input.Text.Trim(),
                OutputPath = target
            };
            if (updated == rule)
                return;

            rules[index] = updated;
            Change(
                changed => changed.UpdateAauFileRules(kind, rules));
            rule = updated;
            input.TooltipText = rule.InputPath;
            output.TooltipText = rule.OutputPath;
        }

        input.TextSubmitted += _ => Commit();
        input.FocusExited += Commit;
        output.TextSubmitted += _ => Commit();
        output.FocusExited += Commit;
        remove.Pressed += () =>
        {
            rules.RemoveAt(index);
            Change(
                changed => changed.UpdateAauFileRules(kind, rules));
            BuildAauFileRules(group, kind, rules);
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
        for (int ruleIndex = 0; ruleIndex < rules.Length; ruleIndex++)
        {
            var rule = rules[ruleIndex];
            BuildFileOverrideRow(rows, ruleIndex, rule);
        }
    }

    private void BuildFileOverrideRow(VBoxContainer rows, int ruleIndex, CharacterFileOverride rule)
    {
        var document = Document;
        var currentRule = rule;
        var overrideRow = new VBoxContainer
        {
            Name = $"Override{ruleIndex}"
        };
        overrideRow.AddThemeConstantOverride("separation", PropertiesSeparation);
        rows.AddChild(overrideRow);
        Text(overrideRow, $"Override #{ruleIndex + 1}");
        var paths = new HBoxContainer
        {
            Name = "Paths"
        };
        paths.AddThemeConstantOverride("separation", PropertiesSeparation);
        overrideRow.AddChild(paths);
        var inputColumn = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        paths.AddChild(inputColumn);
        Text(inputColumn, "Input path");
        var inputPathEdit = OverridePathEdit("InputPath", currentRule.InputPath, "Original file");
        inputColumn.AddChild(inputPathEdit);
        var outputColumn = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        paths.AddChild(outputColumn);
        Text(outputColumn, "Output path");
        var outputPathEdit = OverridePathEdit("OutputPath", currentRule.OutputPath, "Override file");
        outputColumn.AddChild(outputPathEdit);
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
            var currentOverrides = Document.Appearance?.FileOverrides;
            // Undo and row removal can retire controls before their focus-exit signal arrives.
            if (!ReferenceEquals(Document, document) || currentOverrides is null || ruleIndex >= currentOverrides.Length || !ReferenceEquals(currentOverrides[ruleIndex], currentRule))
            {
                return;
            }
            var updatedRule = new CharacterFileOverride(inputPathEdit.Text, outputPathEdit.Text);
            if (updatedRule == currentRule)
            {
                return;
            }

            Change(
                changed =>
                {
                    var updated = currentOverrides.ToArray();
                    updated[ruleIndex] = updatedRule;
                    changed.Appearance = changed.Appearance! with
                    {
                        FileOverrides = updated
                    };
                });
            currentRule = updatedRule;
        }

        inputPathEdit.TextSubmitted += _ => Commit();
        inputPathEdit.FocusExited += Commit;
        outputPathEdit.TextSubmitted += _ => Commit();
        outputPathEdit.FocusExited += Commit;
        remove.Pressed += () =>
        {
            Change(
                changed =>
                {
                    var appearance = changed.Appearance!;
                    var updated = appearance.FileOverrides!.Where(
                        (_, rowIndex) => rowIndex != ruleIndex).ToArray();
                    changed.Appearance = appearance with
                    {
                        FileOverrides = updated.Length == 0 ? null : updated
                    };
                });
            BuildFileOverrideRows(rows);
        };
    }

    private static LineEdit OverridePathEdit(string name, string pathText, string placeholder)
    {
        return new LineEdit
        {
            Name = name,
            Text = pathText,
            PlaceholderText = placeholder,
            MaxLength = MaximumOverridePathCharacters,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
    }
}
