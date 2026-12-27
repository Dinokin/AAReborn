using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private void OpenModelRuleTarget(int index, AauModelRule? existing, Button trigger)
    {
        if (_refreshDelay >= 0)
        {
            _refreshDelay = -1;
            RefreshPreview(false);
        }

        IReadOnlyList<CreatorModelTargets> models = _preview.ModelRuleTargets();
        VBoxContainer content = OpenCreatorPopover(trigger, new Vector2(320, 340), InspectorPopoverTop);
        bool existingMaterial = existing?.Kind is AauModelRuleKind.Outline or AauModelRuleKind.Shadow;

        var kind = new OptionButton
        {
            AccessibilityName = "Rule type",
            Disabled = existingMaterial
        };

        foreach (AauModelRuleKind option in Enum.GetValues<AauModelRuleKind>())
        {
            if (existing is not null && option != existing.Kind && (existingMaterial || option is AauModelRuleKind.Outline or AauModelRuleKind.Shadow))
                continue;

            kind.AddItem(option.ToString(), (int)option);
        }

        kind.Select(kind.GetItemIndex((int)(existing?.Kind ?? AauModelRuleKind.Frame)));
        content.AddChild(kind);

        LineEdit model = Field("Model", existing?.Model ?? "");
        LineEdit frame = Field("Frame", existing?.Frame ?? "");
        LineEdit material = Field("Material", existing?.Material ?? "");

        var suggestions = new ItemList
        {
            Name = "ModelTargetSuggestions",
            AccessibilityName = "Matching loaded targets",
            CustomMinimumSize = new Vector2(0, 110),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AllowReselect = true
        };

        content.AddChild(suggestions);
        Label empty = Text(content, "No matching loaded targets. You can enter a name directly.");
        empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        empty.Modulate = Muted;

        var accept = new Button
        {
            Text = existing is null ? "Add rule" : "Set target"
        };

        content.AddChild(accept);
        ModelTargetField active = ModelTargetField.Model;
        TargetList? lastList = null;
        string? lastQuery = null;
        var displayed = new List<TargetChoice>();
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

        AauModelRuleKind Kind() => (AauModelRuleKind)kind.GetSelectedId();

        bool IsMaterial() => Kind() is AauModelRuleKind.Outline or AauModelRuleKind.Shadow;

        LineEdit Field(string label, string current)
        {
            var row = new HBoxContainer();
            content.AddChild(row);
            Label caption = Text(row, label);
            caption.CustomMinimumSize = new Vector2(SliderLabelWidth, EditorRowHeight);
            caption.VerticalAlignment = VerticalAlignment.Center;
            LineEdit field = OverridePathEdit(label, current, "");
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
            string modelName = model.Text;
            ReadOnlySpan<char> modelStem = modelName.AsSpan();

            if (modelName.EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                modelStem = modelStem[..^3];

            string? frameName = field == ModelTargetField.Material ? ResolveFrame() : "";
            AauModelRuleKind ruleKind = Kind();
            var request = new TargetList(field, field == ModelTargetField.Model ? "" : modelName, frameName, ruleKind);

            if (lastList == request)
            {
                Filter("");

                return;
            }

            lastList = request;
            lastQuery = null;
            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (CreatorModelTargets loaded in models)
            {
                if (field == ModelTargetField.Model)
                {
                    names.Add(loaded.Model);

                    continue;
                }

                if (modelName.Length != 0 && !modelStem.SequenceEqual(loaded.Model) && modelName != loaded.Model)
                    continue;

                if (field == ModelTargetField.Frame)
                    switch (ruleKind)
                    {
                        case AauModelRuleKind.Frame:
                            names.UnionWith(loaded.Frames);

                            break;
                        case AauModelRuleKind.Bone:
                            names.UnionWith(loaded.Bones);

                            break;
                        case AauModelRuleKind.Outline:
                        case AauModelRuleKind.Shadow:
                            names.UnionWith(loaded.MaterialsByFrame.Keys);

                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(field));
                    }
                else if (frameName == "")
                    foreach (string[] materials in loaded.MaterialsByFrame.Values)
                        names.UnionWith(materials);
                else if (frameName is not null && loaded.MaterialsByFrame.TryGetValue(frameName, out string[]? materials))
                    names.UnionWith(materials);
            }

            choices = new TargetChoice[names.Count];
            var index = 0;

            foreach (string name in names)
                choices[index++] = new TargetChoice(name, field == ModelTargetField.Frame ? CreatorPoserNames.Find(name) : null);

            Array.Sort(choices, static (left, right) => string.CompareOrdinal(left.Caption, right.Caption));

            if (field == ModelTargetField.Frame)
                frameChoices = choices;

            Filter("");
        }

        void Filter(string query)
        {
            accept.Disabled = !IsMaterial() && frame.Text.Length == 0;

            if (query == lastQuery)
                return;

            lastQuery = query;
            suggestions.DeselectAll();
            var item = 0;

            foreach (TargetChoice choice in choices)
            {
                if (!choice.Caption.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (item == displayed.Count)
                {
                    suggestions.AddItem(choice.Caption);
                    displayed.Add(choice);
                }
                else if (displayed[item] == choice)
                {
                    item++;

                    continue;
                }
                else
                {
                    suggestions.SetItemText(item, choice.Caption);
                    displayed[item] = choice;
                }

                suggestions.SetItemMetadata(item, choice.Native);
                suggestions.SetItemTooltip(item, choice.Caption);
                item++;
            }

            if (displayed.Count > item)
            {
                suggestions.ItemCount = item;
                displayed.RemoveRange(item, displayed.Count - item);
            }

            empty.Visible = item == 0;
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
            var ambiguous = false;

            foreach (TargetChoice choice in frameChoices)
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

            AauModelRule rule = existing ??
                new AauModelRule(Kind(), "", "", "")
                {
                    Color = Colors.Black
                };

            string modelName = model.Text;

            if (modelName != existing?.Model && modelName.EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                modelName = modelName[..^3];

            AauModelRule updated = rule with
            {
                Kind = Kind(),
                Model = modelName,
                Frame = frameName,
                Material = IsMaterial() ? material.Text : ""
            };

            CloseCreatorPopover(false);
            CommitModelRule(index, updated);
        }
    }

    private readonly record struct TargetList(ModelTargetField Field, string Model, string? Frame, AauModelRuleKind Kind);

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
}