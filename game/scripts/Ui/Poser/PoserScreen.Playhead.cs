using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly SpinBox _timeInput = TimeField("Time (s)");

    private static SpinBox TimeField(string label) => new()
    {
        MinValue = SecondsRange.Minimum,
        MaxValue = SecondsRange.Maximum,
        Step = SecondsRange.Step,
        AccessibilityName = label,
        TooltipText = label,
        CustomMinimumSize = new Vector2(94, 0)
    };

    private void ChangeTime(double seconds)
    {
        if (_playing)
            FinishPerformance();

        SeekPerformance(seconds * VmdMotion.FramesPerSecond);
    }
}