using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Poser;

internal enum PoserItemKind : byte
{
    Object = 0,
    Character = 1,
    Light = 2,
    Camera = 3,
    Group = 4
}

internal enum PoserLightKind : byte
{
    Directional = 0,
    Point = 1,
    Spot = 2,
    Environment = 3
}

internal enum PoserLiquidCoverage : byte
{
    Off = 0,
    Light = 1,
    Medium = 2,
    Heavy = 3
}

internal readonly record struct PoserBodyEffects(bool Blood, bool MouthLiquid, PoserLiquidCoverage Coverage)
{
    internal PoserLiquidCoverage UpperBack { get; init; } = Coverage;
    internal PoserLiquidCoverage LowerFront { get; init; } = Coverage;
    internal PoserLiquidCoverage LowerBack { get; init; } = Coverage;
    internal PoserLiquidCoverage Head { get; init; }
    internal bool Mixed => Coverage != UpperBack || Coverage != LowerFront || Coverage != LowerBack;
}

internal sealed record PoserOutfit(string Name, byte Gender, WardrobeOutfit Outfit);

internal sealed record OutfitEdits
{
    internal static readonly OutfitEdits Default = new();
    internal OutfitGarments? Garments { get; init; }
    internal bool Outdoor { get; init; }
    internal ImmutableDictionary<string, bool> Meshes { get; init; } = ImmutableDictionary<string, bool>.Empty;
}

internal readonly record struct PropJoint(int Frame, int Bone, Transform3D Pose);

internal readonly record struct PoserPart(Vector3 Position, Vector3 Rotation, Vector3 Scale, bool Hidden)
{
    internal static readonly PoserPart Identity = new(Vector3.Zero, Vector3.Zero, Vector3.One, false);

    internal Transform3D Offset => new(Basis.FromEuler(Rotation * (Mathf.Pi / 180)) * Basis.FromScale(Scale), Position);

    internal static PoserPart FromOffset(Transform3D offset, bool hidden)
    {
        Vector3 scale = offset.Basis.Scale;

        if (!offset.IsFinite() || scale.X == 0 || scale.Y == 0 || scale.Z == 0)
            throw new InvalidDataException("Invalid prop transform.");

        Basis rotation = offset.Basis * Basis.FromScale(Vector3.One / scale);

        return new PoserPart(offset.Origin, rotation.GetEuler() * (180 / Mathf.Pi), scale, hidden);
    }
}

internal readonly record struct ActorLight(Color Tint, float Strength);
internal sealed record ActorLighting(ActorLight Ambient, ActorLight Shadow, ActorLight Rim);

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
    internal string ParentBone { get; init; } = "";
    internal ImmutableArray<PropJoint> PropJoints { get; init; } = [];
    internal ImmutableDictionary<int, PoserPart> Parts { get; init; } = ImmutableDictionary<int, PoserPart>.Empty;
    internal bool Hidden { get; init; }
    internal PoserItemKind Kind { get; init; }
    internal bool AnimatedCollision { get; init; }
    internal bool CanScale => Kind is PoserItemKind.Object or PoserItemKind.Character or PoserItemKind.Group;
    internal string Name { get; init; } = "";
    internal Vector3 Position { get; init; }
    internal Vector3 Rotation { get; init; }
    internal Vector3 Scale { get; init; } = Vector3.One;
    internal Vector3 Shear { get; init; }
    internal string Source { get; init; } = "";
    internal string HostSource { get; init; } = "";
    internal PoserPose Pose { get; init; } = new();
    internal ActorLighting? Lighting { get; init; }
    internal PoserFaceOptions FaceOptions { get; init; } = PoserFaceOptions.Default;
    internal PoserBodyEffects BodyEffects { get; init; }
    internal int CustomSlot { get; init; } = -1;
    internal int OutfitKey => CustomSlot < 0 ? (int)Outfit : CharacterAppearanceState.OutfitSlotCount + CustomSlot;
    internal ImmutableDictionary<int, OutfitEdits> OutfitChanges { get; init; } = ImmutableDictionary<int, OutfitEdits>.Empty;
    internal OutfitEdits CurrentOutfit => OutfitChanges.GetValueOrDefault(OutfitKey, OutfitEdits.Default);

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
    internal Vector2I Output { get; init; } = new(1920, 1080);

    internal Transform3D LocalTransform => new(Basis.FromEuler(Rotation * (Mathf.Pi / 180)) * new Basis(new Vector3(Scale.X, 0, 0), new Vector3(Shear.X, Scale.Y, 0), new Vector3(Shear.Y, Shear.Z, Scale.Z)), Position);

    internal bool RequiresWardrobeChange(PoserItem next)
    {
        if (StyleIndex != next.StyleIndex || Outfit != next.Outfit || Clothing != next.Clothing || CustomSlot != next.CustomSlot)
            return true;

        if (OutfitChanges == next.OutfitChanges)
            return false;

        OutfitEdits previous = CurrentOutfit;
        OutfitEdits current = next.CurrentOutfit;

        return previous.Garments != current.Garments || previous.Outdoor != current.Outdoor;
    }

    internal PoserItem RelativeTo(Guid parentId, Transform3D local)
    {
        LocalComponents components = Decompose(local);

        return this with
        {
            ParentId = parentId,
            ParentBone = parentId == ParentId ? ParentBone : "",
            Position = components.Position,
            Rotation = components.Rotation,
            Scale = components.Scale,
            Shear = components.Shear
        };
    }

    internal static LocalComponents Decompose(Transform3D local)
    {
        // A rotated child under a nonuniformly scaled parent can need shear to keep its world pose.
        Basis axes = local.Basis.Orthonormalized();

        if (axes.Determinant() < 0)
            axes.X = -axes.X;

        Basis stretch = axes.Transposed() * local.Basis;

        return new LocalComponents(local.Origin, axes.GetEuler() * (180 / Mathf.Pi), new Vector3(stretch.X.X, stretch.Y.Y, stretch.Z.Z), new Vector3(stretch.Y.X, stretch.Z.X, stretch.Z.Y));
    }

    internal readonly record struct LocalComponents(Vector3 Position, Vector3 Rotation, Vector3 Scale, Vector3 Shear);
}