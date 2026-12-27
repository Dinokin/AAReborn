using System.Buffers;
using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const uint CharacterCacheMagic = 0x43434141; // AACC
    private const int CharacterCacheVersion = 3;

    internal static void WriteCacheFile(Stream stream, Action<BinaryWriter> write)
    {
        using var header = new BinaryWriter(stream, Encoding.UTF8, true);
        header.Write(CharacterCacheMagic);
        header.Write(CharacterCacheVersion);

        using var blocks = new CacheBlocks(stream, FileAccess.Write);
        using var writer = new BinaryWriter(blocks, Encoding.UTF8, true);
        write(writer);
        writer.Flush();
        header.Write(0);
    }

    internal static T ReadCacheFile<T>(Stream stream, Func<BinaryReader, T> read, CancellationToken cancellation = default)
    {
        using var header = new BinaryReader(stream, Encoding.UTF8, true);

        if (header.ReadUInt32() != CharacterCacheMagic || header.ReadInt32() != CharacterCacheVersion)
            throw new InvalidDataException("Unsupported character cache format.");

        using var blocks = new CacheBlocks(stream, FileAccess.Read, cancellation);
        using var reader = new BinaryReader(blocks, Encoding.UTF8, true);
        T result = read(reader);

        if (blocks.ReadByte() != -1 || stream.ReadByte() != -1)
            throw new InvalidDataException("Trailing character cache bytes.");

        return result;
    }

    internal static void WriteCacheImage(BinaryWriter writer, ReadOnlySpan<byte> bytes)
    {
        if (writer.BaseStream is CacheBlocks blocks)
            blocks.WriteImage(bytes);
        else
            writer.Write(bytes);
    }

    private sealed unsafe class CacheBlocks(Stream file, FileAccess access, CancellationToken cancellation = default) : Stream
    {
        private const int BlockSize = 256 * 1024;
        private const int MaximumPayload = 512 * 1024 * 1024;
        private const int MinimumSavingDivisor = 16;
        private const int MinimumCompressionBytes = 128;
        private const int CompressionLevel = 1;
        private const int BlockHeaderBytes = sizeof(int) * 2 + sizeof(ulong);
        private readonly byte[] _compressed = ArrayPool<byte>.Shared.Rent(BlockSize);
        private readonly byte[] _plain = ArrayPool<byte>.Shared.Rent(BlockSize);
        private bool _disposed;
        private nint _encoder;
        private int _length;
        private int _offset;
        private int _processed;

        public override bool CanRead => access == FileAccess.Read;
        public override bool CanWrite => access == FileAccess.Write;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _processed + _offset;
            set => throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long length)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;

                if (_encoder != 0)
                    NativeCompression.Encoder.Free(_encoder);

                ArrayPool<byte>.Shared.Return(_plain);
                ArrayPool<byte>.Shared.Return(_compressed);
            }

            base.Dispose(disposing);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Write(buffer.AsSpan(offset, count));
        }

        public override void WriteByte(byte octet)
        {
            if (_offset == BlockSize)
                Flush();

            _plain[_offset++] = octet;
        }

        public override void Write(ReadOnlySpan<byte> source)
        {
            while (!source.IsEmpty)
            {
                if (_offset == BlockSize)
                    Flush();

                int count = Math.Min(source.Length, BlockSize - _offset);

                if (count == BlockSize)
                {
                    WriteCompressedBlock(source[..BlockSize]);
                }
                else
                {
                    source[..count].CopyTo(_plain.AsSpan(_offset));
                    _offset += count;
                }

                source = source[count..];
            }
        }

        internal void WriteImage(ReadOnlySpan<byte> image)
        {
            Flush();

            while (!image.IsEmpty)
            {
                int count = Math.Min(image.Length, BlockSize);
                WriteBlock(image[..count], image[..count]);
                image = image[count..];
            }
        }

        public override void Flush()
        {
            if (!CanWrite || _offset == 0)
                return;

            WriteCompressedBlock(_plain.AsSpan(0, _offset));
            _offset = 0;
        }

        private void WriteCompressedBlock(ReadOnlySpan<byte> plain)
        {
            // Image names and lengths between raw texture blocks rarely cover the cost of a Zstd frame.
            if (plain.Length < MinimumCompressionBytes)
            {
                WriteBlock(plain, plain);

                return;
            }

            int limit = plain.Length - plain.Length / MinimumSavingDivisor;

            // Keep the context for this entry only. Different drains can run on different pool threads.
            if (_encoder == 0)
                _encoder = NativeCompression.Encoder.Create();

            nuint encoded;

            fixed (byte* source = plain, destination = _compressed)
            {
                encoded = _encoder == 0 ? 0 : NativeCompression.Encoder.Compress(_encoder, destination, (nuint)limit, source, (nuint)plain.Length, CompressionLevel);
            }

            // Zstd returns errors as size_t values outside the destination range.
            WriteBlock(plain, encoded > 0 && encoded <= (nuint)limit ? _compressed.AsSpan(0, (int)encoded) : plain);
        }

        private void WriteBlock(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> stored)
        {
            if (plain.Length > MaximumPayload - _processed)
                throw new InvalidDataException("Character cache entry exceeds the size limit.");

            Span<byte> header = stackalloc byte[BlockHeaderBytes];
            BinaryPrimitives.WriteInt32LittleEndian(header, plain.Length);
            BinaryPrimitives.WriteInt32LittleEndian(header[sizeof(int)..], stored.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(header[(sizeof(int) * 2)..], XxHash3.HashToUInt64(plain, _processed));
            file.Write(header);
            file.Write(stored);
            _processed += plain.Length;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int ReadByte()
        {
            if (_offset == _length)
                NextBlock([]);

            return _offset < _length ? _plain[_offset++] : -1;
        }

        public override int Read(Span<byte> destination)
        {
            if (destination.IsEmpty)
                return 0;

            if (_offset == _length)
                NextBlock(destination);

            if (_length < 0)
                return 0;

            if (_offset == _length)
                return _length;

            int count = Math.Min(destination.Length, _length - _offset);
            _plain.AsSpan(_offset, count).CopyTo(destination);
            _offset += count;

            return count;
        }

        private void NextBlock(Span<byte> destination)
        {
            cancellation.ThrowIfCancellationRequested();
            _processed += _length;
            _offset = 0;
            Span<byte> header = stackalloc byte[BlockHeaderBytes];
            file.ReadExactly(header[..sizeof(int)]);
            _length = BinaryPrimitives.ReadInt32LittleEndian(header);

            if (_length == 0)
            {
                _length = -1;

                return;
            }

            file.ReadExactly(header[sizeof(int)..]);
            int stored = BinaryPrimitives.ReadInt32LittleEndian(header[sizeof(int)..]);

            if (_length < 0 || _length > BlockSize || _length > MaximumPayload - _processed || stored <= 0 || stored > _length)
                throw new InvalidDataException("Invalid character cache block size.");

            // Whole blocks can be read or decompressed directly into the final array.
            Span<byte> plain;

            if (destination.Length >= _length)
            {
                plain = destination[.._length];
                _offset = _length;
            }
            else
            {
                plain = _plain.AsSpan(0, _length);
            }

            if (stored == _length)
            {
                file.ReadExactly(plain);
            }
            else
            {
                Span<byte> compressed = _compressed.AsSpan(0, stored);
                file.ReadExactly(compressed);

                if (!NativeCompression.DecodeZstd(compressed, plain))
                    throw new InvalidDataException("Invalid compressed character cache block.");
            }

            if (XxHash3.HashToUInt64(plain, _processed) != BinaryPrimitives.ReadUInt64LittleEndian(header[(sizeof(int) * 2)..]))
                throw new InvalidDataException("Corrupt character cache block.");
        }
    }
}