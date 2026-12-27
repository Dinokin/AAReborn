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

public partial class ConfirmationPrompt : ColorRect
{
    private const int AnswerSize = 21;
    private const int HighlightSize = 25;

    private Button _cancel = null!;
    private ColorRect _cancelFill = null!;
    private Button _confirm = null!;
    private ColorRect _confirmFill = null!;
    private Vector2 _leftAnswer;
    private ColorRect _panel = null!;
    private Label _question = null!;
    private Vector2 _rightAnswer;

    internal event Action? Confirmed;
    internal event Action? Cancelled;

    public override void _Ready()
    {
        // DEVIATION: share the menu frame and lettering with the bedroom save notice instead of baking text into the artwork.
        _panel = GetNode<ColorRect>("Panel");
        _question = _panel.GetNode<Label>("Question");
        _confirm = _panel.GetNode<Button>("Confirm");
        _cancel = _panel.GetNode<Button>("Cancel");
        _leftAnswer = _confirm.Position;
        _rightAnswer = _cancel.Position;
        _confirmFill = _confirm.GetNode<ColorRect>("Fill");
        _cancelFill = _cancel.GetNode<ColorRect>("Fill");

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

        var empty = new StyleBoxEmpty();
        BindAnswer(_confirm);
        BindAnswer(_cancel);
        _cancel.Pressed += () => Cancelled?.Invoke();
        _confirm.Pressed += () => Confirmed?.Invoke();

        void BindAnswer(Button button)
        {
            button.AddThemeStyleboxOverride("normal", empty);
            button.AddThemeStyleboxOverride("hover", empty);
            button.AddThemeStyleboxOverride("pressed", empty);
            button.AddThemeStyleboxOverride("focus", empty);
            button.AddThemeFontOverride("font", lettering);
            button.AddThemeConstantOverride("outline_size", 3);
            button.AddThemeColorOverride("font_outline_color", new Color("081d48"));
            WhiteText(button);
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
        HighlightAnswer(_confirm, _confirmFill, selected == _confirm);
        HighlightAnswer(_cancel, _cancelFill, selected == _cancel);
    }

    private static void HighlightAnswer(Button button, ColorRect fill, bool selected)
    {
        fill.Scale = selected ? Vector2.One * 1.09f : Vector2.One;
        fill.Modulate = selected ? new Color(1.18f, 1.18f, 1.18f) : Colors.White;
        button.AddThemeFontSizeOverride("font_size", selected ? HighlightSize : AnswerSize);
    }

    internal void Open(bool mouseNavigation, PromptAction action, string memberName)
    {
        UiStrings strings = Assets.Instance.Strings;
        bool transferOut = action == PromptAction.TransferOut;
        StyleMessage(_panel);
        UiAppearance appearance = Assets.Instance.Appearance;
        _confirmFill.Material = Fill(transferOut ? appearance.Selection : appearance.Primary);
        _cancelFill.Material = Fill(transferOut ? appearance.Primary : appearance.Selection);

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
        _confirm.Text = transferOut ? strings.Get("roster.transferOut", "Transfer out") : strings.Get("common.yes", "Yes");
        _cancel.Position = transferOut ? _leftAnswer : _rightAnswer;
        _confirm.Position = transferOut ? _rightAnswer : _leftAnswer;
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