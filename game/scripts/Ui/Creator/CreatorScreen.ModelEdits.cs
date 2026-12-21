using System.Globalization;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int ModelRuleRowHeight = 37;
    private const int VisibleModelRuleRows = 4;
    private const int RuleNumberMinimumCharacters = 2;
    private const string ModelRuleAxes = "XYZ";
    private Action? _bindModelRuleTools;
    private Action? _clearModelRuleTools;
    private bool _mirrorModelRule;
    private ModelRuleTool _modelRuleTool;
    private int _selectedModelRule;

    private void ResetModelRuleSelection()
    {
        ClearModelRuleTools();
        _selectedModelRule = 0;
        _mirrorModelRule = false;
    }

    private void ClearModelRuleTools()
    {
        _preview.FinishRuleDrag();
        _clearModelRuleTools?.Invoke();
        _clearModelRuleTools = null;
        _bindModelRuleTools = null;
        _preview.ConfigureRuleGizmo(null, _modelRuleTool);
    }

    private void CommitModelRule(int index, AauModelRule? rule)
    {
        _history.EndGesture();

        try
        {
            Change(Store, true);
        }
        catch (InvalidDataException error)
        {
            ShowError(error.Message);
        }

        void Store(CreatorDocument document)
        {
            _selectedModelRule = document.EditModelRule(index, rule);
        }
    }

    private void BuildModelEdits()
    {
        AauModelRule[] rules = Document.ModelRules().ToArray();
        var heading = new HBoxContainer();
        _properties.AddChild(heading);

        string count = rules.Length switch
        {
            0 => "No rules",
            1 => "1 rule",
            _ => $"{rules.Length} rules"
        };

        Label caption = Text(heading, count);
        caption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        caption.VerticalAlignment = VerticalAlignment.Center;

        var add = new Button
        {
            Text = "Add rule",
            ToggleMode = true
        };

        heading.AddChild(add);
        add.Pressed += () => OpenModelRuleTarget(-1, null, add);

        if (rules.Length == 0)
            return;

        var list = new Tree
        {
            Name = "ModelRuleList",
            AccessibilityName = "Model rules in application order",
            HideRoot = true,
            HideFolding = true,
            ScrollHorizontalEnabled = false,
            CustomMinimumSize = new Vector2(0, ModelRuleRowHeight * Math.Min(VisibleModelRuleRows, rules.Length) + PanelVerticalMargin * 2)
        };

        _properties.AddChild(list);
        TreeItem root = list.CreateItem();
        var ruleRows = new List<TreeItem>(rules.Length);
        _selectedModelRule = Math.Clamp(_selectedModelRule, 0, rules.Length - 1);
        TreeItem selected = null!;

        for (var index = 0; index < rules.Length; index++)
        {
            TreeItem item = AddRuleRow(index);
            DisplayModelRule(item, rules[index]);

            if (index == _selectedModelRule)
            {
                selected = item;
                item.Select(0);
            }
        }

        list.ScrollToItem(selected);
        _properties.AddChild(new HSeparator());
        var editor = new VBoxContainer();
        _properties.AddChild(editor);

        var actions = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End
        };

        _properties.AddChild(actions);

        var target = new Button
        {
            Text = "Change target",
            ToggleMode = true
        };

        actions.AddChild(target);
        target.Pressed += () => OpenModelRuleTarget(_selectedModelRule, rules[_selectedModelRule], target);

        var remove = new Button
        {
            Text = "Remove",
            AccessibilityName = "Remove selected rule"
        };

        actions.AddChild(remove);
        remove.Pressed += () => CommitModelRule(_selectedModelRule, null);
        PopulateEditor();
        list.ItemSelected += PopulateEditor;

        TreeItem AddRuleRow(int index)
        {
            TreeItem item = list.CreateItem(root);
            ruleRows.Add(item);
            item.SetMetadata(0, index);
            item.SetTextOverrunBehavior(0, TextServer.OverrunBehavior.TrimEllipsis);

            return item;
        }

        void PopulateEditor()
        {
            ClearModelRuleTools();
            _history.EndGesture();

            foreach (Node child in editor.GetChildren())
            {
                editor.RemoveChild(child);
                child.QueueFree();
            }

            TreeItem row = list.GetSelected();
            int index = row.GetMetadata(0).AsInt32();
            _selectedModelRule = index;
            BuildModelRuleFields(editor, rules[index], Changed);

            void Changed(AauModelRule updated, AauCardMetadata.CounterpartChange? mirrored)
            {
                rules[index] = updated;
                DisplayModelRule(row, updated);

                if (mirrored is not { } change || change.Index == index)
                    return;

                if (change.Inserted)
                {
                    int length = rules.Length;
                    Array.Resize(ref rules, length + 1);
                    Array.Copy(rules, change.Index, rules, change.Index + 1, length - change.Index);
                    AddRuleRow(length);

                    for (int shifted = change.Index + 1; shifted < rules.Length; shifted++)
                        DisplayModelRule(ruleRows[shifted], rules[shifted]);

                    caption.Text = $"{rules.Length} rules";
                    list.CustomMinimumSize = new Vector2(0, ModelRuleRowHeight * Math.Min(VisibleModelRuleRows, rules.Length) + PanelVerticalMargin * 2);
                }

                rules[change.Index] = change.Rule;
                DisplayModelRule(ruleRows[change.Index], change.Rule);
            }
        }
    }

    private static void DisplayModelRule(TreeItem row, AauModelRule rule)
    {
        string target = rule.Material.Length > 0 ? rule.Material : rule.Frame.Length > 0 ? CreatorPoserNames.Find(rule.Frame) ?? rule.Frame : rule.Model.Length > 0 ? rule.Model : "All materials";
        var summary = new StringBuilder();

        switch (rule.Kind)
        {
            case AauModelRuleKind.Frame:
            case AauModelRuleKind.Bone:
                AppendAxes(RuleVector.Scale, rule.Transform.Scale);
                AppendAxes(RuleVector.Rotation, rule.Transform.Rotation);
                AppendAxes(RuleVector.Position, rule.Transform.Translation);

                if (summary.Length == 0)
                    summary.Append("Default transform");

                break;
            case AauModelRuleKind.Outline:
                summary.Append($"#{rule.Color.ToHtml(false)} · Thickness {rule.Thickness:G5}");

                break;
            case AauModelRuleKind.Shadow:
                summary.Append($"#{rule.Color.ToHtml(false)} · Alpha {rule.Color.A:G5}");

                if (rule.Displacement is { } displacement)
                    summary.Append($" · Displacement {displacement:G5}");

                if (rule.Blur is { } blur)
                    summary.Append($" · Blur {blur:G5}");

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(rule));
        }

        row.SetText(0, $"{target} · {rule.Kind}\n{summary}");
        var selector = $"{(rule.Model.Length == 0 ? "*" : rule.Model)} / {(rule.Frame.Length == 0 ? "*" : rule.Frame)}";

        if (rule.Kind is AauModelRuleKind.Outline or AauModelRuleKind.Shadow)
            selector += $" / {(rule.Material.Length == 0 ? "*" : rule.Material)}";

        row.SetTooltipText(0, $"{rule.Kind}\n{selector}\n{summary}");

        void AppendAxes(RuleVector channel, Vector3 native)
        {
            for (var axis = 0; axis < ModelRuleAxes.Length; axis++)
            {
                if (native[axis] == 0)
                    continue;

                if (summary.Length > 0)
                    summary.Append(" · ");

                summary.Append($"{channel} {ModelRuleAxes[axis]} {ShownAxis(channel, native[axis]):G5}");

                if (channel == RuleVector.Rotation)
                    summary.Append('°');
            }
        }
    }

    private void BuildModelRuleFields(VBoxContainer editor, AauModelRule current, Action<AauModelRule, AauCardMetadata.CounterpartChange?> changed)
    {
        int index = _selectedModelRule;
        string? counterpart = null;

        if (current.Kind is AauModelRuleKind.Frame or AauModelRuleKind.Bone)
        {
            var tools = new HBoxContainer();
            editor.AddChild(tools);
            var modes = new ButtonGroup();

            foreach (ModelRuleTool tool in Enum.GetValues<ModelRuleTool>())
            {
                var button = new Button
                {
                    Text = tool.ToString(),
                    ButtonGroup = modes,
                    ToggleMode = true,
                    ButtonPressed = tool == _modelRuleTool,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };

                tools.AddChild(button);
                button.Pressed += SelectTool;

                void SelectTool()
                {
                    _modelRuleTool = tool;
                    _preview.ConfigureRuleGizmo(current, tool);
                }
            }

            var mirror = new CheckBox
            {
                Text = "Symmetry"
            };

            editor.AddChild(mirror);
            mirror.Toggled += enabled => _mirrorModelRule = enabled;
            var inputs = new LineEdit[3, ModelRuleAxes.Length];
            AauSrt dragStart = default;
            AauSrt dragPreview = default;
            var displayedPair = false;
            AauSrt displayedTransform = default;
            _bindModelRuleTools = BindTools;
            _clearModelRuleTools = DisconnectTools;
            _preview.RuleDragStarted += BeginDrag;
            _preview.RuleDragged += Drag;
            _preview.RuleDragEnded += EndDrag;
            BindTools();

            var grid = new GridContainer
            {
                Columns = ModelRuleAxes.Length + 1
            };

            editor.AddChild(grid);
            grid.AddChild(new Control());

            foreach (char axis in ModelRuleAxes)
                Text(grid, axis.ToString()).HorizontalAlignment = HorizontalAlignment.Center;

            AddAxes(RuleVector.Scale, current.Transform.Scale);
            AddAxes(RuleVector.Rotation, current.Transform.Rotation);
            AddAxes(RuleVector.Position, current.Transform.Translation);

            return;

            void BindTools()
            {
                bool available = _preview.ConfigureRuleGizmo(current, _modelRuleTool);

                foreach (BaseButton button in modes.GetButtons())
                    button.Disabled = !available;

                counterpart = CreatorModelSymmetry.FindCounterpart(current, _preview.ModelRuleTargets());
                mirror.Disabled = counterpart is null;
                mirror.SetPressedNoSignal(counterpart is not null && _mirrorModelRule);
                mirror.TooltipText = counterpart is null ? "No matching opposite target" : $"Mirror edits to {CreatorPoserNames.Find(counterpart) ?? counterpart}";
            }

            void DisconnectTools()
            {
                _preview.RuleDragStarted -= BeginDrag;
                _preview.RuleDragged -= Drag;
                _preview.RuleDragEnded -= EndDrag;
            }

            void BeginDrag()
            {
                GetViewport().GuiReleaseFocus();
                displayedPair = false;
                dragStart = current.Transform;
                dragPreview = dragStart;

                if (_mirrorModelRule && counterpart is not null)
                    _preview.SetMirrorDragTarget(current, counterpart, RenderMirroredPair);
            }

            CreatorRuleTarget? RenderMirroredPair()
            {
                if (displayedPair && displayedTransform == dragPreview && _renderedDocument is null)
                    return _preview.ResolveRuleTarget(current with
                    {
                        Transform = dragPreview
                    });

                CreatorDocument previewDocument = Document.Clone();

                AauModelRule updated = current with
                {
                    Transform = dragPreview
                };

                try
                {
                    previewDocument.EditModelTransform(index, updated, counterpart);
                }
                catch (InvalidDataException)
                {
                    // An out-of-range pair keeps the last valid preview until the gesture ends.
                    return _preview.ResolveRuleTarget(current);
                }

                _previewMember = previewDocument.ToMember();
                DisplayCreatorMember(_previewMember, false);
                displayedPair = true;
                displayedTransform = dragPreview;
                _renderedDocument = null;

                return _preview.ResolveRuleTarget(updated);
            }

            void Drag(Vector3 delta)
            {
                RuleVector channel = _modelRuleTool switch
                {
                    ModelRuleTool.Move => RuleVector.Position,
                    ModelRuleTool.Rotate => RuleVector.Rotation,
                    ModelRuleTool.Scale => RuleVector.Scale,
                    _ => throw new ArgumentOutOfRangeException(nameof(_modelRuleTool))
                };

                Vector3 vector = RuleComponents(dragStart, channel) + delta;

                if (!vector.IsFinite())
                    return;

                dragPreview = SetRuleComponents(dragStart, channel, vector);

                for (var axis = 0; axis < ModelRuleAxes.Length; axis++)
                    inputs[(int)channel, axis].Text = AxisText(channel, vector[axis]);
            }

            void EndDrag()
            {
                if (dragPreview == dragStart)
                {
                    if (_renderedDocument is null)
                        RefreshPreview(false);

                    return;
                }

                if (!Store(current with
                {
                    Transform = dragPreview
                }, false))
                {
                    if (_renderedDocument is null)
                        RefreshPreview(false);

                    BuildProperties();

                    return;
                }

                _refreshDelay = -1;

                if (_renderedDocument is null && displayedPair && displayedTransform == dragPreview && _preview.PreviewAvailable && _renderedUseCase == _useCase && _renderedClothingState == _clothingState && _renderedOutdoorShoes == _previewOutdoorShoes)
                {
                    _renderedDocument = Document.Clone();
                    _bindModelRuleTools?.Invoke();
                    RefreshPreviewPoseControls();
                }
                else
                {
                    RefreshPreview(false);
                }

                displayedPair = false;
            }

            void AddAxes(RuleVector channel, Vector3 native)
            {
                Text(grid, channel == RuleVector.Rotation ? "Rotation °" : channel.ToString());

                for (var axis = 0; axis < ModelRuleAxes.Length; axis++)
                {
                    int component = axis;
                    inputs[(int)channel, axis] = ModelRuleNumber(grid, $"{channel} {ModelRuleAxes[axis]}", AxisText(channel, native[axis]), StoreAxis);

                    bool StoreAxis(double amount)
                    {
                        float stored = StoredAxis(channel, amount);

                        if (!float.IsFinite(stored))
                            return false;

                        Vector3 vector = RuleComponents(current.Transform, channel);
                        vector[component] = stored;

                        return Store(current with
                        {
                            Transform = SetRuleComponents(current.Transform, channel, vector)
                        }, true);
                    }
                }
            }
        }

        ColorControl("Model rule color", current.Color.ToArgb32(), ChangeColor, editor);

        if (current.Kind == AauModelRuleKind.Outline)
        {
            NumberRow("Thickness", current.Thickness, SetThickness);

            return;
        }

        NumberRow("Alpha", current.Color.A, SetAlpha);
        OptionalRuleNumber displacementRow = OptionalRow("Displacement", current.Displacement, SetDisplacement);
        OptionalRuleNumber blurRow = OptionalRow("Blur", current.Blur, SetBlur);
        displacementRow.Check.Toggled += ToggleDisplacement;
        blurRow.Check.Toggled += ToggleBlur;
        SyncOptional();

        bool Store(AauModelRule updated, bool numeric)
        {
            if (updated == current)
                return true;

            AauCardMetadata.CounterpartChange? mirrored = null;

            if (numeric)
                _history.BeginGesture();

            try
            {
                if (updated.Kind is AauModelRuleKind.Frame or AauModelRuleKind.Bone)
                    Change(document => mirrored = document.EditModelTransform(index, updated, _mirrorModelRule ? counterpart : null));
                else
                    Change(document => document.EditModelRule(index, updated));
            }
            catch (InvalidDataException error)
            {
                EndContinuousEdit();
                ShowError(error.Message);

                return false;
            }

            current = updated;
            changed(updated, mirrored);

            return true;
        }

        void ChangeColor(uint rgb)
        {
            Color color = CharacterModel.ReadAppearanceColor(rgb);
            color.A = current.Color.A;

            Store(current with
            {
                Color = color
            }, false);
        }

        bool SetThickness(double thickness) => float.IsFinite((float)thickness) &&
            Store(current with
            {
                Thickness = (float)thickness
            }, true);

        bool SetAlpha(double alpha)
        {
            Color color = current.Color;
            color.A = (float)alpha;

            return float.IsFinite(color.A) &&
                Store(current with
                {
                    Color = color
                }, true);
        }

        bool SetDisplacement(double displacement) => float.IsFinite((float)displacement) &&
            Store(current with
            {
                Displacement = (float)displacement
            }, true);

        bool SetBlur(double blur) => float.IsFinite((float)blur) &&
            Store(current with
            {
                Blur = (float)blur
            }, true);

        void NumberRow(string label, float amount, Func<double, bool> write)
        {
            var row = new HBoxContainer();
            editor.AddChild(row);
            Text(row, label).SizeFlagsHorizontal = SizeFlags.ExpandFill;
            ModelRuleNumber(row, label, amount.ToString(CultureInfo.CurrentCulture), write);
        }

        OptionalRuleNumber OptionalRow(string label, float? amount, Func<double, bool> write)
        {
            var row = new HBoxContainer();
            editor.AddChild(row);

            var check = new CheckBox
            {
                Text = label,
                AccessibilityName = $"Override {label.ToLowerInvariant()}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            row.AddChild(check);
            LineEdit input = ModelRuleNumber(row, label, amount?.ToString(CultureInfo.CurrentCulture) ?? "", write);
            input.PlaceholderText = "Inherit";

            return new OptionalRuleNumber(check, input);
        }

        void ToggleDisplacement(bool enabled)
        {
            Store(current with
            {
                Displacement = enabled ? 0f : null,
                Blur = enabled ? current.Blur : null
            }, false);

            SyncOptional();
        }

        void ToggleBlur(bool enabled)
        {
            Store(current with
            {
                Blur = enabled ? 0f : null
            }, false);

            SyncOptional();
        }

        void SyncOptional()
        {
            displacementRow.Check.SetPressedNoSignal(current.Displacement.HasValue);
            displacementRow.Input.Editable = current.Displacement.HasValue;
            displacementRow.Input.Text = current.Displacement?.ToString(CultureInfo.CurrentCulture) ?? "";
            blurRow.Check.Disabled = !current.Displacement.HasValue;
            blurRow.Check.SetPressedNoSignal(current.Blur.HasValue);
            blurRow.Input.Editable = current.Blur.HasValue;
            blurRow.Input.Text = current.Blur?.ToString(CultureInfo.CurrentCulture) ?? "";
        }
    }

    private static Vector3 RuleComponents(AauSrt transform, RuleVector channel)
    {
        return channel switch
        {
            RuleVector.Scale => transform.Scale,
            RuleVector.Rotation => transform.Rotation,
            RuleVector.Position => transform.Translation,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private static AauSrt SetRuleComponents(AauSrt transform, RuleVector channel, Vector3 vector)
    {
        return channel switch
        {
            RuleVector.Scale => transform with
            {
                Scale = vector
            },
            RuleVector.Rotation => transform with
            {
                Rotation = vector
            },
            RuleVector.Position => transform with
            {
                Translation = vector
            },
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private LineEdit ModelRuleNumber(Control parent, string label, string initial, Func<double, bool> store)
    {
        var number = new LineEdit
        {
            AccessibilityName = label,
            Text = initial,
            TooltipText = label,
            Alignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        number.AddThemeConstantOverride("minimum_character_width", RuleNumberMinimumCharacters);
        parent.AddChild(number);
        string accepted = initial;
        number.FocusEntered += BeginNumber;
        number.TextChanged += EditNumber;
        number.FocusExited += FinishNumber;
        number.TextSubmitted += _ => number.ReleaseFocus();

        void BeginNumber()
        {
            accepted = number.Text;
        }

        void EditNumber(string entry)
        {
            if ((!double.TryParse(entry, NumberStyles.Float, CultureInfo.CurrentCulture, out double amount) && !double.TryParse(entry, NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) || !double.IsFinite(amount) || !store(amount))
            {
                number.Modulate = ModuleVariableError;
                number.TooltipText = "Enter a finite number in the supported range.";

                return;
            }

            number.Modulate = Colors.White;
            number.TooltipText = label;
            accepted = entry;
        }

        void FinishNumber()
        {
            number.Text = accepted;
            number.Modulate = Colors.White;
            number.TooltipText = label;
            EndContinuousEdit();
        }

        return number;
    }

    private static string AxisText(RuleVector channel, float native)
    {
        double shown = ShownAxis(channel, native);
        CultureInfo culture = CultureInfo.CurrentCulture;
        var compact = ((float)shown).ToString(culture);

        if (StoredAxis(channel, double.Parse(compact, culture)) == native)
            return compact;

        return shown.ToString(culture);
    }

    private static double ShownAxis(RuleVector channel, float native)
    {
        return channel switch
        {
            RuleVector.Scale => 1d + native,
            RuleVector.Rotation => native * (180d / Math.PI),
            RuleVector.Position => native,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private static float StoredAxis(RuleVector channel, double shown)
    {
        return channel switch
        {
            RuleVector.Scale => (float)(shown - 1),
            RuleVector.Rotation => (float)(shown * (Math.PI / 180d)),
            RuleVector.Position => (float)shown,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private enum RuleVector
    {
        Scale,
        Rotation,
        Position
    }

    private readonly record struct OptionalRuleNumber(CheckBox Check, LineEdit Input);
}