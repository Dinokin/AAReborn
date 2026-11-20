using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

internal sealed record CreatorThumbnailImage(Image Image, CreatorAssetDependency[] Dependencies);

// A stable neutral recipe plus checksums of the actual effective assets used by its renderer.
internal sealed class CreatorThumbnailCache
{
    private const string Recipe = "neutral-catalog-v10";
    private const int MaximumMemoryEntries = 64;
    private const int NeutralHairPartCount = 4;
    private readonly Dictionary<string, (Texture2D Texture, CreatorAssetDependency[] Dependencies)> _memory = [];
    private readonly LinkedList<string> _recent = [];
    private string DirectoryPath
    {
        get
        {
            string cacheDirectory = OS.GetCacheDir();
            string installationPath = Assets.Instance.InstallationPath ?? Assets.DataDirectory;
            string installationHash = Hash(installationPath);

            return Path.Combine(
                cacheDirectory,
                "AAReborn",
                "creator",
                Recipe,
                installationHash);
        }
    }

    private static string Hash(string identityText)
    {
        byte[] identityBytes = Encoding.UTF8.GetBytes(identityText);
        byte[] digest = SHA256.HashData(identityBytes);

        return Convert.ToHexString(digest);
    }

    internal static string Key(
        string catalogField,
        int choiceId,
        int gender,
        int useCase = 0,
        string? fileName = null,
        int patternSlot = 0)
    {
        catalogField = ThumbnailField(catalogField);
        string identity = fileName is null ? choiceId.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"file/{fileName}";
        string variant = catalogField switch
        {
            "outfit" => "/visibility-materials-v3",
            "skirtPattern" or "underwearPattern" => $"/slot/{patternSlot}/swatch-v1",
            _ => ""
        };
        string recipeIdentity = $"{Recipe}/{catalogField}/{identity}/{gender}" + variant;

        return Hash(recipeIdentity);
    }

    private static string ThumbnailField(string catalogField)
    {
        return catalogField == CreatorCatalog.RightIrisField ? "eyeTexture" : catalogField;
    }

    internal static bool IsPattern(string catalogField)
    {
        return catalogField is "skirtPattern" or "underwearPattern";
    }

    internal static string Key(int hairKind, CreatorCatalog.Hair hair)
    {
        string hairField = $"hair{hairKind}";

        return Key(hairField, hair.Id, 1);
    }

