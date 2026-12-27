using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeAudio
{
    private static readonly Api* Runtime = (Api*)NativeApi.Audio;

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

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct OpusSource(byte* bytes, int length, bool soundtrack)
    {
        internal readonly byte* Bytes = bytes;
        internal readonly int Length = length;
        internal readonly int Soundtrack = soundtrack ? 1 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct OpusLength(int Frames, int Channels);

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<in OpusSource, short*, int, ulong, OpusLength> ReadOpus;
    }
}