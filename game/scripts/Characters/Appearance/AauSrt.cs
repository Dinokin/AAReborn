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

    internal AauSrt ApplyMirroredChange(AauSrt previous, AauSrt edited)
    {
        var scale = new Vector3(Change(Scale.X, previous.Scale.X, edited.Scale.X), Change(Scale.Y, previous.Scale.Y, edited.Scale.Y), Change(Scale.Z, previous.Scale.Z, edited.Scale.Z));
        var rotation = new Vector3(Change(Rotation.X, previous.Rotation.X, edited.Rotation.X), Change(Rotation.Y, -previous.Rotation.Y, -edited.Rotation.Y), Change(Rotation.Z, -previous.Rotation.Z, -edited.Rotation.Z));
        var translation = new Vector3(Change(Translation.X, -previous.Translation.X, -edited.Translation.X), Change(Translation.Y, previous.Translation.Y, edited.Translation.Y), Change(Translation.Z, previous.Translation.Z, edited.Translation.Z));
        if (!scale.IsFinite() || !rotation.IsFinite() || !translation.IsFinite())
            throw new InvalidDataException("The mirrored transform exceeds the supported range.");

        return new(scale, rotation, translation);

        static float Change(float original, float before, float after)
        {
            if (before == after)
                return original;
            if (original == before)
                return after;

            return (float)(original + ((double)after - before));
        }
    }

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
