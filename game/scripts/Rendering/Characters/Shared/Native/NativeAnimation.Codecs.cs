using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe partial class NativeAnimation
{
    internal static ref readonly ZstdEncoder Encoder => ref Runtime->Encoder;

    internal static OpusLength ReadOpus(ReadOnlySpan<byte> bytes, bool soundtrack, Span<byte> pcm = default, AudioStreamWav? stream = null)
    {
        fixed (byte* source = bytes)
        {
            fixed (byte* destination = pcm)
            {
                OpusLength audio = Runtime->ReadOpus(new OpusSource(source, bytes.Length, soundtrack), (short*)destination, pcm.Length / sizeof(short), stream?.GetInstanceId() ?? 0);
                GC.KeepAlive(stream);

                if (audio.Frames <= 0)
                    throw new InvalidDataException("Invalid or unsupported Ogg Opus audio.");

                return audio;
            }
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
    private readonly struct OpusSource(byte* bytes, int length, bool soundtrack)
    {
        internal readonly byte* Bytes = bytes;
        internal readonly int Length = length;
        internal readonly int Soundtrack = soundtrack ? 1 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct OpusLength(int Frames, int Channels);
}