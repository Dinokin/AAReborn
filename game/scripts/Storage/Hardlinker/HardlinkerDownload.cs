using System.Security.Cryptography;
using System.Text.Json;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Hardlinker;

internal enum TransferPhase
{
    Idle,
    Checking,
    Downloading,
    Waiting,
    Cancelling,
    Complete,
    Cancelled,
    Failed
}

internal sealed record TransferStatus(TransferPhase Phase, string Message, int Percent = -1)
{
    internal bool Active => Phase is TransferPhase.Checking or TransferPhase.Downloading or TransferPhase.Waiting or TransferPhase.Cancelling;
}

internal sealed class HardlinkerDownload(IInstallationFiles files)
{
    private const double BytesPerMiB = 1024 * 1024;
    private const int BufferSize = 65536;
    private const int MaxListBytes = 16 * 1024 * 1024;

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri("https://cdn-hardlinker.aa2d.net/"), MaxResponseContentBufferSize = MaxListBytes };

    private byte[]? _listing;

    private volatile TransferStatus _status = new(TransferPhase.Checking, "Checking textures…");
    internal TransferStatus Status => _status;

    internal async Task<string> Inspect(CancellationToken cancellation)
    {
        byte[] listing = await Client.GetByteArrayAsync("filelist.json", cancellation);
        using var document = JsonDocument.Parse(listing);
        JsonElement rows = document.RootElement.GetProperty("files");
        string root = Path.Combine(files.DataDirectory, "texture", "harderlinker");
        bool exists = files.DirectoryExists(root);
        var found = 0;
        long missing = 0;

        foreach (JsonElement row in rows.EnumerateArray())
        {
            cancellation.ThrowIfCancellationRequested();
            Texture texture = ParseTexture(row, root);

            if (exists && files.FileExists(texture.Path))
                found++;
            else
                missing = checked(missing + texture.Size);
        }

        _listing = listing;

        return $"{found:N0} of {rows.GetArrayLength():N0} textures found\nMissing files   {missing / BytesPerMiB:N1} MiB";
    }

    internal async Task Run(CancellationToken cancellation)
    {
        try
        {
            byte[] map = await Client.GetByteArrayAsync("pathmap.json", cancellation);

            if (map.Length > HardlinkerMap.MaxMapBytes)
                throw new InvalidDataException("Path map is too large.");

            using (MemoryStream stream = new(map, false))
            {
                HardlinkerMap.Parse(stream);
            }

            string root = DirectoryUnder(DirectoryUnder(files.DataDirectory, "texture"), "harderlinker");
            List<Texture> missing = [];
            var count = 0;
            long required = 0;

            using (var document = JsonDocument.Parse(_listing ?? await Client.GetByteArrayAsync("filelist.json", cancellation)))
            {
                JsonElement rows = document.RootElement.GetProperty("files");
                HashSet<string> seen = new(rows.GetArrayLength(), StringComparer.OrdinalIgnoreCase);
                HashSet<string> folders = new(StringComparer.Ordinal);
                Span<byte> checksum = stackalloc byte[MD5.HashSizeInBytes];

                foreach (JsonElement row in rows.EnumerateArray())
                {
                    cancellation.ThrowIfCancellationRequested();
                    Texture texture = ParseTexture(row, root);

                    if (!seen.Add(texture.Relative))
                        throw new InvalidDataException("Duplicate texture path.");

                    string folder = Path.GetDirectoryName(texture.Path)!;

                    if (folders.Add(folder))
                        DirectoryUnder(root, Path.GetFileName(folder));

                    CheckLink(texture.Path);

                    if (!Matches(texture, checksum))
                    {
                        missing.Add(texture);
                        required = checked(required + texture.Size);
                    }

                    count++;

                    if (count % 128 == 0)
                        _status = new TransferStatus(TransferPhase.Checking, $"Checking {count:N0} of {rows.GetArrayLength():N0} textures");
                }
            }

            if (count == 0)
                throw new InvalidDataException("Empty texture list.");

            int installed = count - missing.Count;
            long received = 0;
            var buffer = new byte[BufferSize];

            foreach (Texture texture in missing)
            {
                cancellation.ThrowIfCancellationRequested();
                var percent = (int)(100d * received / required);
                _status = new TransferStatus(TransferPhase.Downloading, $"{installed:N0} / {count:N0} textures  •  {received / BytesPerMiB:N1} / {required / BytesPerMiB:N1} MiB", percent);
                await Download(texture, buffer, cancellation);
                received += texture.Size;
                installed++;
            }

            cancellation.ThrowIfCancellationRequested();
            string reborn = files.GetRebornDirectory();
            CheckLink(reborn);
            DirectoryUnder(reborn, "harderlinker");
            string cache = HardlinkerMap.CachePath(files);
            CheckLink(cache);
            string part = cache + "." + Guid.NewGuid().ToString("N");

            try
            {
                files.WriteNewFile(part, map);
                files.MoveFile(part, cache, true);
            }
            catch
            {
                files.TryDeleteFile(part);

                throw;
            }

            _status = new TransferStatus(TransferPhase.Complete, $"{count:N0} textures installed", 100);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _status = new TransferStatus(TransferPhase.Cancelled, "Download cancelled");
        }
        catch (Exception error)
        {
            _status = new TransferStatus(TransferPhase.Failed, error.Message);
        }
    }

    private string DirectoryUnder(string root, string name)
    {
        string path = Path.Combine(root, name);
        CheckLink(path);
        files.CreateDirectory(path);

        return path;
    }

    private void CheckLink(string path)
    {
        if (files.IsLink(path))
            throw new IOException($"Cannot update linked path {Path.GetFileName(path)}.");
    }

    private static Texture ParseTexture(JsonElement row, string root)
    {
        string relative = HardlinkerMap.Field(row, "path");
        int slash = relative.IndexOf('/');

        if (slash < 1 || relative.Length <= slash + ".png".Length + 1 || !HardlinkerMap.IsFolder(relative.AsSpan(0, slash)) || !relative.EndsWith(".png", StringComparison.Ordinal) || relative.AsSpan(slash + 1).ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_ ().-"))
            throw new InvalidDataException("Invalid Hardlinker texture path.");

        string hash = HardlinkerMap.Field(row, "md5");
        long size = row.GetProperty("size").GetInt64();

        if (size <= 0 || hash.Length != MD5.HashSizeInBytes * 2 || hash.AsSpan().ContainsAnyExcept("0123456789abcdefABCDEF"))
            throw new InvalidDataException("Invalid texture metadata.");

        return new Texture(relative, Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)), size, hash);
    }

    private bool Matches(Texture texture, Span<byte> checksum)
    {
        if (!files.FileExists(texture.Path))
            return false;

        using FileStream stream = files.OpenRead(texture.Path);

        if (stream.Length != texture.Size)
            return false;

        MD5.HashData(stream, checksum);

        return IsExpectedHash(checksum, texture.Hash);
    }

    private static bool IsExpectedHash(ReadOnlySpan<byte> checksum, string hash)
    {
        Span<char> hex = stackalloc char[MD5.HashSizeInBytes * 2];
        Convert.TryToHexString(checksum, hex, out _);

        return hex.Equals(hash, StringComparison.OrdinalIgnoreCase);
    }

    private async Task Download(Texture texture, byte[] buffer, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        using Stream source = await Client.GetStreamAsync(texture.Relative, timeout.Token);
        string part = texture.Path + "." + Guid.NewGuid().ToString("N");
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        try
        {
            using (FileStream output = files.CreateNewFile(part))
            {
                long remaining = texture.Size;

                while (remaining > 0)
                {
                    int length = await source.ReadAsync(buffer, timeout.Token);

                    if (length == 0 || length > remaining)
                        throw new InvalidDataException("Unexpected texture size.");

                    output.Write(buffer, 0, length);
                    digest.AppendData(buffer, 0, length);
                    remaining -= length;
                }

                if (await source.ReadAsync(buffer, timeout.Token) != 0 || !IsExpectedHash(digest.GetCurrentHash(), texture.Hash))
                    throw new InvalidDataException($"Verification failed for {texture.Relative}.");
            }

            cancellation.ThrowIfCancellationRequested();
            files.MoveFile(part, texture.Path, true);
        }
        catch
        {
            files.TryDeleteFile(part);

            throw;
        }
    }

    private readonly record struct Texture(string Relative, string Path, long Size, string Hash);
}