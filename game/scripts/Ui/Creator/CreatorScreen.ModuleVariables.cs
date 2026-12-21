using System.Globalization;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const float ModuleVariablesWidth = 283.5f;
    private const int ModuleStringHeight = 44;
    private static readonly Color ModuleVariableError = new("ffaca6");

    private ModuleVariablesEditor? _moduleVariables;

    private void OpenModuleVariables(ItemList attached, int index, AauModule module, IReadOnlyList<AauGlobal> cardGlobals)
    {
        CloseModuleVariables();
        AauGlobal[] globals = module.Globals.DistinctBy(global => global.Name, StringComparer.Ordinal).Select(CardGlobal).Where(IsEditable).ToArray();

        if (globals.Length == 0)
            return;

        var panel = new PanelContainer
        {
            Name = "ModuleVariablesFlyout",
            MouseFilter = MouseFilterEnum.Stop
        };

        StyleBoxFlat style = Chrome();
        style.ContentMarginBottom = InspectorPadding;
        panel.AddThemeStyleboxOverride("panel", style);
        AddChild(panel);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", PropertiesSeparation);
        panel.AddChild(content);

        var title = new Label
        {
            Text = module.Name,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = module.Name,
            MouseFilter = MouseFilterEnum.Pass
        };

        title.AddThemeFontSizeOverride("font_size", TitleFontSize);
        content.AddChild(title);
        var divider = new HSeparator();
        divider.AddThemeConstantOverride("separation", PanelBorderWidth);
        content.AddChild(divider);

        var scroll = new ScrollContainer
        {
            ScrollDeadzone = EditorScrollDeadzone,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };

        content.AddChild(scroll);

        var fields = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        fields.AddThemeConstantOverride("h_separation", PropertiesSeparation);
        fields.AddThemeConstantOverride("v_separation", PropertiesSeparation);
        scroll.AddChild(fields);

        _moduleVariables = new ModuleVariablesEditor(panel, scroll, fields, attached)
        {
            Index = index
        };

        foreach (AauGlobal global in globals)
            AddModuleVariableField(fields, global);

        fields.MinimumSizeChanged += QueueModuleVariablesLayout;
        QueueModuleVariablesLayout();

        AauGlobal CardGlobal(AauGlobal declaration)
        {
            foreach (AauGlobal global in cardGlobals)
            {
                if (global.Name == declaration.Name)
                    return global;
            }

            return declaration;
        }

        bool IsEditable(AauGlobal global) => global.Type is AauValueKind.Integer or AauValueKind.Float or AauValueKind.Boolean or AauValueKind.String;
    }

    private void AddModuleVariableField(GridContainer fields, AauGlobal global)
    {
        var label = new Label
        {
            Text = $"{global.Name}:",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight),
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
                ButtonPressed = global.Current.Type == AauValueKind.Boolean && global.Current.Boolean,
                CustomMinimumSize = new Vector2(0, CreatorControlHeight),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkBegin
            };

            checkbox.Toggled += selected => StoreValue(new AauValue(selected));
            fields.AddChild(checkbox);

            return;
        }

        // The flyout displays the stored value. The runtime resolves defaults when it attaches the module.
        string original = global.Current.Type switch
        {
            AauValueKind.Invalid => "",
            AauValueKind.Integer => global.Current.Integer.ToString(CultureInfo.CurrentCulture),
            AauValueKind.Float => global.Current.Float.ToString(CultureInfo.CurrentCulture),
            AauValueKind.String => global.Current.String,
            _ => throw new ArgumentOutOfRangeException(nameof(global))
        };

        if (global.Type == AauValueKind.String)
        {
            var text = new TextEdit
            {
                Text = original,
                AccessibilityName = global.Name,
                CustomMinimumSize = new Vector2(0, ModuleStringHeight),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkBegin,
                WrapMode = TextEdit.LineWrappingMode.Boundary,
                TabInputMode = false
            };

            fields.AddChild(text);
            string displayed = text.Text;
            text.TextChanged += OnTextChanged;
            text.FocusExited += EndContinuousEdit;

            return;

            void OnTextChanged()
            {
                string edited = text.Text;
                StoreValue(new AauValue(edited == displayed ? original : edited));
            }
        }

        var numericField = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkBegin
        };

        fields.AddChild(numericField);

        var input = new LineEdit
        {
            Text = original,
            AccessibilityName = global.Name,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        numericField.AddChild(input);

        var error = new Label
        {
            Text = global.Type == AauValueKind.Integer ? "Enter a whole number in the 32-bit range." : "Enter a finite number.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };

        error.AddThemeColorOverride("font_color", ModuleVariableError);
        numericField.AddChild(error);
        error.Hide();
        input.TextChanged += OnNumberChanged;
        input.FocusExited += EndContinuousEdit;

        void StoreValue(AauValue parsed)
        {
            if (parsed == global.Current)
                return;

            if (global.Type != AauValueKind.Boolean)
                _history.BeginGesture();

            global = global with
            {
                Default = parsed,
                Current = parsed
            };

            _history.Change(document => document.SetModuleVariable(global));
            RefreshHistory();
        }

        void OnNumberChanged(string text)
        {
            AauValue? parsed = ParseModuleNumber(global.Type, text);

            if (error.Visible != parsed is null)
                ShowNumberError(parsed is null);

            if (parsed is { } number)
                StoreValue(number);
        }

        void ShowNumberError(bool invalid)
        {
            error.Visible = invalid;

            if (invalid)
            {
                StyleBoxFlat invalidField = Box(SectionBody, ModuleVariableError);
                input.AddThemeStyleboxOverride("normal", invalidField);
                input.AddThemeStyleboxOverride("focus", invalidField);
            }
            else
            {
                input.RemoveThemeStyleboxOverride("normal");
                input.RemoveThemeStyleboxOverride("focus");
            }

            input.AccessibilityDescribedByNodes = invalid ? [input.GetPathTo(error)] : [];
        }
    }

    private static AauValue? ParseModuleNumber(AauValueKind type, string text)
    {
        switch (type)
        {
            case AauValueKind.Integer:
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int integer))
                    return new AauValue(integer);

                return null;
            case AauValueKind.Float:
                if ((float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out float amount) || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) && float.IsFinite(amount))
                    return new AauValue(amount);

                return null;
            case AauValueKind.Boolean:
            case AauValueKind.String:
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

        float width = Mathf.Min(ModuleVariablesWidth, Size.X - _insets.Left - _insets.Right);
        float chromeHeight = editor.Panel.GetCombinedMinimumSize().Y - editor.Scroll.GetCombinedMinimumSize().Y;
        float menuTop = InspectorPopoverTop;
        float availableHeight = Mathf.Max(0, Size.Y - menuTop - _insets.Bottom - chromeHeight);
        editor.Scroll.CustomMinimumSize = new Vector2(0, Mathf.Min(editor.Fields.GetCombinedMinimumSize().Y, availableHeight));
        editor.Panel.Size = new Vector2(width, editor.Panel.GetCombinedMinimumSize().Y);
        editor.Panel.Position = new Vector2(Mathf.Max(_insets.Left, _inspectorPanel.Position.X - PopoverGap - editor.Panel.Size.X), menuTop);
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

        if (IsDialogDismiss(input))
        {
            CloseModuleVariables(true);
            GetViewport().SetInputAsHandled();

            return true;
        }

        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Middle } && !editor.Panel.GetGlobalRect().HasPoint(GetGlobalMousePosition()) && !_inspectorPanel.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
            CloseModuleVariables();

        Control focused = GetViewport().GuiGetFocusOwner();

        return input is InputEventKey && focused is LineEdit or TextEdit && editor.Panel.IsAncestorOf(focused);
    }

    private sealed record ModuleVariablesEditor(PanelContainer Panel, ScrollContainer Scroll, GridContainer Fields, ItemList Attached)
    {
        internal int Index { get; init; }
    }
}