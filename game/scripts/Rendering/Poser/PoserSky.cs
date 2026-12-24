using System.Buffers;
using System.Runtime.InteropServices;
using AAReborn.Poser;
using AAReborn.Storage.Poser;
using Godot;
using Godot.Collections;
using Array = System.Array;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Rendering.Poser;

internal static class PoserSky
{
    internal const string CloudTexturePath = "res://game/textures/poser/sky/cloud-density.png";

    internal static Sky? Create(PoserEnvironment settings)
    {
        switch (settings.Sky)
        {
            case PoserSkyKind.Solid:
                return null;
            case PoserSkyKind.Daylight:
            case PoserSkyKind.Night:
                var material = new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://game/shaders/poser_sky.gdshader")
                };

                material.SetShaderParameter("night", settings.Sky == PoserSkyKind.Night);
                material.SetShaderParameter("cloud_density", GD.Load<Texture2D>(CloudTexturePath));

                if (settings.Sky == PoserSkyKind.Night)
                    material.SetShaderParameter("moon_surface", GD.Load<Texture2D>("res://game/textures/poser/sky/moon.jpg"));

                return new Sky
                {
                    SkyMaterial = material
                };
            case PoserSkyKind.Panorama:
                using (var source = new PoserAssetSource(settings.PanoramaSource))
                {
                    using (var image = new Image())
                    {
                        Error result = source.Virtual ? LoadDocument(image, source) : image.Load(source.Reference);

                        if (result != Error.Ok)
                            throw new InvalidDataException($"Could not load panorama '{source.Name}' ({result}).");

                        return new Sky
                        {
                            SkyMaterial = new PanoramaSkyMaterial
                            {
                                Panorama = ImageTexture.CreateFromImage(image)
                            }
                        };
                    }
                }
            case PoserSkyKind.Cubemap:
                return CreateCubemap(settings.CubeSources!);
            default:
                throw new ArgumentOutOfRangeException(nameof(settings));
        }
    }

    private static Sky CreateCubemap(PoserCubeSources sources)
    {
        var layers = new Array<Image>();
        var faceSize = 0;
        Image.Format format = Image.Format.Rgba8;

        try
        {
            foreach (PoserCubeFace face in PoserCubeSources.Faces)
            {
                var image = new Image();
                layers.Add(image);
                LoadFace(image, sources[face], face);

                if (faceSize == 0)
                    faceSize = image.GetWidth();
                else if (image.GetWidth() != faceSize)
                    throw new InvalidDataException($"{PoserCubeSources.Label(face)} is {image.GetWidth()} × {image.GetHeight()}. Expected {faceSize} × {faceSize} to match X+.");

                switch (image.GetFormat())
                {
                    case Image.Format.Rf or Image.Format.Rgf or Image.Format.Rgbf or Image.Format.Rgbaf:
                        format = Image.Format.Rgbaf;

                        break;
                    case Image.Format.Rh or Image.Format.Rgh or Image.Format.Rgbh or Image.Format.Rgbah or Image.Format.Rgbe9995 when format != Image.Format.Rgbaf:
                        format = Image.Format.Rgbah;

                        break;
                }
            }

            float[]? linear = null;

            foreach (Image image in layers)
            {
                if (format != Image.Format.Rgba8 && image.GetFormat() < Image.Format.Rf)
                    LinearizeFace(image, linear ??= GC.AllocateUninitializedArray<float>(checked(faceSize * faceSize * 3)));

                image.Convert(format);
            }

            using var texture = new Cubemap();
            Error result = texture.CreateFromImages(layers);

            if (result != Error.Ok)
                throw new InvalidDataException($"Could not upload {faceSize} × {faceSize} skybox faces ({result}).");

            var material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/poser_cubemap.gdshader")
            };

            material.SetShaderParameter("skybox", texture);

            return new Sky
            {
                SkyMaterial = material
            };
        }
        finally
        {
            foreach (Image image in layers)
                image.Dispose();

            layers.Clear();
        }
    }

    internal static string LoadFace(Image image, string path, PoserCubeFace face)
    {
        string axis = PoserCubeSources.Label(face);

        if (path.Length == 0)
            throw new InvalidDataException($"{axis}: Choose a face image.");

        try
        {
            using var source = new PoserAssetSource(path);
            Error result = source.Virtual ? LoadDocument(image, source) : image.Load(source.Reference);

            if (result != Error.Ok)
                throw new InvalidDataException($"Could not load '{source.Name}' ({result}).");

            if (image.GetWidth() != image.GetHeight())
                throw new InvalidDataException($"'{source.Name}' is {image.GetWidth()} × {image.GetHeight()}. Choose a square image.");

            return source.Name;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"{axis}: {error.Message}", error);
        }
    }

    private static void LinearizeFace(Image image, float[] linear)
    {
        // Float cubemaps are sampled linearly. Decode an sRGB face before mixing it with HDR neighbors.
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgb8);
        byte[] encoded = image.GetData();
        Span<float> transfer = stackalloc float[256];

        for (var channel = 0; channel < transfer.Length; channel++)
        {
            float srgb = channel / 255f;
            transfer[channel] = srgb <= 0.04045f ? srgb / 12.92f : MathF.Pow((srgb + 0.055f) / 1.055f, 2.4f);
        }

        for (var channel = 0; channel < encoded.Length; channel++)
            linear[channel] = transfer[encoded[channel]];

        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgbf, MemoryMarshal.AsBytes(linear.AsSpan()));
    }

    private static Error LoadDocument(Image image, PoserAssetSource source)
    {
        string extension = Path.GetExtension(source.Name).ToLowerInvariant();

        if (extension == ".hdr")
            return LoadRadiance(image, source);

        byte[] bytes = source.Read();

        return extension switch
        {
            ".png" => image.LoadPngFromBuffer(bytes),
            ".jpg" or ".jpeg" => image.LoadJpgFromBuffer(bytes),
            ".webp" => image.LoadWebpFromBuffer(bytes),
            ".exr" => image.LoadExrFromBuffer(bytes),
            _ => Error.FileUnrecognized
        };
    }

    private static Error LoadRadiance(Image image, PoserAssetSource source)
    {
        // Godot's Radiance decoder only accepts a file path.
        using var temporary = FileAccess.CreateTemp(FileAccess.ModeFlags.Write, "sky", "hdr");

        if (temporary is null)
            return FileAccess.GetOpenError();

        string path = temporary.GetPathAbsolute();
        temporary.Close();

        using Stream input = source.OpenRead();

        if (input.CanSeek && input.Length > Array.MaxLength)
            throw new InvalidDataException($"'{source.Name}' is too large to read.");

        const int blockSize = 64 * 1024;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(blockSize);

        try
        {
            using var output = new FileStream(path, FileMode.Truncate, System.IO.FileAccess.Write);
            int remaining = Array.MaxLength;
            int read;

            while ((read = input.Read(buffer)) != 0)
            {
                if (read > remaining)
                    throw new InvalidDataException($"'{source.Name}' is too large to read.");

                output.Write(buffer, 0, read);
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return image.Load(path);
    }
}