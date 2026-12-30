using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal readonly record struct CameraLens(float Fov, float FocusDistance, float BlurStrength);

internal static class PoserCamera
{
    internal const uint EditorLayer = 1u << 19;

    internal static MeshInstance3D CameraMarker(PoserItem item) => new()
    {
        Mesh = Frustum(item),
        Layers = EditorLayer,
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
    };

    internal static ImmediateMesh Frustum(PoserItem item)
    {
        const float depth = 1.6f;
        float halfHeight = depth * Mathf.Tan(Mathf.DegToRad(item.Fov) / 2);
        float halfWidth = halfHeight * item.Output.X / item.Output.Y;

        Vector3[] corners =
        [
            new(-halfWidth, halfHeight, -depth),
            new(halfWidth, halfHeight, -depth),
            new(halfWidth, -halfHeight, -depth),
            new(-halfWidth, -halfHeight, -depth)
        ];

        var mesh = new ImmediateMesh();

        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color("e7b877")
        };

        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, material);

        for (var corner = 0; corner < corners.Length; corner++)
        {
            mesh.SurfaceAddVertex(Vector3.Zero);
            mesh.SurfaceAddVertex(corners[corner]);
            mesh.SurfaceAddVertex(corners[corner]);
            mesh.SurfaceAddVertex(corners[(corner + 1) % corners.Length]);
        }

        mesh.SurfaceEnd();

        return mesh;
    }

    internal static void ApplyCameraLens(Camera3D camera, PoserItem item, ref CameraLens? applied)
    {
        CameraLens? previous = applied;
        applied = new CameraLens(item.Fov, item.FocusDistance, item.BlurStrength);

        if (previous is null)
        {
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.KeepAspect = Camera3D.KeepAspectEnum.Height;
        }

        if (previous?.Fov != item.Fov)
            camera.Fov = item.Fov;

        if (previous?.BlurStrength == item.BlurStrength && (item.BlurStrength == 0 || previous.Value.FocusDistance == item.FocusDistance))
            return;

        if (item.BlurStrength == 0)
        {
            camera.Attributes = null;

            return;
        }

        const float sharpHalfWidthRatio = 0.05f;
        const float blurTransitionRatio = 0.25f;

        CameraAttributesPractical lens = camera.Attributes as CameraAttributesPractical ??
            new CameraAttributesPractical
            {
                DofBlurNearEnabled = true,
                DofBlurFarEnabled = true
            };

        float transition = item.FocusDistance * blurTransitionRatio;
        lens.DofBlurNearDistance = item.FocusDistance * (1 - sharpHalfWidthRatio);
        lens.DofBlurFarDistance = item.FocusDistance * (1 + sharpHalfWidthRatio);
        lens.DofBlurNearTransition = transition;
        lens.DofBlurFarTransition = transition;
        lens.DofBlurAmount = item.BlurStrength;
        camera.Attributes = lens;
    }

    internal static void RestoreCamera(Camera3D camera, Camera3D? editor, bool clearLens = true)
    {
        if (clearLens)
            camera.Attributes = null;

        if (editor is null)
            return;

        camera.GlobalTransform = editor.GlobalTransform;
        camera.Projection = editor.Projection;
        camera.Fov = editor.Fov;
    }
}