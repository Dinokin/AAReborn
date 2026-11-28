using System.Globalization;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const float ModuleVariablesWidth = 283.5f;
    private const int ModuleStringHeight = 44;
    private static readonly Color ModuleVariableError = new("ffaca6");

    private sealed record ModuleVariablesEditor(PanelContainer Panel, ScrollContainer Scroll, GridContainer Fields, ItemList Attached)
    {
        internal int Index
        {
            get; init;
        }
    }

    private ModuleVariablesEditor? _moduleVariables;
    private readonly Dictionary<string, string> _moduleVariableDrafts = new(StringComparer.Ordinal);

    private void OpenModuleVariables(ItemList attached, int index, AauModule module, IReadOnlyList<AauGlobal> cardGlobals)
    {
        CloseModuleVariables();
        var globals = module.Globals.DistinctBy(global => global.Name, StringComparer.Ordinal).Select(CardGlobal).Where(IsEditable).ToArray();
        if (globals.Length == 0)
            return;

        var panel = new PanelContainer
        {
            Name = "ModuleVariablesFlyout",
            MouseFilter = MouseFilterEnum.Stop
        };
        panel.AddThemeStyleboxOverride("panel", Box(Surface));
        AddChild(panel);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", PropertiesSeparation);
        panel.AddChild(content);
        var title = new Label
        {
            Text = module.Name,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        content.AddChild(title);
        content.AddChild(new HSeparator());

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        content.AddChild(scroll);
        var fields = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        fields.AddThemeConstantOverride("h_separation", PropertiesSeparation);
        fields.AddThemeConstantOverride("v_separation", PropertiesSeparation);
        scroll.AddChild(fields);

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        content.AddChild(buttons);
        var cancel = new Button { Text = "Cancel", CustomMinimumSize = new(0, CreatorControlHeight) };
        cancel.Pressed += DiscardDrafts;
        buttons.AddChild(cancel);
        var apply = new Button { Text = "Apply", CustomMinimumSize = new(0, CreatorControlHeight) };
        apply.AddThemeStyleboxOverride("normal", Box(Accent.Darkened(.2f)));
        apply.Pressed += Apply;
        buttons.AddChild(apply);

        _moduleVariables = new(panel, scroll, fields, attached)
        {
            Index = index
        };
        foreach (var global in globals)
            AddModuleVariableField(fields, global, UpdateApply);

        fields.MinimumSizeChanged += QueueModuleVariablesLayout;
        UpdateApply();

        AauGlobal CardGlobal(AauGlobal declaration)
        {
            foreach (var global in cardGlobals)
                if (global.Name == declaration.Name)
                    return global;

            return declaration;
        }

        bool IsEditable(AauGlobal global)
        {
            return global.Type is AauValueKind.Integer or AauValueKind.Float or AauValueKind.Boolean or AauValueKind.String;
        }

        bool Invalid(AauGlobal global)
        {
            return _moduleVariableDrafts.TryGetValue(global.Name, out string? text) && ParseModuleVariable(global.Type, text) is null;
        }

        void UpdateApply()
        {
            apply.Disabled = globals.Any(Invalid);
            QueueModuleVariablesLayout();
        }

        void DiscardDrafts()
        {
            foreach (var global in globals)
                _moduleVariableDrafts.Remove(global.Name);

            CloseModuleVariables(true);
        }

        void Apply()
        {
            var edits = new List<AauGlobal>();
            foreach (var global in globals)
            {
                if (!_moduleVariableDrafts.TryGetValue(global.Name, out string? text))
                    continue;

                if (ParseModuleVariable(global.Type, text) is not { } parsed)
                    return;

                edits.Add(global with
                {
                    Default = parsed,
                    Current = parsed
                });
            }

            if (edits.Count > 0)
            {
                try
                {
                    _history.Change(document => document.SetModuleVariables(edits));
                    RefreshHistory();
                }
                catch (InvalidDataException error)
                {
                    ShowError(error.Message);

                    return;
                }
            }

            DiscardDrafts();
        }
    }

    private void AddModuleVariableField(GridContainer fields, AauGlobal global, Action onChanged)
    {
        // The flyout displays the stored value. The runtime resolves defaults when it attaches the module.
        string original = global.Current.Type switch
        {
            AauValueKind.Invalid => "",
            AauValueKind.Boolean => global.Current.Boolean.ToString(),
            AauValueKind.Integer => global.Current.Integer.ToString(CultureInfo.CurrentCulture),
            AauValueKind.Float => global.Current.Float.ToString(CultureInfo.CurrentCulture),
            AauValueKind.String => global.Current.String,
            _ => throw new ArgumentOutOfRangeException(nameof(global))
        };
        string initial = _moduleVariableDrafts.GetValueOrDefault(global.Name, original);
        var label = new Label
        {
            Text = $"{global.Name}:",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
            VerticalAlignment = VerticalAlignment.Center
        };
        fields.AddChild(label);
        if (global.Type == AauValueKind.Boolean)
        {
            var checkbox = new CheckBox
            {
                AccessibilityName = global.Name,
                ButtonPressed = bool.TryParse(initial, out bool enabled) && enabled,
                CustomMinimumSize = new(0, CreatorControlHeight),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkBegin
            };
            checkbox.Toggled += Toggle;
            fields.AddChild(checkbox);

            return;
        }

        if (global.Type == AauValueKind.String)
        {
            var text = new TextEdit
            {
                Text = initial,
                AccessibilityName = global.Name,
                CustomMinimumSize = new(0, ModuleStringHeight),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkBegin,
                WrapMode = TextEdit.LineWrappingMode.Boundary,
                TabInputMode = false
            };
            fields.AddChild(text);
            string displayed = text.Text;
            text.TextChanged += OnTextChanged;

            return;

            void OnTextChanged()
            {
                RecordDraft(text.Text == displayed ? initial : text.Text);
            }
        }

        var numericField = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        fields.AddChild(numericField);
        var input = new LineEdit
        {
            Text = initial,
            AccessibilityName = global.Name,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        numericField.AddChild(input);
        var error = new Label
        {
            Text = global.Type == AauValueKind.Integer ? "Enter a whole number in the 32-bit range." : "Enter a finite number.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        error.AddThemeColorOverride("font_color", ModuleVariableError);
        numericField.AddChild(error);
        ShowNumberError(_moduleVariableDrafts.ContainsKey(global.Name) && ParseModuleVariable(global.Type, initial) is null);
        input.TextChanged += OnNumberChanged;

        void Toggle(bool selected)
        {
            RecordDraft(selected.ToString());
        }

        void RecordDraft(string text)
        {
            if (ParseModuleVariable(global.Type, text) == global.Current)
                _moduleVariableDrafts.Remove(global.Name);
            else
                _moduleVariableDrafts[global.Name] = text;

            onChanged();
        }

        void OnNumberChanged(string text)
        {
            ShowNumberError(ParseModuleVariable(global.Type, text) is null);
            RecordDraft(text);
        }

        void ShowNumberError(bool invalid)
        {
            error.Visible = invalid;
            if (invalid)
                input.AddThemeStyleboxOverride("normal", Box(ModuleDetailsBackground, ModuleVariableError));
            else
                input.RemoveThemeStyleboxOverride("normal");

            input.AccessibilityDescribedByNodes = invalid ? [input.GetPathTo(error)] : [];
        }
    }

    private static AauValue? ParseModuleVariable(AauValueKind type, string text)
    {
        switch (type)
        {
            case AauValueKind.Boolean:
                return new AauValue(bool.Parse(text));
            case AauValueKind.String:
                return new AauValue(text);
            case AauValueKind.Integer:
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int integer))
                    return new AauValue(integer);

                return null;
            case AauValueKind.Float:
                if ((float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out float amount) ||
                    float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) && float.IsFinite(amount))
                    return new AauValue(amount);

                return null;
            case AauValueKind.Invalid:
            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }

    private void QueueModuleVariablesLayout()
    {
        Callable.From(LayoutModuleVariables).CallDeferred();
    }

    private void LayoutModuleVariables()
    {
        if (_moduleVariables is not { } editor)
            return;

        float width = Mathf.Min(ModuleVariablesWidth, Mathf.Max(0, _inspectorPanel.Position.X - PopoverGap - PopoverInset));
        float chromeHeight = editor.Panel.GetCombinedMinimumSize().Y - editor.Scroll.GetCombinedMinimumSize().Y;
        float menuTop = _inspectorPanel.Position.Y + _sectionTabs.Position.Y;
        float availableHeight = Mathf.Max(0, Size.Y - menuTop - PopoverInset - chromeHeight);
        editor.Scroll.CustomMinimumSize = new(0, Mathf.Min(editor.Fields.GetCombinedMinimumSize().Y, availableHeight));
        editor.Panel.Size = new(width, editor.Panel.GetCombinedMinimumSize().Y);
        editor.Panel.Position = new(_inspectorPanel.Position.X - PopoverGap - editor.Panel.Size.X, menuTop);
    }

    private void CloseModuleVariables(bool restoreFocus = false)
    {
        if (_moduleVariables is not { } editor)
            return;

        _moduleVariables = null;
        RemoveChild(editor.Panel);
        editor.Panel.QueueFree();
        if (restoreFocus)
            editor.Attached.GrabFocus();
    }

    private bool HandleModuleVariableInput(InputEvent input)
    {
        if (_moduleVariables is not { } editor)
            return false;

        if (input is InputEventKey { Keycode: Key.Escape, Pressed: true })
        {
            CloseModuleVariables(true);
            GetViewport().SetInputAsHandled();

            return true;
        }

        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle } &&
            !editor.Panel.GetGlobalRect().HasPoint(GetGlobalMousePosition()) && !_inspectorPanel.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
            CloseModuleVariables();

        var focused = GetViewport().GuiGetFocusOwner();

        return input is InputEventKey && focused is LineEdit or TextEdit && editor.Panel.IsAncestorOf(focused);
    }
}
