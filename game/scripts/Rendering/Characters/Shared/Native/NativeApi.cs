using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeApi
{
    private const int ApiVersion = 61;
    private const string Service = "AARemakeAnimation";
    private static readonly Api* Runtime = Load();

    internal static nint Animation => Runtime->Animation;
    internal static nint Rig => Runtime->Rig;
    internal static nint Face => Runtime->Face;
    internal static nint Model => Runtime->Model;
    internal static nint Rendering => Runtime->Rendering;
    internal static nint Playback => Runtime->Playback;
    internal static nint Physics => Runtime->Physics;
    internal static nint Campus => Runtime->Campus;
    internal static nint Mmd => Runtime->Mmd;
    internal static nint Sequence => Runtime->Sequence;
    internal static nint Encounter => Runtime->Encounter;
    internal static nint Audio => Runtime->Audio;
    internal static nint Compression => Runtime->Compression;

    private static Api* Load()
    {
        if (!Engine.HasSingleton(Service))
            throw new InvalidOperationException("Use the remake's Godot editor or template built by native/build.py.");

        var api = (Api*)Engine.GetSingleton(Service).Call("get_api", ApiVersion).AsInt64();

        if (api == null)
            throw new InvalidOperationException("Rebuild the remake's Godot native module.");

        return api;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal nint Animation;
        internal nint Rig;
        internal nint Face;
        internal nint Model;
        internal nint Rendering;
        internal nint Playback;
        internal nint Physics;
        internal nint Campus;
        internal nint Mmd;
        internal nint Sequence;
        internal nint Encounter;
        internal nint Audio;
        internal nint Compression;
    }
}