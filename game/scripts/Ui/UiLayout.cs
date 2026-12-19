using Godot;

namespace AAReborn.Ui;

internal static class UiLayout
{
    internal static readonly Vector2 Frame = new(1280, 720);

    internal static void CenterFrame(Control control)
    {
        control.Size = Frame;
        control.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center, Control.LayoutPresetMode.KeepSize);
    }

    internal static void ExtendArtwork(TextureRect image, bool mirrorEdges = true)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/shaders/ui/artwork_edges.gdshader") };
        material.SetShaderParameter("mirror_edges", mirrorEdges);
        image.Material = material;
        image.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        image.Resized += Fit;
        Fit();

        void Fit()
        {
            Vector2 origin = (image.Size - Frame) / 2;
            material.SetShaderParameter("image_rect", new Vector4(origin.X, origin.Y, Frame.X, Frame.Y));
            material.SetShaderParameter("canvas", image.Size);
        }
    }

    // Convert authored coordinates to margins from the chosen anchors, even when opened in a larger window.
    internal static void Anchor(Control control, Control.LayoutPreset preset)
    {
        control.SetAnchorsPreset(preset, true);
        control.OffsetLeft -= Frame.X * control.AnchorLeft;
        control.OffsetTop -= Frame.Y * control.AnchorTop;
        control.OffsetRight -= Frame.X * control.AnchorRight;
        control.OffsetBottom -= Frame.Y * control.AnchorBottom;
    }
}