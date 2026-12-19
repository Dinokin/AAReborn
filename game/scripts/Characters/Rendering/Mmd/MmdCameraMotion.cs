using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal static unsafe class MmdCameraMotion
{
    internal static void Apply(Camera3D camera, VmdMotion.CameraPose pose, float translationScale, Transform3D placement)
    {
        float width = VmdMotion.Native->Orbit(&pose, translationScale, &placement);
        camera.Transform = placement;
        Camera3D.KeepAspectEnum aspect = pose.Perspective ? Camera3D.KeepAspectEnum.Height : Camera3D.KeepAspectEnum.Width;

        if (camera.KeepAspect != aspect)
            camera.KeepAspect = aspect;

        // MMD's orthographic projection uses -2 / signed distance horizontally and multiplies by aspect vertically.
        // DEVIATION: original divides by zero at zero distance; now use the near-plane distance as width. Reason: keep the projection finite.
        if (pose.Perspective)
            camera.SetPerspective(pose.Fov, camera.Near, camera.Far);
        else
            camera.SetOrthogonal(width == 0 ? camera.Near : width, camera.Near, camera.Far);
    }
}