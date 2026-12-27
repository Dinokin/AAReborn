using System.IO.Hashing;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Rendering.Rooms;

internal readonly record struct CampusRoomTexture(Texture2D? Texture, bool HasAlpha);

internal sealed partial class CampusRoomGeometry
{
    private static readonly Resource ObjectSources = GD.Load<Resource>("res://game/textures/backgrounds/objects/sources.tres");
    private readonly System.Collections.Generic.Dictionary<string, CampusRoomTexture> _textures = new(StringComparer.OrdinalIgnoreCase);
    private System.Collections.Generic.Dictionary<string, CampusRoomTexture>? _texturesWithoutMipmaps;

    private static Dictionary? FindBuiltInTextures(byte[] modelBytes)
    {
        if (!GameSettings.Instance.UseBuiltInBackgrounds)
            return null;

        // Identify the complete model before the reader copies its embedded textures.
        using var key = new StringName($"t{XxHash3.HashToUInt64(modelBytes):X16}");
        using Variant sources = ObjectSources.GetMeta(key, false);

        return sources.VariantType == Variant.Type.Dictionary ? sources.AsGodotDictionary() : null;
    }

    internal CampusRoomTexture ReadTexture(string name, bool omitMipmaps = false)
    {
        if (name.Length == 0)
            return default;

        System.Collections.Generic.Dictionary<string, CampusRoomTexture> textures = omitMipmaps ? _texturesWithoutMipmaps ??= new System.Collections.Generic.Dictionary<string, CampusRoomTexture>(StringComparer.OrdinalIgnoreCase) : _textures;

        if (textures.TryGetValue(name, out CampusRoomTexture texture))
            return texture;

        texture = LoadTexture(name, omitMipmaps);
        textures.Add(name, texture);

        return texture;
    }

    private CampusRoomTexture LoadTexture(string name, bool omitMipmaps)
    {
        byte[]? textureBytes;

        if (BuiltInTextures is not null)
        {
            textureBytes = Assets.Instance.ReadGlobalTexture(name);

            if (textureBytes is null)
            {
                using Variant entry = BuiltInTextures[name];
                using Array source = entry.AsGodotArray();
                using Variant textureId = source[0];
                using Variant hasAlphaChannel = source[1];
                var path = $"res://game/textures/backgrounds/objects/{textureId.AsString()}.png";

                return new CampusRoomTexture(GD.Load<CompressedTexture2D>(path), hasAlphaChannel.AsBool());
            }
        }
        else if (!model.Textures.TryGetValue(name, out textureBytes))
        {
            return default;
        }

        string extension = CharacterTextureFormat.Extension(name, textureBytes);

        if (extension == ".bmp")
            textureBytes = CharacterBitmap.RestoreSignature(textureBytes, true);

        using var image = new Image();
        Error decodeResult = extension == ".dds" ? CharacterDds.Load(image, textureBytes, true) : CharacterTextureFormat.Load(image, extension, textureBytes);

        if (decodeResult != Error.Ok)
        {
            var textureDecodeFailureMessage = $"Could not decode embedded room texture {name} ({decodeResult}).";

            throw new InvalidDataException(textureDecodeFailureMessage);
        }

        bool hasAlpha = materialFactory is null && image.DetectAlpha() != Image.AlphaMode.None;

        if (omitMipmaps)
            image.ClearMipmaps();
        else if (!image.HasMipmaps() && !image.IsCompressed())
            image.GenerateMipmaps();

        var resource = ImageTexture.CreateFromImage(image);
        resource.ResourceName = name;

        return new CampusRoomTexture(resource, hasAlpha);
    }
}