    internal CreatorThumbnailImage? ReadImage(string key, Dictionary<(string Kind, string Pack, string Member), string> validated)
    {
        try
        {
            string path = Path.Combine(DirectoryPath, key);
            string imagePath = path + ".png";
            if (!File.Exists(imagePath))
            {
                return null;
            }

            string manifestPath = path + ".json";
            if (!File.Exists(manifestPath))
            {
                return null;
            }

            string manifestFile = path + ".json";
            string manifestJson = File.ReadAllText(manifestFile);
            var dependencies = JsonSerializer.Deserialize<CreatorAssetDependency[]>(manifestJson);
            if (dependencies is null || !Valid(dependencies, validated))
            {
                return null;
            }

            // RenderSize is logical pixels; FitWindow scales captures with the window.
            // A valid preview from another resolution is reusable, including 240px at 1080p.
            string pngPath = path + ".png";
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            var image = new Image();
            if (image.LoadPngFromBuffer(pngBytes) != Error.Ok ||
                image.IsEmpty() || image.GetWidth() != image.GetHeight())
            {
                image.Dispose();

                return null;
            }

            return new CreatorThumbnailImage(image, dependencies);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    internal Texture2D? ReadMemory(string key, Dictionary<(string Kind, string Pack, string Member), string> validated)
    {
        if (!_memory.TryGetValue(key, out var cachedTexture))
        {
            return null;
        }

        foreach (var dependency in cachedTexture.Dependencies)
        {
            var query = (dependency.Kind, dependency.Pack, dependency.Member);
            if (!validated.TryGetValue(query, out string? checksum) || checksum != dependency.Checksum)
            {
                return null;
            }
        }

        Touch(key);

        return cachedTexture.Texture;
    }

    private static bool Valid(CreatorAssetDependency[] dependencies, Dictionary<(string Kind, string Pack, string Member), string>? validated)
    {
        if (dependencies.Length == 0)
        {
            return false;
        }

        foreach (var dependency in dependencies)
        {
            var query = (dependency.Kind, dependency.Pack, dependency.Member);
            if (validated is null || !validated.TryGetValue(query, out string? checksum))
            {
                byte[]? dependencyBytes = Assets.Instance.ReadCreatorDependency(dependency);
                checksum = CreatorAssetDependency.Hash(dependencyBytes);
                if (validated is not null)
                {
                    validated[query] = checksum;
                }
            }
            if (checksum != dependency.Checksum)
            {
                return false;
            }
        }

        return true;
    }

    internal void StoreImage(string key, Image image, CreatorAssetDependency[] dependencies)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = Path.Combine(DirectoryPath, key);
            // Publish the manifest last, so interrupted writes cannot bless an outdated image.
            string staleManifestPath = path + ".json";
            File.Delete(staleManifestPath);
            string imagePath = path + ".png";
            byte[] imageBytes = image.SavePngToBuffer();
            WriteAtomic(imagePath, imageBytes);
            string manifestPath = path + ".json";
            byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(dependencies);
            WriteAtomic(manifestPath, manifestBytes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            string cacheWriteWarning = $"Could not save creator thumbnail cache: {error.Message}";
            GD.PushWarning(cacheWriteWarning);
        }
    }

    private static void WriteAtomic(string path, byte[] fileBytes)
    {
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, fileBytes);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    internal Texture2D Remember(string key, Texture2D texture, CreatorAssetDependency[] dependencies)
    {
        Touch(key);
        _memory[key] = (texture, dependencies);
        while (_recent.Count > MaximumMemoryEntries)
        {
            global::System.Collections.Generic.Dictionary<string, (global::Godot.Texture2D Texture, global::CreatorAssetDependency[] Dependencies)> residentTextures = _memory;
            string oldestKey = _recent.First!.Value;
            residentTextures.Remove(oldestKey);
            _recent.RemoveFirst();
        }

        return texture;
    }

    internal void ClearMemory()
    {
        _memory.Clear();
        _recent.Clear();
    }

    private void Touch(string key)
    {
        _recent.Remove(key);
        _recent.AddLast(key);
    }

    internal static CreatorDocument Neutral(int hairKind, int hairId)
    {
        string hairField = $"hair{hairKind}";

        return Neutral(hairField, hairId, 1);
    }

    internal static CreatorDocument Neutral(
        string catalogField,
        int choiceId,
        int gender,
        int useCase = 0,
        string? fileName = null)
    {
        catalogField = ThumbnailField(catalogField);
        var document = CreatorDocument.New(gender);
        for (int part = 0; part < NeutralHairPartCount; part++)
        {
            global::CreatorDocument neutralDocument = document;
            string hairFieldKey = $"hair{part}";
            neutralDocument.Set(hairFieldKey, 0);
        }

        document.Set("hairColor", 0xff685449);
        document.Set("eyebrowColor", 0xff685449);
        if (catalogField == "outfit")
        {
            var member = document.ToMember();
            var style = OriginalWardrobeCatalog.Styles(member).First(
                candidateStyle => candidateStyle.Id == choiceId);
            var wardrobeRecord = document.Wardrobe.AsSpan(0, WardrobeFile.RecordSize);
            WardrobeFile.SetStyle(wardrobeRecord, style);
            bool male = gender == 0;
            if (OriginalWardrobeCatalog.DefaultPalette(male, choiceId) is { } palette)
            {
                WardrobeFile.ResetPalette(wardrobeRecord, palette);
            }
        }
        else if (CreatorCatalog.EyeTextureKind(catalogField) is { } eyeKind)
        {
            if (fileName is null)
                document.Set(catalogField, (uint)choiceId);
            else
                document.SetEyeTextureFile(eyeKind, fileName);
        }
        else
        {
            global::CreatorDocument fieldDocument = document;
            string fieldKey = catalogField;
            uint fieldValue = (uint)choiceId;
            fieldDocument.Set(fieldKey, fieldValue);
        }

        return document;
    }
}
