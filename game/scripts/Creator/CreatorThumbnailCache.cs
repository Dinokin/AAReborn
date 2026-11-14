using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

// A stable neutral recipe plus checksums of the actual effective assets used by its renderer.
internal sealed class CreatorThumbnailCache
{
    private const string Recipe = "neutral-catalog-v9";
    private readonly Dictionary<string, (Texture2D Texture, CreatorAssetDependency[] Dependencies)> _memory = [];
    private readonly LinkedList<string> _recent = [];
    private string DirectoryPath
    {
        get
        {
            return Path.Combine(
                OS.GetCacheDir(),
                "AAReborn",
                "creator",
                Recipe,
                Hash(Assets.Instance.InstallationPath ?? Assets.DataDirectory));
        }
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    internal static string Key(
        string field,
        int id,
        int gender,
        int useCase = 0)
    {
        return Hash($"{Recipe}/{field}/{id}/{gender}" + (field == "outfit" ? "/visibility-materials-v3" : ""));
    }

    internal static string Key(int kind, CreatorCatalog.Hair hair)
    {
        return Key($"hair{kind}", hair.Id, 1);
    }

    internal Texture2D? Read(string key, Dictionary<(string Kind, string Pack, string Member), string>? validated = null)
    {
        try
        {
            if (_memory.TryGetValue(key, out var entry))
            {
                if (Valid(entry.Dependencies, validated))
                {
                    Touch(key);

                    return entry.Texture;
                }
                _memory.Remove(key);

                return null;
            }
            string path = Path.Combine(DirectoryPath, key);
            if (!File.Exists(path + ".png") || !File.Exists(path + ".json"))
            {
                return null;
            }

            var dependencies = JsonSerializer.Deserialize<CreatorAssetDependency[]>(File.ReadAllText(path + ".json"));
            if (dependencies is null || !Valid(dependencies, validated))
            {
                return null;
            }

            using var image = new Image();
            // RenderSize is logical pixels; FitWindow scales captures with the window.
            // A valid preview from another resolution is reusable, including 240px at 1080p.
            if (image.LoadPngFromBuffer(File.ReadAllBytes(path + ".png")) != Error.Ok ||
                image.IsEmpty() || image.GetWidth() != image.GetHeight())
            {
                return null;
            }

            return Remember(key, ImageTexture.CreateFromImage(image), dependencies);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return null; }
    }

    internal Texture2D? ReadMemory(string key, Dictionary<(string Kind, string Pack, string Member), string> validated)
    {
        if (!_memory.TryGetValue(key, out var entry) || !Valid(entry.Dependencies, validated))
        {
            return null;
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
                checksum = CreatorAssetDependency.Hash(Assets.Instance.ReadCreatorDependency(dependency));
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

    internal Texture2D Store(string key, Image image, CreatorAssetDependency[] dependencies)
    {
        var texture = Remember(key, ImageTexture.CreateFromImage(image), dependencies);
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = Path.Combine(DirectoryPath, key);
            // Publish the manifest last, so interrupted writes cannot bless an outdated image.
            File.Delete(path + ".json");
            WriteAtomic(path + ".png", image.SavePngToBuffer());
            WriteAtomic(path + ".json", JsonSerializer.SerializeToUtf8Bytes(dependencies));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not save creator thumbnail cache: {error.Message}");
        }

        return texture;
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

    private Texture2D Remember(string key, Texture2D texture, CreatorAssetDependency[] dependencies)
    {
        Touch(key);
        _memory[key] = (texture, dependencies);
        while (_recent.Count > 64)
        {
            _memory.Remove(_recent.First!.Value);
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
        return Neutral($"hair{kind}", id, 1);
    }

    internal static CreatorDocument Neutral(
        string field,
        int id,
        int gender,
        int useCase = 0)
    {
        var document = CreatorDocument.New(gender);
        for (int part = 0; part < 4; part++)
        {
            document.Set($"hair{part}", 0);
        }

        document.Set("hairColor", 0xff685449);
        document.Set("eyebrowColor", 0xff685449);
        if (field == "outfit")
        {
            var style = WardrobeFile.Styles(document.ToMember()).First(
                s => s.Id == id);
            var record = document.Wardrobe.AsSpan(0, WardrobeFile.RecordSize);
            WardrobeFile.SetStyle(record, style);
            if (WardrobeFile.DefaultPalette(gender == 0, id) is { } palette)
            {
                WardrobeFile.ResetPalette(record, palette);
            }
        }
        else
        {
            document.Set(field, (uint)id);
        }

        return document;
    }
}
