using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal static unsafe class MmdCameraMotion
{
    internal static Vector3? Apply(Camera3D camera, VmdMotion.CameraTrack track, float frame, ref VmdMotion.CameraPlacement shot)
    {
        shot.Group = VmdMotion.FocusGroup.Automatic;

        for (var i = 0; i < shot.ActorCount; i++)
        {
            ref readonly NativeSequence.Performer actor = ref shot.Actors[i];

            if (actor.FocusGroup == VmdMotion.FocusGroup.Manual && (actor.Bones[0] >= 0 || actor.Bones[1] >= 0))
            {
                shot.Group = VmdMotion.FocusGroup.Manual;

                break;
            }
        }

        VmdMotion.Native->Orbit(camera.GetInstanceId(), track.View, frame, ref shot);
        GC.KeepAlive(track);

        return shot.Count == 0 ? null : shot.Current;
    }
}