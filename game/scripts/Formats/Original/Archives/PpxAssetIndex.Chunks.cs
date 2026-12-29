using System.Numerics;
using System.Runtime.InteropServices;
using AAReborn.AssetLoading.Cache;
using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Formats.Original.Archives;

internal sealed partial class PpxAssetIndex
{
    private const int MaxCameraPrefetchBytes = 64 * 1024;
    private const int MaxScratchBytes = 32 * 1024 * 1024;
    private const int MaxScratchBuffers = 3;

    private readonly List<DecodeBuffer> _scratch = new(MaxScratchBuffers);
    private int _scratchGeneration;

    private byte[] ReadCompressedMember(Member member, int length)
    {
        Chunk chunk = member.Chunk;
        // Readers already waiting for this chunk share the decode. Only the last reader returns the buffer.
        Interlocked.Increment(ref chunk.Readers);

        lock (chunk)
        {
            try
            {
                chunk.Decoded ??= DecodeChunk(chunk);

                // Small camera presets share a multi-megabyte block. Reuse this decode without evicting requested assets.
                if (chunk.Cameras is { } cameras && member.EmulatedKey.Name.EndsWith(".icf", StringComparison.Ordinal))
                {
                    int remaining = MaxCameraPrefetchBytes;

                    foreach (Member camera in cameras)
                    {
                        if (ReferenceEquals(camera, member))
                            continue;

                        remaining -= (int)camera.Size;

                        if (remaining < 0)
                            break;

                        ReadOnlySpan<byte> preset = chunk.Decoded.Bytes.Slice((int)camera.ChunkOffset, (int)camera.Size);

                        var key = new AssetByteCache.Key(AssetByteCache.Source.ArchiveMember, chunk.ArchivePath, camera.Ordinal);

                        if (_cache.CanOffer(key, preset.Length) && ChecksumMatches(camera, preset))
                            _cache.Offer(key, preset);
                    }
                }

                return chunk.Decoded.Bytes.Slice((int)member.ChunkOffset, length).ToArray();
            }
            finally
            {
                if (Interlocked.Decrement(ref chunk.Readers) == 0 && chunk.Decoded is { } buffer)
                {
                    chunk.Decoded = null;
                    ReturnBuffer(buffer);
                }
            }
        }
    }

    internal void TrimScratch(bool memoryPressure)
    {
        lock (_scratch)
        {
            if (memoryPressure)
            {
                // Active readers finish with their current buffer, then release it instead of refilling the pool.
                _scratchGeneration++;
                _scratch.Clear();

                return;
            }

            for (int index = _scratch.Count - 1; index >= 0; index--)
            {
                DecodeBuffer buffer = _scratch[index];

                if (buffer.Idle)
                    _scratch.RemoveAt(index);
                else
                    buffer.Idle = true;
            }
        }
    }

    private unsafe void ReturnBuffer(DecodeBuffer buffer)
    {
        if (buffer.Managed is null)
        {
            NativeMemory.Free(buffer.Oversized);

            return;
        }

        lock (_scratch)
        {
            if (buffer.Generation == _scratchGeneration && _scratch.Count < MaxScratchBuffers)
            {
                buffer.Idle = false;
                _scratch.Add(buffer);
            }
        }
    }

    private DecodeBuffer TakeBuffer(Chunk chunk, int required)
    {
        // Concurrent readers need separate storage. Prefer a buffer that still has this chunk decoded.
        lock (_scratch)
        {
            if (_scratch.Count == 0)
                return new DecodeBuffer
                {
                    Generation = _scratchGeneration
                };

            var index = 0;

            for (int candidate = _scratch.Count - 1; candidate >= 0; candidate--)
            {
                DecodeBuffer available = _scratch[candidate];

                if (available.Contains(chunk))
                {
                    _scratch.RemoveAt(candidate);

                    return available;
                }

                if (available.Managed!.Length >= required)
                    index = candidate;
            }

            DecodeBuffer buffer = _scratch[index];

            // If alternating blocks cannot share the gap, keep both within one scratch buffer's byte budget.
            if (_scratch.Count == 1 && !buffer.Idle && !buffer.FitsBesideCurrent(required) && BitOperations.RoundUpToPowerOf2((uint)required) <= MaxScratchBytes - buffer.Managed!.Length)
                return new DecodeBuffer
                {
                    Generation = _scratchGeneration
                };

            // Growth to the largest size class consumes the entire alternating-block budget.
            if (required > MaxScratchBytes / 2 && buffer.Managed!.Length < required)
                _scratch.Clear();
            else
                _scratch.RemoveAt(index);

            return buffer;
        }
    }

    private unsafe DecodeBuffer DecodeChunk(Chunk chunk)
    {
        var decodedSize = (int)chunk.DecodedBytes;
        var compressedSize = (int)chunk.CompressedBytes;
        int required = decodedSize + compressedSize;
        DecodeBuffer buffer;

        if (required > MaxScratchBytes)
        {
            buffer = new DecodeBuffer();
            buffer.Oversized = NativeMemory.Alloc((nuint)required);
            buffer.Length = required;
        }
        else
        {
            buffer = TakeBuffer(chunk, required);

            if (buffer.Select(chunk, required))
                return buffer;
        }

        try
        {
            Span<byte> bytes = buffer.Storage;
            Span<byte> compressed = bytes.Slice(buffer.AtEnd ? bytes.Length - required : decodedSize, compressedSize);

            using (ArchiveFileCache.ArchiveFile file = _files.Open(chunk.ArchivePath))
            {
                file.ReadExactly(chunk.ArchiveOffset, compressed);
            }

            if (!NativeCompression.DecodeZstd(compressed, buffer.Bytes[..decodedSize]))
                throw new InvalidDataException("PPX Zstandard decode length mismatch.");

            return buffer;
        }
        catch
        {
            NativeMemory.Free(buffer.Oversized);

            throw;
        }
    }

    private sealed unsafe class DecodeBuffer
    {
        internal int Generation;
        internal bool Idle;
        internal int Length;
        internal byte[]? Managed;
        internal void* Oversized;
        private Chunk? _current;
        private Chunk? _previous;
        internal bool AtEnd { get; private set; }
        internal Span<byte> Storage => Managed is null ? new Span<byte>(Oversized, Length) : Managed;
        internal Span<byte> Bytes => AtEnd ? Storage[^(int)_current!.DecodedBytes..] : Storage;

        internal bool Contains(Chunk chunk) => ReferenceEquals(_current, chunk) || ReferenceEquals(_previous, chunk);

        internal bool FitsBesideCurrent(int required) => _current is not null && (int)_current.DecodedBytes <= Managed!.Length - required;

        internal bool Select(Chunk chunk, int required)
        {
            if (ReferenceEquals(_current, chunk))
                return true;

            if (ReferenceEquals(_previous, chunk))
            {
                _previous = _current;
                _current = chunk;
                AtEnd = !AtEnd;

                return true;
            }

            // Character textures and ramps alternate between chunks. Keep decoded bytes
            // at opposite ends and reuse the gap for compressed input.
            if (Managed is null || Managed.Length < required)
            {
                Managed = GC.AllocateUninitializedArray<byte>((int)BitOperations.RoundUpToPowerOf2((uint)required));
                _current = null;
            }

            _previous = FitsBesideCurrent(required) ? _current : null;
            AtEnd = _previous is not null && !AtEnd;
            _current = chunk;

            return false;
        }
    }
}