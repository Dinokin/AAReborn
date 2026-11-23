using Godot;

namespace AAReborn.Characters.Appearance;

[Flags]
internal enum AauTransformTarget
{
    Frame = 1,
    Bone = 2
}

internal enum AauSliderOperation
{
    Add,
    Multiply,
    Divide
}

internal readonly record struct AauTransformSelector(string Model, string Name);

internal readonly record struct AauSrt(Vector3 Scale, Vector3 Rotation, Vector3 Translation)
{
    private const float MinimumLiveFrameScale = 0.0001f;

    internal static readonly AauSrt Identity = new(Vector3.One, Vector3.Zero, Vector3.Zero);

    internal AauSrt Adjust(AauSrt other, AauSliderOperation operation)
    {
        var rotation = Rotation + other.Rotation;

        return operation switch
        {
            AauSliderOperation.Add => new(Scale + other.Scale, rotation, Translation + other.Translation),
            AauSliderOperation.Multiply => new(Scale * UnitWhenZero(other.Scale), rotation, Translation * UnitWhenZero(other.Translation)),
            AauSliderOperation.Divide => new(Scale / UnitWhenZero(other.Scale), rotation, Translation / UnitWhenZero(other.Translation)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    internal Transform3D Transform(bool keepFrameInvertible)
    {
        var rotation = Basis.FromEuler(Rotation, EulerOrder.Yxz);
        var axes = Scale;
        if (keepFrameInvertible)
        {
            // DEVIATION: original allows zero frame scale; now the Creator uses a tiny nonzero axis for preview only. Reason: Godot needs an invertible rig for animation and physics.
            axes = new(
                axes.X == 0 ? MinimumLiveFrameScale : axes.X,
                axes.Y == 0 ? MinimumLiveFrameScale : axes.Y,
                axes.Z == 0 ? MinimumLiveFrameScale : axes.Z);
        }

        return new Transform3D(rotation * Basis.FromScale(axes), Translation);
    }

    private static Vector3 UnitWhenZero(Vector3 vector)
    {
        float x = vector.X == 0 ? 1 : vector.X;
        float y = vector.Y == 0 ? 1 : vector.Y;
        float z = vector.Z == 0 ? 1 : vector.Z;

        return new Vector3(x, y, z);
    }
}
