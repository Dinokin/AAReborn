using Godot;

namespace AAReborn.Ui.Menus;

public partial class TitleScreen : Control
{
    private TextureRect _background = null!;
    internal TitleMenu Menu { get; private set; } = null!;

    public override void _Ready()
    {
        Menu = GetNode<TitleMenu>("Menu");
        _background = GetNode<TextureRect>("Background");
        Resized += FitTitleArt;
        FitTitleArt();
    }

    private void FitTitleArt()
    {
        Vector2 image = _background.Texture.GetSize();
        // The logo and face occupy the span between 9.5% and 78% of the artwork.
        const float leftCropLimit = .095f;
        const float focalWidth = .685f;
        float width = Math.Clamp(Size.Y * image.Aspect(), Size.X, Size.X / focalWidth);
        float height = width / image.Aspect();
        float left = Math.Max((Size.X - width) / 2, -width * leftCropLimit);
        float top = Math.Max(0, (Size.Y - height) / 2);
        var material = (ShaderMaterial)_background.Material;
        material.SetShaderParameter("canvas", Size);
        material.SetShaderParameter("image_rect", new Vector4(left, top, width, height));
    }
}