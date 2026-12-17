using System.Globalization;
using System.Text.Unicode;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage;

internal sealed class EngineLog
{
    private const string Filename = "engine.log";
    private const int MaximumFileBytes = 10_000_000;
    private const int RetainedFileBytes = 9_000_000;
    private const int MaximumEntryBytes = 4096;
    private static readonly Lock WriteGate = new();
    private readonly string _directory;

    private readonly IInstallationFiles _files;
    private readonly string _path;
    private bool _directoryReady;

    internal EngineLog(IInstallationFiles files)
    {
        _files = files;
        _directory = files.GetRebornDirectory();
        _path = Path.Combine(_directory, Filename);
    }

    internal void Write(string message, string? subject = null)
    {
        var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        string line = string.IsNullOrEmpty(subject) ? $"[{timestamp}] {message}" : $"[{timestamp}] [{subject}] {message}";
        Span<byte> buffer = stackalloc byte[MaximumEntryBytes];
        Utf8.FromUtf16(line.ReplaceLineEndings(" "), buffer[..^1], out _, out int length);
        buffer[length++] = (byte)'\n';

        lock (WriteGate)
        {
            try
            {
                if (!_directoryReady)
                {
                    _files.CreateDirectory(_directory);
                    _directoryReady = true;
                }

                Append(buffer[..length]);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _directoryReady = false;
            }
        }
    }

    private void Append(ReadOnlySpan<byte> entry)
    {
        using (FileStream stream = _files.OpenOrCreateFile(_path))
        {
            long length = stream.Length;

            if (length <= MaximumFileBytes - entry.Length)
            {
                stream.Position = length;
                stream.Write(entry);

                return;
            }
        }

        TrimAndAppend(entry);
    }

    private void TrimAndAppend(ReadOnlySpan<byte> entry)
    {
        string pending = Path.Combine(_directory, $".aareborn-{Guid.NewGuid():N}.tmp");

        try
        {
            using (FileStream source = _files.OpenRead(_path))
            {
                using (FileStream output = _files.CreateNewFile(pending))
                {
                    // Leave space for more entries so the retained lines are copied infrequently.
                    long retainedStart = source.Length - RetainedFileBytes;

                    if (retainedStart > 0)
                    {
                        source.Position = retainedStart - 1;
                        int previousByte;

                        do
                            previousByte = source.ReadByte();
                        while (previousByte is not (-1 or '\n'));
                    }

                    source.CopyTo(output);
                    output.Write(entry);
                }
            }

            _files.MoveFile(pending, _path, true);
        }
        finally
        {
            _files.TryDeleteFile(pending);
        }
    }
}