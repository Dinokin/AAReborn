using AAReborn.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserSky
{
    internal static Sky? Create(PoserEnvironment settings)
    {
        switch (settings.Sky)
        {
            case PoserSkyKind.Solid:
                return null;
            case PoserSkyKind.Daylight:
            case PoserSkyKind.Night:
                var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/shaders/poser_sky.gdshader") };
                material.SetShaderParameter("night", settings.Sky == PoserSkyKind.Night);
                return new() { SkyMaterial = material };
            case PoserSkyKind.Panorama:
                using (var source = new PoserAssetSource(settings.PanoramaSource))
                using (var image = new Image())
                {
                    var result = source.Virtual ? LoadDocument(image, source) : image.Load(source.Reference);
                    if (result != Error.Ok)
                        throw new InvalidDataException($"Could not load panorama '{source.Name}' ({result}).");

                    return new() { SkyMaterial = new PanoramaSkyMaterial { Panorama = ImageTexture.CreateFromImage(image) } };
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(settings));
        }
    }

    private static Error LoadDocument(Image image, PoserAssetSource source)
    {
        var bytes = source.Read();
        return Path.GetExtension(source.Name).ToLowerInvariant() switch
        {
            ".png" => image.LoadPngFromBuffer(bytes),
            ".jpg" or ".jpeg" => image.LoadJpgFromBuffer(bytes),
            ".webp" => image.LoadWebpFromBuffer(bytes),
            ".exr" => image.LoadExrFromBuffer(bytes),
            ".hdr" => LoadRadiance(image, bytes),
            _ => Error.FileUnrecognized
        };
    }

    private static Error LoadRadiance(Image image, byte[] encoded)
    {
        // Godot's Radiance decoder only accepts a file path.
        using var temporary = Godot.FileAccess.CreateTemp(Godot.FileAccess.ModeFlags.Write, "sky", "hdr");
        if (temporary is null)
            return Godot.FileAccess.GetOpenError();
        if (!temporary.StoreBuffer(encoded))
            return Error.FileCantWrite;
        string path = temporary.GetPathAbsolute();
        temporary.Close();

        return image.Load(path);
    }
}
