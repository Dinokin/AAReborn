using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Rendering.Characters.Mmd;

internal static unsafe class MmdCameraMotion
{
    internal static bool CrossesCut(VmdMotion.CameraTrack track, double from, float to)
    {
        VmdMotion.TrackView view = track.View;
        bool cut = NativeMmd.Runtime->Cut(&view, from, to) != 0;
        GC.KeepAlive(track);

        return cut;
    }

    internal static Vector3? Apply(ulong cameraId, VmdMotion.CameraTrack track, float frame, ref NativeMmd.CameraPlacement shot)
    {
        NativeMmd.Runtime->Orbit(cameraId, track.View, frame, ref shot);
        GC.KeepAlive(track);

        return shot.Count == 0 ? null : shot.Current;
    }
}