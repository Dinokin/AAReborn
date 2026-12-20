using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal static unsafe class MmdCameraMotion
{
    internal static Vector3? Apply(Camera3D camera, VmdMotion.CameraPose pose, ref VmdMotion.CameraPlacement shot)
    {
        VmdMotion.Native->Orbit(camera.GetInstanceId(), pose, ref shot);

        return shot.Count == 0 ? null : shot.Current;
    }
}