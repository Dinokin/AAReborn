using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly record struct NumberRange(double Minimum, double Maximum, double Step);
    private enum TransformField { Position, Rotation, Scale }
    private ModelRuleTool _tool;

    private void BuildTransformToolbar()
    {
        foreach (var tool in Enum.GetValues<ModelRuleTool>())
        {
            var button = new Button { Text = tool.ToString(), ToggleMode = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseDefaultCursorShape = CursorShape.PointingHand };
            _inspector.Toolbar.AddChild(button);
            button.Pressed += ChooseTool;

            void ChooseTool()
            {
                _tool = tool;
                UpdateTransformToolbar();
                PresentGizmo();
            }
        }
    }

    private void UpdateTransformToolbar()
    {
        bool canScale = CurrentItem.Kind == PoserItemKind.Object;
        if (_tool == ModelRuleTool.Scale && !canScale)
            _tool = ModelRuleTool.Move;
        _inspector.Toolbar.GetChild<Button>((int)ModelRuleTool.Scale).Visible = canScale;
        for (int index = 0; index < _inspector.Toolbar.GetChildCount(); index++)
        {
            var button = _inspector.Toolbar.GetChild<Button>(index);
            bool active = (int)_tool == index;
            button.SetPressedNoSignal(active);
            button.ThemeTypeVariation = active ? CreatorScreen.ActiveNavigationTheme : CreatorScreen.InactiveNavigationTheme;
        }
    }

    private void RefreshInspector()
    {
        _previewImage = null;
        foreach (var child in _properties.GetChildren())
        {
            _properties.RemoveChild(child);
            child.QueueFree();
        }
        _inspector.Visible = _selected is not null;
        UpdatePreview();
        if (_selected is not { } entry)
            return;

        var item = entry.Item;
        UpdateTransformToolbar();
        var name = new LineEdit { Text = item.Name, AccessibilityName = "Item name", CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        _properties.AddChild(name);
        name.TextSubmitted += SubmitName;
        name.FocusExited += SaveName;
        _properties.AddChild(new Label { Text = item.Kind.ToString() });
        ParentField(entry);
        VectorFields(TransformField.Position, item.Position);
        VectorFields(TransformField.Rotation, item.Rotation);
        if (item.Kind == PoserItemKind.Object)
            VectorFields(TransformField.Scale, item.Scale);
        if (entry.Error.Length != 0)
            Wrapped(entry.Error);
        _properties.AddChild(new HSeparator());
        switch (item.Kind)
        {
            case PoserItemKind.Object:
                SourceFields(item);
                if (entry.Visual is not null && PoserObjectLoader.MaterialNotice(entry.Visual) is { Length: > 0 } notice)
                    Wrapped(notice);
                if (item.HostSource.Length != 0 || PoserObjectLoader.IsReplacement(entry.Visual, item.Source))
                {
                    if (item.HostSource.Length != 0)
                        _properties.AddChild(new Label { Text = PoserObjectLoader.DisplayFileName(entry.Visual, item.HostSource, host: true), TooltipText = item.HostSource, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis });
                    ActionButton("Choose material source XX…", ChooseHost);
                }
                break;
            case PoserItemKind.Character:
                SourceFields(item);
                if (entry.Visual is not null && entry.Error.Length == 0)
                    CharacterInspector(item);
                break;
            case PoserItemKind.Light:
                LightInspector(item);
                break;
            case PoserItemKind.Camera:
                CameraInspector(item);
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
        ActionButton("Remove from scene", RemoveSelected);
        _inspector.Fit();

        void SubmitName(string submitted)
        {
            name.ReleaseFocus();
        }

        void SaveName()
        {
            if (_selected != entry || !name.IsInsideTree())
                return;

            string proposed = name.Text.Trim();
            if (proposed.Length == 0)
                name.Text = entry.Item.Name;
            else
                EditItem(entry.Item with { Name = proposed });
        }

    }

    private void SourceFields(PoserItem item)
    {
        var source = new Label { Text = PoserObjectLoader.DisplayFileName(_selected?.Visual, item.Source), TooltipText = item.Source, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        _properties.AddChild(source);
        ActionButton("Relink…", ChooseReplacement);
    }

    private void VectorFields(TransformField field, Vector3 coordinates)
    {
        _properties.AddChild(new Label { Text = field.ToString() });
        var row = new HBoxContainer();
        _properties.AddChild(row);
        for (int axis = 0; axis < 3; axis++)
        {
            int component = axis;
            var spin = new SpinBox
            {
                MinValue = -100000,
                MaxValue = 100000,
                AllowGreater = true,
                AllowLesser = true,
                Step = 0.01,
                Value = coordinates[axis],
                Prefix = "XYZ"[axis].ToString(),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight),
                AccessibilityName = $"{field} {"XYZ"[axis]}",
                TooltipText = $"{field} {"XYZ"[axis]}"
            };
            row.AddChild(spin);
            spin.ValueChanged += Change;

            void Change(double amount)
            {
                var current = CurrentItem;
                var vector = field switch
                {
                    TransformField.Position => current.Position,
                    TransformField.Rotation => current.Rotation,
                    TransformField.Scale => current.Scale,
                    _ => throw new ArgumentOutOfRangeException(nameof(field))
                };
                if (field == TransformField.Scale && Mathf.IsZeroApprox((float)amount))
                {
                    spin.SetValueNoSignal(vector[component]);
                    return;
                }
                vector[component] = (float)amount;
                EditItem(field switch
                {
                    TransformField.Position => current with { Position = vector },
                    TransformField.Rotation => current with { Rotation = vector },
                    TransformField.Scale => current with { Scale = vector },
                    _ => throw new ArgumentOutOfRangeException(nameof(field))
                });
            }
        }
    }

    private void Wrapped(string caption)
    {
        _properties.AddChild(new Label { Text = caption, AutowrapMode = TextServer.AutowrapMode.WordSmart });
    }

    private void Number(string caption, double current, NumberRange range, Action<double> change)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        row.AddChild(new Label { Text = caption, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var spin = new SpinBox { AccessibilityName = caption, MinValue = range.Minimum, MaxValue = range.Maximum, Step = range.Step, Value = current, CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        row.AddChild(spin);
        spin.ValueChanged += amount => change(amount);
    }

    private void ActionButton(string caption, Action action)
    {
        var button = new Button { Text = caption, CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        _properties.AddChild(button);
        button.Pressed += action.Invoke;
    }
}
