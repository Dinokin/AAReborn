using AAReborn.Characters.Rendering.Shared;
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
    Add = 0,
    Multiply = 1,
    Divide = 2
}

internal readonly record struct AauTransformSelector(string Model, string Name);

internal readonly record struct AauSrt(Vector3 Scale, Vector3 Rotation, Vector3 Translation)
{
    internal static readonly AauSrt Identity = new(Vector3.One, Vector3.Zero, Vector3.Zero);

    internal AauSrt ApplyMirroredChange(AauSrt previous, AauSrt edited)
    {
        var scale = new Vector3(Change(Scale.X, previous.Scale.X, edited.Scale.X), Change(Scale.Y, previous.Scale.Y, edited.Scale.Y), Change(Scale.Z, previous.Scale.Z, edited.Scale.Z));
        var rotation = new Vector3(Change(Rotation.X, previous.Rotation.X, edited.Rotation.X), Change(Rotation.Y, -previous.Rotation.Y, -edited.Rotation.Y), Change(Rotation.Z, -previous.Rotation.Z, -edited.Rotation.Z));
        var translation = new Vector3(Change(Translation.X, -previous.Translation.X, -edited.Translation.X), Change(Translation.Y, previous.Translation.Y, edited.Translation.Y), Change(Translation.Z, previous.Translation.Z, edited.Translation.Z));

        if (!scale.IsFinite() || !rotation.IsFinite() || !translation.IsFinite())
            throw new InvalidDataException("The mirrored transform exceeds the supported range.");

        return new AauSrt(scale, rotation, translation);

        static float Change(float original, float before, float after)
        {
            if (before == after)
                return original;

            if (original == before)
                return after;

            return (float)(original + ((double)after - before));
        }
    }

    internal AauSrt Adjust(AauSrt other, AauSliderOperation operation) => NativeAnimation.AdjustSlider(this, other, operation);

    internal Transform3D Transform(bool keepFrameInvertible) => NativeAnimation.ComposeSlider(this, keepFrameInvertible);
}