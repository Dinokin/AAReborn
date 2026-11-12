using System.Security.Cryptography;
using System.Text;
using Godot;

// Neutral catalog images are shared by every card. Version the recipe when its framing changes.
internal sealed class CreatorThumbnailCache
{
    private readonly Dictionary<string, Texture2D> _memory = [];
    private readonly Queue<string> _recent = [];
    private string? _directory;
    private string DirectoryPath => _directory ??= CreateDirectory();
    private static string CreateDirectory()
    {
        string data = Path.Combine(Assets.Instance.InstallationPath ?? Path.GetDirectoryName(OS.GetExecutablePath())!, "data");
        var sources = Directory.EnumerateFiles(data).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".pp" or ".ppx")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(p => new FileInfo(p))
            .Select(f => $"{f.Name}:{f.Length}:{f.LastWriteTimeUtc.Ticks}");
        string signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("neutral-head-hair-v4\n" + string.Join("\n", sources))));
        return Path.Combine(data, "cache", "creator", signature);
    }
    internal static string Key(int kind, CreatorCatalog.Hair hair) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes($"{kind}/{hair.Id}/{hair.Archive}/{hair.Model}")));
    internal Texture2D? Read(string key)
    {
        if (_memory.TryGetValue(key, out var texture)) return texture;
        try
        {
            string path = Path.Combine(DirectoryPath, key + ".png");
            if (!File.Exists(path)) return null;
            using var image = new Image();
            if (image.LoadPngFromBuffer(File.ReadAllBytes(path)) != Error.Ok || image.GetWidth() != 160 || image.GetHeight() != 160) return null;
            return Remember(key, ImageTexture.CreateFromImage(image));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
    internal Texture2D Store(string key, Image image)
    {
        var texture = Remember(key, ImageTexture.CreateFromImage(image));
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = Path.Combine(DirectoryPath, key + ".png"), temporary = path + ".tmp";
            try { File.WriteAllBytes(temporary, image.SavePngToBuffer()); File.Move(temporary, path, true); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { GD.PushWarning($"Could not save creator thumbnail cache: {error.Message}"); }
        return texture;
    }
    private Texture2D Remember(string key, Texture2D texture)
    {
        if (!_memory.ContainsKey(key)) _recent.Enqueue(key);
        _memory[key] = texture;
        while (_recent.Count > 64) _memory.Remove(_recent.Dequeue());
        return texture;
    }
    internal static CreatorDocument Neutral(int kind, int id)
    {
        var document = CreatorDocument.New(1);
        for (int part = 0; part < 4; part++) document.Set($"hair{part}", 0);
        document.Set($"hair{kind}", (uint)id);
        document.Set("hairColor", 0xff685449);
        return document;
    }
}
