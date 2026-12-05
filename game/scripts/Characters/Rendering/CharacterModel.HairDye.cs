using System.Runtime.CompilerServices;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private const int DyeTextureLength = 256;
    private static readonly ConditionalWeakTable<HairDye, ImageTexture> DyeTextures = new();

    private static void PrepareHairDye(XxModel model, int part, bool lowDetail)
    {
        var root = Attachment(model, lowDetail ? "LP_NP_kami" : "AS00_N_kami");
        var projected = new List<Vector2[]>();
        Vector2 minimum = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 maximum = new(float.NegativeInfinity, float.NegativeInfinity);
        Project(root, Transform3D.Identity);
        var span = maximum - minimum;
        // Texel centers keep the ends intact on campus materials with repeating textures.
        const float inset = 0.5f / DyeTextureLength;
        const float usable = 1 - 2 * inset;
        Vector2 scale = new(span.X > 0 ? usable / span.X : 0, span.Y > 0 ? usable / span.Y : 0);
        foreach (var surface in projected)
            for (int index = 0; index < surface.Length; index++)
                surface[index] = (surface[index] - minimum) * scale + Vector2.One * inset;

        void Project(XxFrame frame, Transform3D transform)
        {
            for (int index = 0; index < frame.Surfaces.Length; index++)
            {
                var surface = frame.Surfaces[index];
                if (surface.Disabled || surface.MaterialIndex < 0 || !model.Materials[surface.MaterialIndex].Name.EndsWith(lowDetail ? "_M_kami_00" : "_M_kami", StringComparison.Ordinal))
                    continue;

                var coordinates = new Vector2[surface.Vertices.Length];
                for (int vertex = 0; vertex < coordinates.Length; vertex++)
                {
                    var point = transform * surface.Vertices[vertex].Position;
                    var uv = new Vector2(point.X, -point.Y);
                    coordinates[vertex] = uv;
                    minimum = minimum.Min(uv);
                    maximum = maximum.Max(uv);
                }
                projected.Add(coordinates);
                frame.Surfaces[index] = surface with { DyePart = part, DyeCoordinates = coordinates };
            }
            foreach (var child in frame.Children)
                Project(child, transform * child.Transform);
        }
    }

    internal static ImageTexture HairDyeTexture(HairDye dye)
    {
        return DyeTextures.GetValue(dye, CreateHairDyeTexture);
    }

    private static ImageTexture CreateHairDyeTexture(HairDye dye)
    {
        const int channels = 3;
        var rgb = new byte[DyeTextureLength * channels];
        int pixel = 0;
        for (int right = 1; right < dye.Stops.Length; right++)
        {
            var start = dye.Stops[right - 1];
            var end = dye.Stops[right];
            var startColor = ReadAppearanceColor(start.Color);
            var endColor = ReadAppearanceColor(end.Color);
            int lastPixel = right == dye.Stops.Length - 1 ? DyeTextureLength - 1 : end.Position * (DyeTextureLength - 1) / HairDye.End;
            for (; pixel <= lastPixel; pixel++)
            {
                float position = pixel * HairDye.End / (float)(DyeTextureLength - 1);
                float blend = Math.Clamp((position - start.Position) / (end.Position - start.Position), 0, 1);
                var color = startColor.Lerp(endColor, blend);
                int offset = pixel * channels;
                rgb[offset] = (byte)color.R8;
                rgb[offset + 1] = (byte)color.G8;
                rgb[offset + 2] = (byte)color.B8;
            }
        }
        using var image = Image.CreateFromData(dye.Horizontal ? DyeTextureLength : 1, dye.Horizontal ? 1 : DyeTextureLength, false, Image.Format.Rgb8, rgb);

        return ImageTexture.CreateFromImage(image);
    }
}
