using System.Runtime.InteropServices;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeCompression
{
    private static readonly Api* Runtime = (Api*)NativeApi.Compression;

    internal static ref readonly ZstdEncoder Encoder => ref Runtime->Encoder;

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
    }
}