using System.Runtime.InteropServices;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeCompression
{
    private static readonly Api* Runtime = (Api*)NativeApi.Compression;

    internal static ref readonly ZstdEncoder Encoder => ref Runtime->Encoder;

    internal static ReadOnlyMemory<byte> EncodeZstd(ReadOnlySpan<byte> plain)
    {
        if (plain.IsEmpty)
            return default;

        var capacity = nuint.Min(Runtime->Bound((nuint)plain.Length), (nuint)Array.MaxLength);
        byte[] compressed = GC.AllocateUninitializedArray<byte>((int)capacity);

        fixed (byte* source = plain, destination = compressed)
        {
            nuint written = Runtime->Encode(destination, capacity, source, (nuint)plain.Length);

            return written > 0 && written <= capacity ? compressed.AsMemory(0, (int)written) : default;
        }
    }

    internal static bool DecodeZstd(ReadOnlySpan<byte> compressed, Span<byte> decoded)
    {
        fixed (byte* source = compressed)
        {
            fixed (byte* destination = decoded)
            {
                return Runtime->DecodeZstd(destination, decoded.Length, source, compressed.Length) == decoded.Length;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ZstdEncoder
    {
        internal delegate* unmanaged[Cdecl]<nint> Create;
        internal delegate* unmanaged[Cdecl]<nint, byte*, nuint, byte*, nuint, int, nuint> Compress;
        internal delegate* unmanaged[Cdecl]<nint, nuint> Free;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<byte*, int, byte*, int, long> DecodeZstd;
        internal ZstdEncoder Encoder;
        internal delegate* unmanaged[Cdecl]<nuint, nuint> Bound;
        internal delegate* unmanaged[Cdecl]<byte*, nuint, byte*, nuint, nuint> Encode;
    }
}