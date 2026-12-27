using AAReborn.Characters.Personalities;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;
using Godot;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    internal const string RoomArtworkPack = "jg2p08_00_00";
    private const string UiTexturePack = "jg2p06_00_00";
    private const string EditorPack = "jg2e06_00_00";

    private static readonly Resource BackgroundFrames = GD.Load<Resource>("res://game/textures/backgrounds/frames.tres");
    internal static readonly StringName ArtworkFrame = new("aa_artwork_frame");
    internal static readonly StringName BundledBackground = new("aa_bundled_background");
    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);

    public Texture2D? Texture(string name) => Texture(UiTexturePack, name, _textures);

    internal byte[]? ReadGlobalTexture(string name)
    {
        var path = $"override/Global/{name}";

        return ReadSharedDataFile(path);
    }

    internal Texture2D? EditorBackdrop(string name)
    {
        CacheProbe<Texture2D> cached = Lookup(_textures, EditorPack, name);

        return cached.Found ? cached.Asset : LoadEditorBackdrop(name);
    }

    private Texture2D? LoadEditorBackdrop(string name)
    {
        return GetAsset(_textures, $"{EditorPack}/{name}", Load);

        Texture2D? Load(Installation installation)
        {
            string bedroom = name switch
            {
                "e_back_00.bmp" => "MP43_00.bmp",
                "e_back_01.bmp" => "MP44_00.bmp",
                _ => throw new ArgumentOutOfRangeException(nameof(name))
            };

            if (BuiltInBackground(name) is { } background)
                return background;

            if (installation.ReadOverride(EditorPack, name) is { } replacement)
                return DecodeTexture(replacement, name);

            using Image? image = DecodeTextureImage(installation.Read(RoomArtworkPack, bedroom), bedroom);

            if (image is null)
                return DecodeTexture(installation.ReadPackedMember(EditorPack, name), name);

            image.GenerateMipmaps();

            return CreateTexture(image, bedroom);
        }
    }

    internal Texture2D? MapOverride(string name)
    {
        CacheProbe<Texture2D> cached = Lookup(_textures, "map", name);

        return cached.Found ? cached.Asset : LoadMapOverride(name);
    }

    private Texture2D? LoadMapOverride(string name)
    {
        return GetAsset(_textures, $"map/{name}", Load);

        Texture2D? Load(Installation installation) => DecodeTexture(installation.ReadOverride(UiTexturePack, name), name);
    }

    internal Texture2D? Texture(string pack, string name) => Texture(pack, name, _textures);

    internal Texture2D? Texture(string pack, string name, Dictionary<string, Texture2D?> textureCache)
    {
        CacheProbe<Texture2D> cached = Lookup(textureCache, pack, name);

        return cached.Found ? cached.Asset : LoadTexture(pack, name, textureCache);
    }

    private Texture2D? LoadTexture(string pack, string name, Dictionary<string, Texture2D?> textureCache)
    {
        return GetAsset(textureCache, $"{pack}/{name}", _ => ReadTexture(pack, name));
    }

    internal Texture2D? ReadTexture(string pack, string name)
    {
        bool artwork = pack == RoomArtworkPack;

        if (artwork && BuiltInBackground(name) is { } background)
            return background;

        return DecodeTexture(ReportIfMissing(_installation?.Read(pack, name, artwork), name, pack), name);
    }

    internal void ClearBackgroundTextures()
    {
        foreach (string key in _textures.Keys)
        {
            if (key.StartsWith(RoomArtworkPack + "/", StringComparison.OrdinalIgnoreCase) || key.StartsWith(EditorPack + "/", StringComparison.OrdinalIgnoreCase))
                _textures.Remove(key);
        }
    }

    internal static BackgroundAsset? FindBuiltInBackground(string name)
    {
        if (!GameSettings.Instance.UseBuiltInBackgrounds)
            return null;

        // Modded room tables can change the file format while keeping the same background ID.
        string id = Path.GetFileNameWithoutExtension(name);
        id = id.StartsWith("e_back_", StringComparison.OrdinalIgnoreCase) ? id.ToLowerInvariant() : id.ToUpperInvariant();
        var path = $"res://game/textures/backgrounds/{id}.png";

        return ResourceLoader.Exists(path) ? new BackgroundAsset(id, path) : null;
    }

    private static Texture2D? BuiltInBackground(string name)
    {
        if (FindBuiltInBackground(name) is not { } background)
            return null;

        // Room caches own and dispose their textures independently.
        CompressedTexture2D? texture = ResourceLoader.Load<CompressedTexture2D>(background.Path, cacheMode: ResourceLoader.CacheMode.Ignore);

        if (texture is null)
            return null;

        texture.ResourceName = background.Id;
        texture.SetMeta(BundledBackground, true);

        // GPU texture import discards the PNG aaRf camera rectangle.
        using var key = new StringName(background.Id);

        if (BackgroundFrames.HasMeta(key))
            texture.SetMeta(ArtworkFrame, BackgroundFrames.GetMeta(key));

        return texture;
    }

    internal Texture2D? PersonalityBadge(int personality, PersonalityResourceKind kind = PersonalityResourceKind.RosterBadge) => Personalities.Resolve(personality, kind) is { } resource ? Texture(resource.Pack, resource.Member) : null;

    internal Texture2D? CreatorCardArt(string name)
    {
        CacheProbe<Texture2D> cached = Lookup(_textures, "creator-card", name);

        return cached.Found ? cached.Asset : LoadCardArt(name);
    }

    private Texture2D? LoadCardArt(string name)
    {
        var cardArtCacheKey = $"creator-card/{name}";

        return GetAsset(_textures, cardArtCacheKey, Load);

        Texture2D? Load(Installation installation)
        {
            byte[]? cardArtBytes = installation.Read(EditorPack, name) ?? installation.ReadRegisteredMember("jg2p05_", name);

            return DecodeTexture(ReportIfMissing(cardArtBytes, name), name);
        }
    }

    private static Texture2D? DecodeTexture(byte[]? bytes, string name)
    {
        using Image? image = DecodeTextureImage(bytes, name);

        return image is null ? null : CreateTexture(image, name);
    }

    internal static ImageTexture CreateTexture(Image image, string name)
    {
        var texture = ImageTexture.CreateFromImage(image);
        texture.ResourceName = name;

        if (image.HasMeta(ArtworkFrame))
            texture.SetMeta(ArtworkFrame, image.GetMeta(ArtworkFrame));

        return texture;
    }

    internal static Image? DecodeTextureImage(byte[]? bytes, string name)
    {
        if (bytes is null)
            return null;

        var image = new Image();

        try
        {
            string extension = TextureFormat.Extension(name, bytes);
            Error error = extension == ".bmp" ? image.LoadBmpFromBuffer(bytes) : TextureFormat.Load(image, extension, bytes, true);

            if (error != Error.Ok)
                throw new InvalidDataException($"Could not decode {name} ({error}).");

            // The original UI BMPs are opaque, including files with an unused fourth byte.
            if (extension == ".bmp")
                image.Convert(Image.Format.Rgb8);
            else
                image.FixAlphaEdges();

            if (extension == ".png" && PngFormat.ReadArtworkFrame(bytes) is { } frame)
            {
                Vector2 size = image.GetSize();

                if (frame.HasArea() && frame.Size.X <= size.X * 2 && frame.Size.Y <= size.Y * 2 && new Rect2(Vector2.Zero, size).HasPoint(frame.GetCenter()))
                    image.SetMeta(ArtworkFrame, frame);
            }

            return image;
        }
        catch
        {
            image.Dispose();

            throw;
        }
    }

    internal readonly record struct BackgroundAsset(string Id, string Path);
}