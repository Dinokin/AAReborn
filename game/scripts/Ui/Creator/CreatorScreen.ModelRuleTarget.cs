using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private enum ModelTargetField
    {
        Model,
        Frame,
        Material
    }

    private readonly record struct TargetChoice(string Native, string? Friendly)
    {
        internal string Caption { get; } = Friendly is null ? Native : $"{Friendly} · {Native}";
    }

    private void OpenModelRuleTarget(int index, AauModelRule? existing, Button trigger)
    {
        if (_refreshDelay >= 0)
        {
            _refreshDelay = -1;
            RefreshPreview(false);
        }

        var models = _preview.ModelRuleTargets();
        var content = OpenCreatorPopover(trigger, new Vector2(320, 340), InspectorPopoverTop);
        bool existingMaterial = existing?.Kind is AauModelRuleKind.Outline or AauModelRuleKind.Shadow;
        var kind = new OptionButton { AccessibilityName = "Rule type", Disabled = existingMaterial };
        foreach (var option in Enum.GetValues<AauModelRuleKind>())
        {
            if (existing is not null && option != existing.Kind && (existingMaterial || option is AauModelRuleKind.Outline or AauModelRuleKind.Shadow))
                continue;
            kind.AddItem(option == AauModelRuleKind.FrameAndBone ? "Frame and bone" : option.ToString(), (int)option);
        }
        kind.Select(kind.GetItemIndex((int)(existing?.Kind ?? AauModelRuleKind.Frame)));
        content.AddChild(kind);

        var model = Field("Model", existing?.Model ?? "");
        var frame = Field("Frame", existing?.Frame ?? "");
        var material = Field("Material", existing?.Material ?? "");
        var suggestions = new ItemList
        {
            Name = "ModelTargetSuggestions",
            AccessibilityName = "Matching loaded targets",
            CustomMinimumSize = new(0, 110),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AllowReselect = true
        };
        content.AddChild(suggestions);
        var empty = Text(content, "No matching loaded targets. You can enter a name directly.", ChromeControlFontSize);
        empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        empty.Modulate = Muted;
        var accept = new Button { Text = existing is null ? "Add rule" : "Set target" };
        content.AddChild(accept);
        ModelTargetField active = ModelTargetField.Model;
        TargetChoice[] choices = [];
        TargetChoice[] frameChoices = [];
        kind.ItemSelected += ChangeKind;
        model.FocusEntered += () => Browse(ModelTargetField.Model);
        frame.FocusEntered += () => Browse(ModelTargetField.Frame);
        material.FocusEntered += () => Browse(ModelTargetField.Material);
        model.TextChanged += Filter;
        frame.TextChanged += Filter;
        material.TextChanged += Filter;
        suggestions.ItemSelected += Choose;
        accept.Pressed += Store;
        ChangeKind(kind.Selected);
        model.GrabFocus();

        AauModelRuleKind Kind()
        {
            return (AauModelRuleKind)kind.GetSelectedId();
        }

        bool IsMaterial()
        {
            return Kind() is AauModelRuleKind.Outline or AauModelRuleKind.Shadow;
        }

        LineEdit Field(string label, string current)
        {
            var row = new HBoxContainer();
            content.AddChild(row);
            var caption = Text(row, label, ChromeControlFontSize);
            caption.CustomMinimumSize = new(SliderLabelWidth, CreatorRowHeight);
            caption.VerticalAlignment = VerticalAlignment.Center;
            var field = OverridePathEdit(label, current, "");
            field.AccessibilityName = label;
            field.SelectAllOnFocus = true;
            row.AddChild(field);

            return field;
        }

        void ChangeKind(long selected)
        {
            bool isMaterial = IsMaterial();
            material.GetParent<Control>().Visible = isMaterial;
            model.PlaceholderText = "All models";
            frame.PlaceholderText = isMaterial ? "All frames" : "Choose or type a name";
            material.PlaceholderText = "All materials";
            string jointLabel = Kind() == AauModelRuleKind.Bone ? "Bone" : "Frame";
            frame.GetParent().GetChild<Label>(0).Text = jointLabel;
            frame.AccessibilityName = jointLabel;
            Browse(active == ModelTargetField.Material && !isMaterial ? ModelTargetField.Frame : active);
        }

        void Browse(ModelTargetField field)
        {
            active = field;
            var names = new HashSet<string>(StringComparer.Ordinal);
            string modelName = model.Text;
            var modelStem = modelName.AsSpan();
            if (modelName.EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                modelStem = modelStem[..^3];
            string? frameName = field == ModelTargetField.Material ? ResolveFrame() : "";
            var ruleKind = Kind();
            foreach (var loaded in models)
            {
                if (field == ModelTargetField.Model)
                {
                    names.Add(loaded.Model);
                    continue;
                }
                if (modelName.Length != 0 && !modelStem.SequenceEqual(loaded.Model) && modelName != loaded.Model)
                    continue;

                if (field == ModelTargetField.Frame)
                {
                    switch (ruleKind)
                    {
                        case AauModelRuleKind.Frame:
                            names.UnionWith(loaded.Frames);
                            break;
                        case AauModelRuleKind.Bone:
                            names.UnionWith(loaded.Bones);
                            break;
                        case AauModelRuleKind.FrameAndBone:
                            names.UnionWith(loaded.Frames);
                            names.UnionWith(loaded.Bones);
                            break;
                        case AauModelRuleKind.Outline:
                        case AauModelRuleKind.Shadow:
                            names.UnionWith(loaded.MaterialsByFrame.Keys);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(field));
                    }
                }
                else if (frameName == "")
                {
                    foreach (var materials in loaded.MaterialsByFrame.Values)
                        names.UnionWith(materials);
                }
                else if (frameName is not null && loaded.MaterialsByFrame.TryGetValue(frameName, out var materials))
                {
                    names.UnionWith(materials);
                }
            }
            choices = new TargetChoice[names.Count];
            int index = 0;
            foreach (string name in names)
                choices[index++] = new(name, field == ModelTargetField.Frame ? CreatorPoserNames.Find(name) : null);
            Array.Sort(choices, static (left, right) => string.CompareOrdinal(left.Caption, right.Caption));
            if (field == ModelTargetField.Frame)
                frameChoices = choices;

            Filter("");
        }

        void Filter(string query)
        {
            suggestions.Clear();
            foreach (var choice in choices)
            {
                if (!choice.Caption.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
                int item = suggestions.AddItem(choice.Caption);
                suggestions.SetItemMetadata(item, choice.Native);
                suggestions.SetItemTooltip(item, choice.Caption);
            }

            empty.Visible = suggestions.ItemCount == 0;
            accept.Disabled = !IsMaterial() && frame.Text.Length == 0;
        }

        void Choose(long selected)
        {
            string choice = suggestions.GetItemMetadata((int)selected).AsString();
            switch (active)
            {
                case ModelTargetField.Model:
                    model.Text = choice;
                    frame.GrabFocus();
                    break;
                case ModelTargetField.Frame:
                    frame.Text = choice;
                    if (IsMaterial())
                        material.GrabFocus();
                    else
                        accept.GrabFocus();
                    break;
                case ModelTargetField.Material:
                    material.Text = choice;
                    accept.GrabFocus();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(active));
            }
            accept.Disabled = !IsMaterial() && frame.Text.Length == 0;
        }

        string? ResolveFrame()
        {
            string entered = frame.Text;
            if (entered.Length == 0 || entered == existing?.Frame)
                return entered;

            string? matched = null;
            bool ambiguous = false;
            foreach (var choice in frameChoices)
            {
                if (choice.Native == entered)
                    return entered;
                if (string.Equals(choice.Friendly, entered, StringComparison.OrdinalIgnoreCase))
                {
                    ambiguous |= matched is not null;
                    matched = choice.Native;
                }
            }

            return ambiguous ? null : matched ?? entered;
        }

        void Store()
        {
            if (ResolveFrame() is not { } frameName)
            {
                frame.GrabFocus();
                Filter(frame.Text);
                return;
            }

            var rule = existing ?? new AauModelRule(Kind(), "", "", "") { Color = Colors.Black };
            string modelName = model.Text;
            if (modelName != existing?.Model && modelName.EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                modelName = modelName[..^3];
            var updated = rule with { Kind = Kind(), Model = modelName, Frame = frameName, Material = IsMaterial() ? material.Text : "" };
            CloseCreatorPopover(false);
            CommitModelRule(index, updated);
        }
    }
}
