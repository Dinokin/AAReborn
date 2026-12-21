using Godot;

namespace AAReborn.Ui;

public partial class DisabledButtons : Node
{
    private static readonly StringName Bound = new("_disabled_button_bound");
    internal static readonly StringName KeepColor = new("_keep_disabled_color");
    private static readonly StringName GrayedOut = new("_grayed_out");
    private static readonly StringName DisabledParameter = new("button_disabled");

    private readonly ShaderMaterial _grayscale = new()
    {
        Shader = GD.Load<Shader>("res://game/shaders/ui/disabled_button.gdshader")
    };

    public override void _Ready()
    {
        GetTree().NodeAdded += OnNodeAdded;
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= OnNodeAdded;
    }

    private void OnNodeAdded(Node node)
    {
        if (node is BaseButton button)
        {
            if (!button.HasMeta(Bound))
                Bind(button);
        }
        else if (node is CanvasItem item)
        {
            bool disabled = item.GetParent().HasMeta(GrayedOut);

            if (disabled != item.HasMeta(GrayedOut))
                SetGrayscale(item, disabled);
        }
    }

    private void Bind(BaseButton button)
    {
        button.SetMeta(Bound, true);
        button.Draw += Refresh;

        void Refresh()
        {
            bool disabled = button.Disabled && !button.HasMeta(KeepColor);

            if (disabled != button.HasMeta(GrayedOut))
                Apply(button, disabled);
        }
    }

    private void Apply(CanvasItem item, bool disabled)
    {
        SetGrayscale(item, disabled);
        int count = item.GetChildCount();

        for (var index = 0; index < count; index++)
        {
            if (item.GetChild(index) is CanvasItem child and not BaseButton)
                Apply(child, disabled);
        }
    }

    private void SetGrayscale(CanvasItem item, bool disabled)
    {
        if (disabled)
            item.SetMeta(GrayedOut, true);
        else
            item.RemoveMeta(GrayedOut);

        Material? material = item.Material;

        if (material is null || material == _grayscale)
            item.Material = disabled ? _grayscale : null;
        else if (material is ShaderMaterial)
            item.SetInstanceShaderParameter(DisabledParameter, disabled);
    }
}