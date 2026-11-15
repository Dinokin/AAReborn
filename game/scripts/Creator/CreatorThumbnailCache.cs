using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

internal sealed record CreatorThumbnailImage(Image Image, CreatorAssetDependency[] Dependencies);

// A stable neutral recipe plus checksums of the actual effective assets used by its renderer.
internal sealed class CreatorThumbnailCache
{
    private const string Recipe = "neutral-catalog-v9";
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

    private static string Hash(string value)
    {
        byte[] computedSource4 = Encoding.UTF8.GetBytes(value);
        byte[] computedInArray = SHA256.HashData(computedSource4);

        return Convert.ToHexString(computedInArray);
    }

    internal static string Key(
        string field,
        int id,
        int gender,
        int useCase = 0,
        string? fileName = null,
        int patternSlot = 0)
    {
        string identity = fileName is null ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"file/{fileName}";
        string variant = field switch
        {
            "outfit" => "/visibility-materials-v3",
            "skirtPattern" or "underwearPattern" => $"/slot/{patternSlot}/swatch-v1",
            "skinTable" or "bodyStyle" or "customTan" or "campusSkinTable" => "/swatch-v1",
            _ => ""
        };
        string computedValue = $"{Recipe}/{field}/{identity}/{gender}" + variant;

        return Hash(computedValue);
    }

    internal static bool IsPattern(string field)
    {
        return field is "skirtPattern" or "underwearPattern";
    }

    internal static string Key(int kind, CreatorCatalog.Hair hair)
    {
        string computedField = $"hair{kind}";

        return Key(computedField, hair.Id, 1);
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

            string computedPath4 = path + ".json";
            string computedJson = File.ReadAllText(computedPath4);
            var dependencies = JsonSerializer.Deserialize<CreatorAssetDependency[]>(computedJson);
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
        if (!_memory.TryGetValue(key, out var entry))
        {
            return null;
        }

        foreach (var dependency in entry.Dependencies)
        {
            var query = (dependency.Kind, dependency.Pack, dependency.Member);
            if (!validated.TryGetValue(query, out string? checksum) || checksum != dependency.Checksum)
            {
                return null;
            }
        }

        Touch(key);

        return entry.Texture;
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
                byte[]? computedBytes4 = Assets.Instance.ReadCreatorDependency(dependency);
                checksum = CreatorAssetDependency.Hash(computedBytes4);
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
            string computedPath = path + ".json";
            File.Delete(computedPath);
            string computedPath2 = path + ".png";
            byte[] computedBytes = image.SavePngToBuffer();
            WriteAtomic(computedPath2, computedBytes);
            string computedPath3 = path + ".json";
            byte[] computedBytes2 = JsonSerializer.SerializeToUtf8Bytes(dependencies);
            WriteAtomic(computedPath3, computedBytes2);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            string computedMessage = $"Could not save creator thumbnail cache: {error.Message}";
            GD.PushWarning(computedMessage);
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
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
            global::System.Collections.Generic.Dictionary<string, (global::Godot.Texture2D Texture, global::CreatorAssetDependency[] Dependencies)> receiverMemory = _memory;
            string computedKey3 = _recent.First!.Value;
            receiverMemory.Remove(computedKey3);
            _recent.RemoveFirst();
        }

        return texture;
    }

    private void Touch(string key)
    {
        _recent.Remove(key);
        _recent.AddLast(key);
    }

    internal static CreatorDocument Neutral(int kind, int id)
    {
        string computedField2 = $"hair{kind}";

        return Neutral(computedField2, id, 1);
    }

    internal static CreatorDocument Neutral(
        string field,
        int id,
        int gender,
        int useCase = 0,
        string? fileName = null)
    {
        var document = CreatorDocument.New(gender);
        for (int part = 0; part < NeutralHairPartCount; part++)
        {
            global::CreatorDocument receiverDocument = document;
            string computedKey4 = $"hair{part}";
            receiverDocument.Set(computedKey4, 0);
        }

        document.Set("hairColor", 0xff685449);
        document.Set("eyebrowColor", 0xff685449);
        if (field == "outfit")
        {
            var member = document.ToMember();
            var style = WardrobeFile.Styles(member).First(
                s => s.Id == id);
            var record = document.Wardrobe.AsSpan(0, WardrobeFile.RecordSize);
            WardrobeFile.SetStyle(record, style);
            bool male = gender == 0;
            if (WardrobeFile.DefaultPalette(male, id) is { } palette)
            {
                WardrobeFile.ResetPalette(record, palette);
            }
        }
        else if (fileName is not null)
        {
            bool highlight = field == "eyeHighlight";
            document.SetEyeTextureFile(highlight, fileName);
        }
        else
        {
            global::CreatorDocument receiverDocument2 = document;
            string computedKey5 = field;
            uint computedValue2 = (uint)id;
            receiverDocument2.Set(computedKey5, computedValue2);
        }

        return document;
    }
}
