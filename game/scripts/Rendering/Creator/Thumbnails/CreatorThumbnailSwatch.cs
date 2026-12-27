using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Creator;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal static class CreatorThumbnailSwatch
{
    private const int MinimumThumbnailDimension = 1;

    internal static Image Read(CreatorThumbnailRequest request)
    {
        if (request.TanMasks is { } masks)
        {
            Image? fallback = null;

            try
            {
                foreach (CreatorCatalog.TanMask mask in masks)
                {
                    byte[]? component = mask.Embedded?.Bytes ?? Assets.Instance.ReadDataFile(mask.Path);

                    if (component is null)
                        continue;

                    using Image? source = TextureFormat.DecodeImage(mask.Path, component, true);

                    if (source is null)
                        continue;

                    Image swatch = FitSwatch(source, request.RenderSize);

                    if (TintTanMask(swatch, source.GetSize()))
                        return swatch;

                    if (fallback is null)
                        fallback = swatch;
                    else
                        swatch.Dispose();
                }

                if (fallback is not null)
                {
                    Image swatch = fallback;
                    fallback = null;

                    return swatch;
                }
            }
            finally
            {
                fallback?.Dispose();
            }

            throw new InvalidDataException($"Could not read tan masks from {request.FileName}.");
        }

        if (CreatorCatalog.IsPattern(request.CatalogField))
        {
            AssetFile? pattern = Assets.Instance.ReadClothingPattern(request.PatternSlot, request.ChoiceId, request.CatalogField == "skirtPattern");
            using Image? patternImage = pattern is null ? null : TextureFormat.DecodeImage(pattern.Name, pattern.Bytes, true);

            if (patternImage is null)
                throw new InvalidDataException($"Could not read {request.CatalogField} pattern {request.ChoiceId}.");

            return FitSwatch(patternImage, request.RenderSize);
        }

        string name = request.FileName ?? throw new InvalidDataException($"Missing {request.CatalogField} texture name.");

        byte[]? bytes = request.CatalogField switch
        {
            CreatorCatalog.HairHighlightField => request.EmbeddedTexture?.Bytes ?? Assets.Instance.ReadDataFile(AauCardMetadata.HairHighlightDirectory + "/" + name),
            "tanType" => Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadMember(CreatorCatalog.BodyTextureArchive, name),
            "nippleType" or "nippleColor" or "pubicShape" or "mosaic" => Assets.Instance.ReadPackedMember(CreatorCatalog.BodyTextureArchive, name),
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };

        using Image? texture = bytes is null ? null : TextureFormat.DecodeImage(name, bytes, true);

        if (texture is null)
            throw new InvalidDataException($"Could not read {request.CatalogField} texture {name}.");

        if (request.CatalogField is "nippleType" or "nippleColor" or "pubicShape")
        {
            Rect2I visible = texture.GetUsedRect();

            if (visible.HasArea() && visible.Size != texture.GetSize())
            {
                using Image cropped = texture.GetRegion(visible);

                return FitSwatch(cropped, request.RenderSize);
            }
        }

        Image image = FitSwatch(texture, request.RenderSize);

        if (request.CatalogField == "tanType")
            TintTanMask(image, texture.GetSize());

        return image;
    }

    private static bool TintTanMask(Image image, Vector2I maskSize)
    {
        // The game uses only the red channel to blend between skin and tan.
        var skin = new Color("efd3bc");
        Color tan = CharacterModel.ReadAppearanceColor(CardModelOverrides.DefaultTanColor);
        using var mapped = new NativeRendering.ImagePixels(image);
        Span<byte> pixels = mapped.Pixels;
        int minimum = byte.MaxValue;
        var maximum = 0;
        Vector2I origin = (image.GetSize() - maskSize) / 2;
        int stride = image.GetWidth() * 4;

        for (var y = 0; y < maskSize.Y; y++)
        {
            int start = (origin.Y + y) * stride + origin.X * 4;
            int end = start + maskSize.X * 4;

            for (int offset = start; offset < end; offset += 4)
            {
                int mask = pixels[offset];
                minimum = Math.Min(minimum, mask);
                maximum = Math.Max(maximum, mask);
                Color color = skin.Lerp(tan, mask / (float)byte.MaxValue);
                pixels[offset] = (byte)color.R8;
                pixels[offset + 1] = (byte)color.G8;
                pixels[offset + 2] = (byte)color.B8;
                pixels[offset + 3] = byte.MaxValue;
            }
        }

        return maximum > minimum;
    }

    private static Image FitSwatch(Image source, Vector2I thumbnailSize)
    {
        source.ClearMipmaps();
        source.Convert(Image.Format.Rgba8);
        float widthScale = (float)thumbnailSize.X / source.GetWidth();
        float heightScale = (float)thumbnailSize.Y / source.GetHeight();
        float scale = Mathf.Min(widthScale, heightScale);
        int scaledWidth = Mathf.RoundToInt(source.GetWidth() * scale);
        int scaledHeight = Mathf.RoundToInt(source.GetHeight() * scale);
        int width = Mathf.Max(MinimumThumbnailDimension, scaledWidth);
        int height = Mathf.Max(MinimumThumbnailDimension, scaledHeight);
        source.Resize(width, height, Image.Interpolation.Lanczos);
        var image = Image.CreateEmpty(thumbnailSize.X, thumbnailSize.Y, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var scaledSize = new Vector2I(width, height);
        var sourceRect = new Rect2I(Vector2I.Zero, scaledSize);
        Vector2I destination = (thumbnailSize - scaledSize) / 2;
        image.BlitRect(source, sourceRect, destination);

        return image;
    }
}