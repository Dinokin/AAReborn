using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Hardlinker;

internal enum TransferPhase
{
    Idle,
    Checking,
    Available,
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
    private const int MaxWorkers = 4;
    private const int VerificationBatchSize = 128;
    private const int BufferSize = 65536;
    private static readonly SearchValues<char> FileCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_ ().-");
    private static readonly SearchValues<char> HexCharacters = SearchValues.Create("0123456789abcdefABCDEF");

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false
    })
    {
        BaseAddress = new Uri("https://cdn-hardlinker.aa2d.net/")
    };

    private readonly List<Texture> _updates = [];
    private int _count;
    private long _required;
    private volatile TransferStatus _status = new(TransferPhase.Checking, "Reading the texture list…");
    internal TransferStatus Status => _status;

    private async Task Check(CancellationToken cancellation)
    {
        using var document = JsonDocument.Parse(await Client.GetByteArrayAsync("filelist.json", cancellation));
        JsonElement rows = document.RootElement.GetProperty("files");
        _count = rows.GetArrayLength();

        if (_count == 0)
            throw new InvalidDataException("Empty texture list.");

        string root = Path.Combine(files.DataDirectory, "texture", HardlinkerMap.TextureFolder);
        HashSet<string> seen = new(_count, StringComparer.OrdinalIgnoreCase);

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxWorkers,
            CancellationToken = cancellation
        };

        var batch = new Texture[VerificationBatchSize];
        var matches = new bool[VerificationBatchSize];
        var checkedCount = 0;
        var pending = 0;

        void Verify(int index)
        {
            matches[index] = Matches(batch[index]);
        }

        foreach (JsonElement row in rows.EnumerateArray())
        {
            cancellation.ThrowIfCancellationRequested();
            Texture texture = ParseTexture(row, root);

            if (!seen.Add(texture.Relative))
                throw new InvalidDataException("Duplicate texture path.");

            batch[pending++] = texture;

            if (pending < VerificationBatchSize && checkedCount + pending < _count)
                continue;

            Parallel.For(0, pending, options, Verify);

            for (var index = 0; index < pending; index++)
            {
                if (matches[index])
                    continue;

                _updates.Add(batch[index]);
                _required = checked(_required + batch[index].Size);
            }

            checkedCount += pending;
            pending = 0;
            _status = new TransferStatus(TransferPhase.Checking, $"{checkedCount:N0} of {_count:N0} textures", 100 * checkedCount / _count);
        }

        cancellation.ThrowIfCancellationRequested();
        _status = _updates.Count == 0 ? new TransferStatus(TransferPhase.Complete, $"{_count:N0} textures verified", 100) : new TransferStatus(TransferPhase.Available, $"{_updates.Count:N0} of {_count:N0} textures  •  {_required / BytesPerMiB:N1} MiB");
    }

    internal TransferStatus Start(CancellationToken cancellation)
    {
        if (_status.Phase == TransferPhase.Available)
            _status = new TransferStatus(TransferPhase.Downloading, "Preparing download…");

        TransferStatus started = _status;
        _ = Task.Run(() => Run(cancellation));

        return started;
    }

    private async Task Run(CancellationToken cancellation)
    {
        try
        {
            if (_status.Phase == TransferPhase.Checking)
            {
                await Check(cancellation);

                return;
            }

            byte[] map = await Client.GetByteArrayAsync(HardlinkerMap.FileName, cancellation);
            HardlinkerMap.Validate(map);

            string root = DirectoryUnder(DirectoryUnder(files.DataDirectory, "texture"), HardlinkerMap.TextureFolder);
            HashSet<string> folders = new(StringComparer.Ordinal);
            int installed = _count - _updates.Count;
            long received = 0;

            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxWorkers,
                CancellationToken = cancellation
            };

            void ReportProgress()
            {
                var percent = (int)(100d * received / _required);
                _status = new TransferStatus(TransferPhase.Downloading, $"{installed:N0} / {_count:N0} textures  •  {received / BytesPerMiB:N1} / {_required / BytesPerMiB:N1} MiB", percent);
            }

            async ValueTask Install(Texture texture, CancellationToken token)
            {
                ReadOnlySpan<char> folder = Path.GetDirectoryName(texture.Path.AsSpan());

                lock (folders)
                {
                    if (!folders.GetAlternateLookup<ReadOnlySpan<char>>().Contains(folder))
                        folders.Add(DirectoryUnder(root, Path.GetFileName(folder).ToString()));
                }

                CheckLink(texture.Path);
                byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

                try
                {
                    await Download(texture, buffer, token);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }

                lock (folders)
                {
                    received += texture.Size;
                    installed++;
                    ReportProgress();
                }
            }

            ReportProgress();
            await Parallel.ForEachAsync(_updates, options, Install);
            cancellation.ThrowIfCancellationRequested();
            string reborn = files.GetRebornDirectory();
            CheckLink(reborn);
            string cache = Path.Combine(DirectoryUnder(reborn, HardlinkerMap.CacheFolder), HardlinkerMap.FileName);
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

            _status = new TransferStatus(TransferPhase.Complete, $"{_count:N0} textures installed", 100);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _status = new TransferStatus(TransferPhase.Cancelled, "Operation cancelled");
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

        if (slash < 1 || relative.Length <= slash + ".png".Length + 1 || !HardlinkerMap.IsFolder(relative.AsSpan(0, slash)) || !relative.EndsWith(".png", StringComparison.Ordinal) || relative.AsSpan(slash + 1).ContainsAnyExcept(FileCharacters))
            throw new InvalidDataException("Invalid Hardlinker texture path.");

        string hash = HardlinkerMap.Field(row, "md5");
        long size = row.GetProperty("size").GetInt64();

        if (size <= 0 || hash.Length != MD5.HashSizeInBytes * 2 || hash.AsSpan().ContainsAnyExcept(HexCharacters))
            throw new InvalidDataException("Invalid texture metadata.");

        return new Texture(relative, Path.Join(root, relative.AsSpan(0, slash), relative.AsSpan(slash + 1)), size, hash);
    }

    private bool Matches(Texture texture)
    {
        if (!files.FileExists(texture.Path))
            return false;

        using FileStream stream = files.OpenRead(texture.Path);

        if (stream.Length != texture.Size)
            return false;

        Span<byte> checksum = stackalloc byte[MD5.HashSizeInBytes];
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

                bool hasExtraBytes = await source.ReadAsync(buffer, timeout.Token) != 0;
                Span<byte> checksum = stackalloc byte[MD5.HashSizeInBytes];
                digest.GetHashAndReset(checksum);

                if (hasExtraBytes || !IsExpectedHash(checksum, texture.Hash))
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