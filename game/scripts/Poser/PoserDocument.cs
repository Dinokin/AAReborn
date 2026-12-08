using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Poser;

internal enum PoserItemKind : byte
{
    Object = 0,
    Character = 1,
    Light = 2,
    Camera = 3,
    Effect = 4,
    Group = 5,
    Surface = 6,
    Haze = 7
}

internal enum PoserLightKind : byte
{
    Directional = 0,
    Point = 1,
    Spot = 2,
    Environment = 3
}

internal sealed record PoserItem
{
    internal const int MinimumOutputDimension = 2;
    internal const int MaximumOutputDimension = 8192;
    internal const float MinimumFov = 1;
    internal const float MaximumFov = 178;
    internal const float CameraFarDistance = 10_000f;
    internal const float MinimumFocusDistance = 0.05f;
    internal const float DefaultFocusDistance = 35f;
    internal const float DefaultLightRange = 35f;

    internal Guid Id { get; init; } = Guid.NewGuid();
    internal Guid ParentId { get; init; }
    internal bool Hidden { get; init; }
    internal bool Movable { get; init; }
    internal PoserItemKind Kind { get; init; }
    internal bool CanScale => Kind is PoserItemKind.Object or PoserItemKind.Character or PoserItemKind.Group or PoserItemKind.Effect or PoserItemKind.Surface or PoserItemKind.Haze;
    internal string Name { get; init; } = "";
    internal Vector3 Position { get; init; }
    internal Vector3 Rotation { get; init; }
    internal Vector3 Scale { get; init; } = Vector3.One;
    internal Vector3 Shear { get; init; }
    internal string Source { get; init; } = "";
    internal string HostSource { get; init; } = "";
    internal PoserPose Pose { get; init; } = new();
    internal int StyleIndex { get; init; }
    internal WardrobeSlot Outfit { get; init; } = WardrobeSlot.Uniform;
    internal ClothingPreviewState Clothing { get; init; } = ClothingPreviewState.Dressed;
    internal PoserLightKind LightKind { get; init; }
    internal bool CastShadows { get; init; } = true;
    internal Color LightColor { get; init; } = Colors.White;
    internal float Intensity { get; init; } = 1f;
    internal float LightRange { get; init; } = DefaultLightRange;
    internal float Fov { get; init; } = 45f;
    internal float FocusDistance { get; init; } = DefaultFocusDistance;
    internal float BlurStrength { get; init; }
    internal const float MaximumHazeDensity = 0.1f;
    internal float HazeDensity { get; init; } = 0.008f;
    internal Vector2I Output { get; init; } = new(1920, 1080);
    internal PoserEffectSettings? Effect { get; init; }
    internal PoserSurfaceSettings? Surface { get; init; }

    internal Transform3D LocalTransform => new(Basis.FromEuler(Rotation * (Mathf.Pi / 180)) * new Basis(
        new Vector3(Scale.X, 0, 0), new Vector3(Shear.X, Scale.Y, 0), new Vector3(Shear.Y, Shear.Z, Scale.Z)), Position);

    internal PoserItem RelativeTo(Guid parentId, Transform3D local)
    {
        // A rotated child under a nonuniformly scaled parent can need shear to keep its world pose.
        var axes = local.Basis.Orthonormalized();
        if (axes.Determinant() < 0)
            axes.X = -axes.X;
        var stretch = axes.Transposed() * local.Basis;

        return this with
        {
            ParentId = parentId,
            Position = local.Origin,
            Rotation = axes.GetEuler() * (180 / Mathf.Pi),
            Scale = new(stretch.X.X, stretch.Y.Y, stretch.Z.Z),
            Shear = new(stretch.Y.X, stretch.Z.X, stretch.Z.Y)
        };
    }

    internal static bool IsDocumentSource(string source)
    {
        return source.StartsWith("content://", StringComparison.Ordinal);
    }
}
