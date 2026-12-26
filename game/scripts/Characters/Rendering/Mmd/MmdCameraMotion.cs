using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal static unsafe class MmdCameraMotion
{
    internal static Vector3? Apply(ulong cameraId, VmdMotion.CameraTrack track, float frame, ref VmdMotion.CameraPlacement shot)
    {
        VmdMotion.Native->Orbit(cameraId, track.View, frame, ref shot);
        GC.KeepAlive(track);

        return shot.Count == 0 ? null : shot.Current;
    }
}