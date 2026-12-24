using System.Globalization;
using System.Text.Unicode;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage;

internal sealed class EngineLog
{
    private const string Filename = "engine.log";
    private const int MaximumEntryBytes = 4096;
    private static readonly Lock WriteGate = new();
    private static readonly HashSet<string> StartedInstallations = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly string _directory;

    private readonly IInstallationFiles _files;
    private readonly string _path;
    private bool _ready;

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
                if (!_ready)
                    _files.CreateDirectory(_directory);

                using FileStream stream = _files.OpenOrCreateFile(_path);

                if (_ready || StartedInstallations.Contains(_files.Identity))
                {
                    stream.Position = stream.Length;
                }
                else
                {
                    stream.SetLength(0);
                    StartedInstallations.Add(_files.Identity);
                }

                _ready = true;
                stream.Write(buffer[..length]);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _ready = false;
            }
        }
    }
}