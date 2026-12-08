using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal static class MmdCameraMotion
{
    internal static void Apply(Camera3D camera, VmdMotion.CameraPose pose, float translationScale, Transform3D placement)
    {
        // MMD negates its orbit angles before the model-space Z reflection.
        var orbit = Basis.FromEuler(new Vector3(pose.Rotation.X, pose.Rotation.Y, -pose.Rotation.Z), EulerOrder.Yxz);
        float distance = -pose.Distance * translationScale;
        var target = MmdBodyMotion.ToScenePosition(pose.Target) * translationScale;
        if (!pose.Perspective && distance < 0)
            orbit = new(-orbit.X, -orbit.Y, orbit.Z);

        camera.Transform = (placement * new Transform3D(orbit, target + orbit.Z * distance)).Orthonormalized();

        var aspect = pose.Perspective ? Camera3D.KeepAspectEnum.Height : Camera3D.KeepAspectEnum.Width;
        if (camera.KeepAspect != aspect)
            camera.KeepAspect = aspect;

        // MMD's orthographic projection uses -2 / signed distance horizontally and multiplies by aspect vertically.
        // DEVIATION: original divides by zero at zero distance; now use the near-plane distance as width. Reason: keep the projection finite.
        if (pose.Perspective)
            camera.SetPerspective(pose.Fov, camera.Near, camera.Far);
        else
            camera.SetOrthogonal(distance == 0 ? camera.Near : Mathf.Abs(distance) * placement.Basis.X.Length(), camera.Near, camera.Far);
    }
}
