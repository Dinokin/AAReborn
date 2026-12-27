using System.Globalization;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int AauSliderTrackEnd = 0x10000;
    private const int AauSliderKeyboardStep = AauSliderTrackEnd / 100;
    private const int AauSliderAmountWidth = 38;
    private const int AauSliderRowSeparation = 2;
    private Action? _commitFocusedAauSliderAmount;

    private void BuildSliders()
    {
        AauSliderValue[]? records = Document.AauSliderValues();

        if (records is null)
        {
            Hint("This card's AA2U slider data could not be read.");

            return;
        }

        if (Document.StyleCount > 1)
            Hint($"Editing {Document.StyleName(Document.StyleIndex)}");

        AauSliderCategory? category = _category switch
        {
            CreatorCategory.Body => AauSliderCategory.Body,
            CreatorCategory.Face => AauSliderCategory.Face,
            CreatorCategory.Hair => AauSliderCategory.Hair,
            CreatorCategory.AAU => null,
            _ => throw new InvalidOperationException("This category does not contain AA2U sliders.")
        };

        foreach (AauSliderDefinition control in CreatorAauSliders.Definitions)
        {
            if (category is null || control.Category == category)
                BuildAauSlider(control, control.ReadAmount(records));
        }

        // Rebuilding same-width rows can leave Godot's scroll range at its empty layout.
        _propertyScroll.UpdateMinimumSize();
        _propertyScroll.QueueSort();
    }

    private void BuildAauSlider(AauSliderDefinition control, float initialAmount)
    {
        var row = new VBoxContainer();
        row.AddThemeConstantOverride("separation", AauSliderRowSeparation);
        _properties.AddChild(row);
        Text(row, control.Label);

        var fields = new HBoxContainer();
        row.AddChild(fields);

        var track = new HSlider
        {
            AccessibilityName = control.Label,
            MinValue = 0,
            MaxValue = AauSliderTrackEnd,
            Step = 1,
            Scrollable = false,
            Value = AauSliderPosition(control, initialAmount),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(SliderWidth, EditorRowHeight)
        };

        fields.AddChild(track);

        var displayedAmount = initialAmount.ToString(CultureInfo.CurrentCulture);

        var number = new LineEdit
        {
            AccessibilityName = $"{control.Label} value",
            Alignment = HorizontalAlignment.Center,
            Text = displayedAmount,
            TooltipText = displayedAmount,
            CustomMaximumSize = new Vector2(AauSliderAmountWidth, -1),
            CustomMinimumSize = new Vector2(AauSliderAmountWidth, EditorRowHeight)
        };

        fields.AddChild(number);

        var reset = new Button
        {
            AccessibilityName = $"Reset {control.Label}",
            Text = "Reset",
            CustomMinimumSize = new Vector2(0, EditorRowHeight)
        };

        fields.AddChild(reset);

        _continuousControls.Add(track);
        track.ValueChanged += TrackChanged;
        track.GuiInput += TrackInput;
        track.DragStarted += _history.BeginGesture;
        track.DragEnded += _ => EndContinuousEdit();
        number.TextSubmitted += SubmitAmount;
        number.FocusEntered += FocusAmount;
        number.FocusExited += LeaveAmount;
        reset.Pressed += ResetAmount;

        void ApplyAmount(float amount)
        {
            Change(document => document.SetAauSlider(control, amount));
            _refreshDelay = 0;
            displayedAmount = amount.ToString(CultureInfo.CurrentCulture);
            number.Text = displayedAmount;
            number.TooltipText = displayedAmount;
        }

        void SetAmount(float amount)
        {
            track.SetValueNoSignal(AauSliderPosition(control, amount));
            ApplyAmount(amount);
        }

        void TrackChanged(double position)
        {
            ApplyAmount(control.Minimum + (control.Maximum - control.Minimum) / AauSliderTrackEnd * (float)position);
        }

        void TrackInput(InputEvent input)
        {
            if (input is not InputEventKey { Pressed: true } key)
                return;

            switch (key.Keycode)
            {
                case Key.Left:
                    track.Value -= AauSliderKeyboardStep;

                    break;
                case Key.Right:
                    track.Value += AauSliderKeyboardStep;

                    break;
                case Key.Home:
                    track.Value = track.MinValue;

                    break;
                case Key.End:
                    track.Value = track.MaxValue;

                    break;
                default:
                    return;
            }

            track.AcceptEvent();
        }

        void SubmitAmount(string text)
        {
            // DEVIATION: original applies edits on each keystroke; now the Creator applies a completed numeric edit. Reason: number entry should make one undo step.
            if (!_continuousControls.Contains(track) || text == displayedAmount)
                return;

            if ((!float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out float amount) && !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) || !float.IsFinite(amount))
            {
                number.Text = displayedAmount;

                return;
            }

            SetAmount(amount);
        }

        void SubmitCurrentAmount()
        {
            SubmitAmount(number.Text);
        }

        void FocusAmount()
        {
            _commitFocusedAauSliderAmount = SubmitCurrentAmount;
        }

        void LeaveAmount()
        {
            _commitFocusedAauSliderAmount = null;
            SubmitCurrentAmount();
        }

        void ResetAmount()
        {
            SetAmount(control.Neutral);
        }
    }

    private static int AauSliderPosition(AauSliderDefinition control, float amount)
    {
        if (amount < control.Minimum || amount > control.Maximum)
            return 0;

        return (int)(AauSliderTrackEnd / (control.Maximum - control.Minimum) * (amount - control.Minimum));
    }
}