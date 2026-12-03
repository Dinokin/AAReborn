using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed class MmdCameraMotion(Camera3D camera, float translationScale)
{
    internal void Apply(VmdMotion.CameraPose pose)
    {
        // MMD negates its orbit angles before the model-space Z reflection.
        var orbit = Basis.FromEuler(new Vector3(pose.Rotation.X, pose.Rotation.Y, -pose.Rotation.Z), EulerOrder.Yxz);
        float distance = -pose.Distance * translationScale;
        var target = MmdBodyMotion.ToScenePosition(pose.Target) * translationScale;
        if (!pose.Perspective && distance < 0)
            orbit = new(-orbit.X, -orbit.Y, orbit.Z);

        camera.Transform = new(orbit, target + orbit.Z * distance);

        var aspect = pose.Perspective ? Camera3D.KeepAspectEnum.Height : Camera3D.KeepAspectEnum.Width;
        if (camera.KeepAspect != aspect)
            camera.KeepAspect = aspect;

        // MMD's orthographic projection uses -2 / signed distance horizontally and multiplies by aspect vertically.
        // DEVIATION: original divides by zero at zero distance; now use the near-plane distance as width. Reason: keep the projection finite.
        if (pose.Perspective)
            camera.SetPerspective(pose.Fov, camera.Near, camera.Far);
        else
            camera.SetOrthogonal(distance == 0 ? camera.Near : Mathf.Abs(distance), camera.Near, camera.Far);
    }
}
