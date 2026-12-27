using System.Globalization;
using System.Text.Unicode;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Logging;

internal sealed class EngineLog(IInstallationFiles files)
{
    private const string Filename = "engine.log";
    private const int BufferSize = 4096;
    private const int BatchCapacity = 2048;
    private static readonly object QueueGate = new();
    private static Batch _pending = new();
    private static Thread? _writer;
    private static readonly HashSet<string> StartedInstallations = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static EngineLog? _owner;
    private static FileStream? _stream;

    internal static void Start()
    {
        _writer = new Thread(Run)
        {
            IsBackground = true,
            Name = "Engine log"
        };

        _writer.Start();
    }

    internal static void Stop()
    {
        Thread writer;

        lock (QueueGate)
        {
            writer = _writer!;
            _writer = null;
            Monitor.Pulse(QueueGate);
        }

        writer.Join();
    }

    internal static void RequestClose()
    {
        lock (QueueGate)
        {
            _pending.CloseAfter = _pending.Count;
            Monitor.Pulse(QueueGate);
        }
    }

    internal void Warn(string message)
    {
        Write(message, "Warning");
    }

    internal void Write(string message, string? subject = null)
    {
        lock (QueueGate)
        {
            // Android's document provider can report a Godot error from the writer itself.
            if (_writer is null || Thread.CurrentThread == _writer)
                return;

            if (_pending.Count == BatchCapacity)
            {
                if (_pending.Skipped++ == 0)
                    _pending.Entries[BatchCapacity] = new Entry(this, DateTime.UtcNow, "", "Warning");

                return;
            }

            _pending.Entries[_pending.Count++] = new Entry(this, DateTime.UtcNow, message, subject);

            if (_pending.Count == 1)
                Monitor.Pulse(QueueGate);
        }
    }

    private static void Run()
    {
        Span<byte> buffer = stackalloc byte[BufferSize];
        var spare = new Batch();

        while (true)
        {
            Batch batch;

            lock (QueueGate)
            {
                while (_pending.Count == 0 && _pending.CloseAfter is null && _writer is not null)
                    Monitor.Wait(QueueGate);

                if (_pending.Count == 0 && _pending.CloseAfter is null)
                    break;

                batch = _pending;
                _pending = spare;
            }

            bool close = batch.CloseAfter == batch.Count;

            if (batch.Skipped > 0)
            {
                batch.Entries[BatchCapacity] = batch.Entries[BatchCapacity] with
                {
                    Message = $"Log queue full. Skipped {batch.Skipped} entries."
                };

                batch.Count++;
                batch.Skipped = 0;
            }

            WriteBatch(batch.Entries.AsSpan(0, batch.Count), buffer, close);
            batch.CloseAfter = null;
            Array.Clear(batch.Entries, 0, batch.Count);
            batch.Count = 0;
            spare = batch;
        }

        CloseStream();
    }

    private static void WriteBatch(ReadOnlySpan<Entry> entries, Span<byte> buffer, bool close)
    {
        var index = 0;

        while (index < entries.Length)
        {
            EngineLog destination = entries[index].Destination;

            try
            {
                if (_owner != destination)
                    destination.Open();

                do
                {
                    WriteLine(_stream!, in entries[index], buffer);
                    index++;
                } while (index < entries.Length && entries[index].Destination == destination);

                if (index == entries.Length && !close)
                    _stream!.Flush();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                CloseStream();

                // Retry on the next batch instead of reopening a locked file for every entry.
                while (index < entries.Length && entries[index].Destination == destination)
                    index++;
            }
        }

        if (close)
            CloseStream();
    }

    private void Open()
    {
        CloseStream();
        string directory = files.GetRebornDirectory();
        files.CreateDirectory(directory);
        _stream = files.OpenOrCreateFile(Path.Combine(directory, Filename));

        if (StartedInstallations.Add(files.Identity))
            try
            {
                _stream.SetLength(0);
            }
            catch
            {
                StartedInstallations.Remove(files.Identity);

                throw;
            }
        else
            _stream.Seek(0, SeekOrigin.End);

        _owner = this;
    }

    private static void CloseStream()
    {
        try
        {
            _stream?.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The failing destination cannot report its own close error.
        }

        _stream = null;
        _owner = null;
    }

    private static void WriteLine(FileStream stream, in Entry entry, Span<byte> buffer)
    {
        const int SubjectSuffixBytes = 3;
        new DateTimeOffset(entry.TimestampUtc).ToLocalTime().TryFormat(buffer, out int length, "[yyyy-MM-dd HH:mm:ss.fff zzz] ", CultureInfo.InvariantCulture);

        if (!string.IsNullOrEmpty(entry.Subject))
        {
            buffer[length++] = (byte)'[';
            length = Append(stream, buffer[..^SubjectSuffixBytes], length, entry.Subject);
            buffer[length++] = (byte)']';
            buffer[length++] = (byte)' ';
        }

        length = Append(stream, buffer[..^1], length, entry.Message);
        buffer[length++] = (byte)'\n';
        stream.Write(buffer[..length]);
    }

    private static int Append(FileStream stream, Span<byte> buffer, int length, ReadOnlySpan<char> text)
    {
        var firstLine = true;

        foreach (ReadOnlySpan<char> line in text.EnumerateLines())
        {
            if (!firstLine)
                buffer[length++] = (byte)' ';

            firstLine = false;
            ReadOnlySpan<char> remaining = line;

            do
            {
                Utf8.FromUtf16(remaining, buffer[length..], out int consumed, out int written);
                length += written;
                remaining = remaining[consumed..];

                if (!remaining.IsEmpty || length == buffer.Length)
                {
                    stream.Write(buffer[..length]);
                    length = 0;
                }
            } while (!remaining.IsEmpty);
        }

        return length;
    }

    private readonly record struct Entry(EngineLog Destination, DateTime TimestampUtc, string Message, string? Subject);

    private sealed class Batch
    {
        // The final slot holds the overflow warning without displacing an accepted entry.
        internal readonly Entry[] Entries = new Entry[BatchCapacity + 1];
        internal int? CloseAfter;
        internal int Count;
        internal int Skipped;
    }
}