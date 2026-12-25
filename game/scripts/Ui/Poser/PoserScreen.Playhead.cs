using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly SpinBox _timeInput = TimeField("Time (s)");
    private readonly SpinBox?[] _transformFields = new SpinBox?[9];

    private static SpinBox TimeField(string label)
    {
        return new SpinBox
        {
            MinValue = SecondsRange.Minimum,
            MaxValue = SecondsRange.Maximum,
            Step = SecondsRange.Step,
            AccessibilityName = label,
            TooltipText = label,
            CustomMinimumSize = new Vector2(94, 0)
        };
    }

    private void ChangeTime(double seconds)
    {
        if (_playing)
            FinishPerformance();

        SeekPerformance(seconds * VmdMotion.FramesPerSecond);
    }

    private static PoserItem VisibleTransform(SceneEntry entry)
    {
        PoserItem item = entry.Item;
        if (entry.Player is null)
            return item;

        Transform3D transform = entry.Pivot.Transform;
        return transform.IsEqualApprox(item.LocalTransform) ? item : item.RelativeTo(item.ParentId, transform);
    }

    private void DisplayTransform()
    {
        if (Inspected?.Player is null || _transformFields[0] is null)
            return;

        Transform3D transform = Inspected.Pivot.Transform;
        Basis axes = transform.Basis.Orthonormalized();
        if (axes.Determinant() < 0)
            axes.X = -axes.X;

        Basis stretch = axes.Transposed() * transform.Basis;
        DisplayVector(TransformField.Position, transform.Origin);
        DisplayVector(TransformField.Rotation, axes.GetEuler() * (180 / Mathf.Pi));
        DisplayVector(TransformField.Scale, new Vector3(stretch.X.X, stretch.Y.Y, stretch.Z.Z));
    }

    private void DisplayVector(TransformField field, Vector3 vector)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            SpinBox? spin = _transformFields[(int)field * 3 + axis];
            if (spin is not null && Math.Abs(spin.Value - vector[axis]) >= .005 && !spin.GetLineEdit().HasFocus())
                spin.SetValueNoSignal(vector[axis]);
        }
    }
}