using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Menus;

internal enum PromptAction
{
    Quit = 0,
    Title = 1,
    OverwriteSave = 2,
    DeleteSave = 3,
    TransferOut = 4
}

public partial class TitlePrompt : ColorRect
{
    private const float MessageScale = .8f;
    private const int AnswerSize = 21;
    private const int HighlightSize = 25;
    private static readonly Vector2 LeftAnswer = new(37, 99);
    private static readonly Vector2 RightAnswer = new(243, 99);

    private readonly Button _cancel = new()
    {
        Name = "Cancel"
    };

    private readonly Button _exit = new()
    {
        Name = "Exit"
    };

    private readonly ColorRect _noFill = new()
    {
        MouseFilter = MouseFilterEnum.Ignore,
        ShowBehindParent = true
    };

    private readonly Label _question = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        MaxLinesVisible = 2,
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
    };

    private readonly ColorRect _quit = new()
    {
        Name = "Quit"
    };

    private readonly ColorRect _yesFill = new()
    {
        MouseFilter = MouseFilterEnum.Ignore,
        ShowBehindParent = true
    };

    internal event Action? Confirmed;
    internal event Action? Cancelled;

    public override void _Ready()
    {
        // DEVIATION: share the menu frame and lettering with the bedroom save notice instead of baking text into the artwork.
        _quit.Size = new Vector2(464, 192);
        AddChild(_quit);
        _quit.SetAnchorsAndOffsetsPreset(LayoutPreset.Center, LayoutPresetMode.KeepSize);

        var lettering = new FontVariation
        {
            BaseFont = GetThemeDefaultFont(),
            VariationEmbolden = 1.1f
        };

        _question.AddThemeFontOverride("font", lettering);
        _question.AddThemeFontSizeOverride("font_size", 24);
        _question.AddThemeColorOverride("font_color", Colors.White);
        _question.AddThemeColorOverride("font_outline_color", new Color("081d48"));
        _question.AddThemeConstantOverride("outline_size", 3);
        Place(_quit, _question, new Rect2(46, 26, 372, 68));

        var empty = new StyleBoxEmpty();
        AddAnswer(_exit, _yesFill);
        AddAnswer(_cancel, _noFill);
        _cancel.Pressed += () => Cancelled?.Invoke();
        _exit.Pressed += () => Confirmed?.Invoke();

        void AddAnswer(Button button, ColorRect fill)
        {
            button.ClipText = true;
            button.AddThemeStyleboxOverride("normal", empty);
            button.AddThemeStyleboxOverride("hover", empty);
            button.AddThemeStyleboxOverride("pressed", empty);
            button.AddThemeStyleboxOverride("focus", empty);
            button.AddThemeFontOverride("font", lettering);
            button.AddThemeConstantOverride("outline_size", 3);
            button.AddThemeColorOverride("font_outline_color", new Color("081d48"));
            WhiteText(button);
            Place(_quit, button, new Rect2(0, 0, 184, 62));
            Place(button, fill, new Rect2(Vector2.Zero, button.Size));
            fill.PivotOffset = fill.Size / 2;
            button.FocusEntered += () => Highlight(button);
            button.MouseEntered += Hover;
            button.MouseExited += Leave;

            void Hover()
            {
                if (button.HasFocus())
                    Highlight(button);
                else
                    button.GrabFocus();
            }

            void Leave()
            {
                if (!button.HasFocus())
                    return;

                _cancel.GrabFocus();
                Highlight(null);
            }
        }
    }

    private void Highlight(Button? selected)
    {
        HighlightAnswer(_exit, _yesFill, selected == _exit);
        HighlightAnswer(_cancel, _noFill, selected == _cancel);
    }

    private static void HighlightAnswer(Button button, ColorRect fill, bool selected)
    {
        fill.Scale = selected ? Vector2.One * 1.09f : Vector2.One;
        fill.Modulate = selected ? new Color(1.18f, 1.18f, 1.18f) : Colors.White;
        button.AddThemeFontSizeOverride("font_size", selected ? HighlightSize : AnswerSize);
    }

    internal static void StyleMessage(ColorRect panel)
    {
        UiAppearance appearance = Assets.Instance.Appearance;

        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/menu_message.gdshader")
        };

        panel.PivotOffsetRatio = Vector2.One / 2;
        panel.Scale = Vector2.One * MessageScale;
        material.SetShaderParameter("panel_size", panel.Size);
        material.SetShaderParameter("header", appearance.Header);
        material.SetShaderParameter("accent", appearance.Primary);
        panel.Material = material;
    }

    internal void Open(bool mouseNavigation, PromptAction action, string memberName)
    {
        UiStrings strings = Assets.Instance.Strings;
        bool transferOut = action == PromptAction.TransferOut;
        StyleMessage(_quit);
        UiAppearance appearance = Assets.Instance.Appearance;
        _yesFill.Material = Fill(transferOut ? appearance.Selection : appearance.Primary);
        _noFill.Material = Fill(transferOut ? appearance.Primary : appearance.Selection);

        _question.Text = action switch
        {
            PromptAction.Quit => strings.Get("quit.question", "Exit game?"),
            PromptAction.Title => strings.Get("bedroom.title_question", "Return to title?"),
            PromptAction.OverwriteSave => strings.Get("bedroom.overwrite_question", "Overwrite this save?"),
            PromptAction.DeleteSave => strings.Get("load.delete_question", "Delete this save?"),
            PromptAction.TransferOut => strings.Get("roster.transferOutQuestion", "Transfer out {name}?").Replace("{name}", memberName),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        _cancel.Text = transferOut ? strings.Get("common.cancel", "Cancel") : strings.Get("common.no", "No");
        _exit.Text = transferOut ? strings.Get("roster.transferOut", "Transfer out") : strings.Get("common.yes", "Yes");
        _cancel.Position = transferOut ? LeftAnswer : RightAnswer;
        _exit.Position = transferOut ? RightAnswer : LeftAnswer;
        GetParent().MoveChild(this, -1);
        Show();
        _cancel.GrabFocus();
        Highlight(mouseNavigation ? null : _cancel);
    }

    internal bool TryCancel(InputEvent input)
    {
        if (!Visible || !input.IsActionPressed("ui_cancel"))
            return false;

        Cancelled?.Invoke();

        return true;
    }
}