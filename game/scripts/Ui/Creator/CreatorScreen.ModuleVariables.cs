using System.Globalization;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int ModuleVariablesWidth = 378;
    private const int ModuleStringHeight = 44;
    private static readonly Color ModuleVariableError = new("ffaca6");

    private sealed record ModuleVariablesEditor(PanelContainer Panel, ScrollContainer Scroll, VBoxContainer Fields, ItemList Attached)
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
        var header = new HBoxContainer();
        content.AddChild(header);
        var title = new Label
        {
            Text = module.Name,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        header.AddChild(title);
        var close = new Button { Text = "×", AccessibilityName = "Close module variables" };
        close.Pressed += () => CloseModuleVariables(true);
        header.AddChild(close);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        content.AddChild(scroll);
        var fields = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        fields.AddThemeConstantOverride("separation", PropertiesSeparation);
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
            return global.Type is AauValueType.Integer or AauValueType.Float or AauValueType.Boolean or AauValueType.String;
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
                    _history.Change(document => document.SetAauGlobals(edits));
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

    private void AddModuleVariableField(VBoxContainer fields, AauGlobal global, Action onChanged)
    {
        string original = Convert.ToString(global.Current.Literal, CultureInfo.CurrentCulture) ?? "";
        string initial = _moduleVariableDrafts.GetValueOrDefault(global.Name, original);
        var label = new Label
        {
            Text = global.Name,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        if (global.Type == AauValueType.Boolean)
        {
            var booleanRow = new HBoxContainer();
            fields.AddChild(booleanRow);
            booleanRow.AddChild(label);
            var checkbox = new CheckBox
            {
                AccessibilityName = global.Name,
                ButtonPressed = bool.TryParse(initial, out bool enabled) && enabled
            };
            checkbox.Toggled += Toggle;
            booleanRow.AddChild(checkbox);

            return;
        }

        var row = new VBoxContainer();
        fields.AddChild(row);
        row.AddChild(label);
        if (global.Type == AauValueType.String)
        {
            var text = new TextEdit
            {
                Text = initial,
                AccessibilityName = global.Name,
                CustomMinimumSize = new(0, ModuleStringHeight),
                WrapMode = TextEdit.LineWrappingMode.Boundary,
                TabInputMode = false
            };
            row.AddChild(text);
            string displayed = text.Text;
            text.TextChanged += OnTextChanged;

            return;

            void OnTextChanged()
            {
                RecordDraft(text.Text == displayed ? initial : text.Text);
            }
        }

        var input = new LineEdit
        {
            Text = initial,
            AccessibilityName = global.Name,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        row.AddChild(input);
        var error = new Label
        {
            Text = global.Type == AauValueType.Integer ? "Enter a whole number in the 32-bit range." : "Enter a finite number.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        error.AddThemeColorOverride("font_color", ModuleVariableError);
        row.AddChild(error);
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

    private static AauValue? ParseModuleVariable(AauValueType type, string text)
    {
        switch (type)
        {
            case AauValueType.Boolean:
                return new AauValue(bool.Parse(text));
            case AauValueType.String:
                return new AauValue(text);
            case AauValueType.Integer:
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int integer))
                    return new AauValue(integer);

                return null;
            case AauValueType.Float:
                if ((float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out float amount) ||
                    float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) && float.IsFinite(amount))
                    return new AauValue(amount);

                return null;
            case AauValueType.Invalid:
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
