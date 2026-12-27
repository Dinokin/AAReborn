using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal static class CreatorThumbnailCamera
{
    private const float ThumbnailFrameScale = 0.6f;
    private const float SingleEyeFrameScale = 0.78f;
    private const float FaceFrameScale = 0.51f;
    private const float LipFrameScale = 0.44f;

    internal static Camera3D Create(Node3D model, CatalogThumbnailKind kind)
    {
        CatalogCameraFrame framing = CatalogFraming(model, kind)!.Value;
        Basis basis = kind == CatalogThumbnailKind.BackHair ? new Basis(Vector3.Up, Mathf.Pi) : Basis.Identity;
        Vector3 position = framing.Focus + basis.Z * framing.Distance;

        return new Camera3D
        {
            Fov = Mathf.RadToDeg(CharacterPreview.NativeVerticalFovRadians),
            Near = CharacterPreview.CameraNearPlane,
            Far = CharacterPreview.CameraFarPlane,
            Environment = CharacterDisplayEnvironment.Create(),
            Transform = new Transform3D(basis, position)
        };
    }

    private static CatalogCameraFrame? CatalogFraming(Node3D model, CatalogThumbnailKind kind)
    {
        if (kind == CatalogThumbnailKind.Outfit)
        {
            var creatorFocus = new Vector3(0, CharacterPreview.CreatorFocusHeight, 0);

            return new CatalogCameraFrame(creatorFocus, CharacterPreview.CreatorCameraDistance);
        }

        MeshInstance3D[] meshes = model.GetChildren().OfType<MeshInstance3D>().ToArray();

        if (meshes.Length == 0)
            return null;

        var hasDetail = false;

        if (kind is not (CatalogThumbnailKind.Face or CatalogThumbnailKind.General))
        {
            MeshInstance3D[] details = meshes.Where(DetailMesh).ToArray();

            if (details.Length > 0)
            {
                meshes = details;
                hasDetail = true;
            }

            bool DetailMesh(MeshInstance3D mesh)
            {
                var name = mesh.Name.ToString();

                return kind switch
                {
                    CatalogThumbnailKind.FrontHair or CatalogThumbnailKind.SideHair or CatalogThumbnailKind.BackHair or CatalogThumbnailKind.ExtraHair => name.StartsWith("A00_O_kami", StringComparison.Ordinal),
                    CatalogThumbnailKind.Eye => name.Contains("_O_meL", StringComparison.Ordinal),
                    CatalogThumbnailKind.Eyebrow => name.Contains("_mayu", StringComparison.Ordinal),
                    CatalogThumbnailKind.Lips => name.Contains("_kutibil", StringComparison.Ordinal),
                    CatalogThumbnailKind.Glasses => name.StartsWith("AS00_O_", StringComparison.Ordinal) || name.Contains("megane", StringComparison.OrdinalIgnoreCase),
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                };
            }
        }

        Aabb bounds = meshes[0].GetAabb();

        foreach (MeshInstance3D mesh in meshes.Skip(1))
        {
            Aabb meshBounds = mesh.GetAabb();
            bounds = bounds.Merge(meshBounds);
        }

        Vector3 focus = bounds.GetCenter();
        float width = bounds.Size.X;

        if (hasDetail && kind == CatalogThumbnailKind.Eyebrow)
        {
            // The brow mesh spans both sides of the face.
            width *= 0.5f;
            focus.X += width * 0.5f;
        }

        float frameScale = kind switch
        {
            CatalogThumbnailKind.Face => FaceFrameScale,
            CatalogThumbnailKind.Eye when hasDetail => SingleEyeFrameScale,
            CatalogThumbnailKind.Lips when hasDetail => LipFrameScale,
            _ => ThumbnailFrameScale
        };

        float distance = Mathf.Max(width, bounds.Size.Y) * frameScale / Mathf.Tan(CharacterPreview.NativeVerticalFovRadians * 0.5f) + bounds.Size.Z * 0.5f;

        return new CatalogCameraFrame(focus, distance);
    }

    private readonly record struct CatalogCameraFrame(Vector3 Focus, float Distance);
}