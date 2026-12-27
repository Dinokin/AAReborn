using System.Runtime.CompilerServices;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;

namespace AAReborn.Poser;

internal readonly record struct PoserFaceAdjustments
{
    internal const int Count = (int)FaceAdjustment.HighlightRight + 1;
    private readonly Offsets _offsets;

    internal PoserFaceAdjustments(in Offsets offsets) => _offsets = offsets;

    internal float this[FaceAdjustment field] => _offsets[(int)field];
    internal bool IsNeutral => !AsSpan(this).ContainsAnyExcept(0f);

    // Inline arrays do not implement value equality, which pose history relies on.
    public bool Equals(PoserFaceAdjustments other) => AsSpan(this).SequenceEqual(AsSpan(other));

    internal static ReadOnlySpan<float> AsSpan(in PoserFaceAdjustments adjustments) => adjustments._offsets;

    internal PoserFaceAdjustments With(FaceAdjustment field, float amount)
    {
        Offsets edited = _offsets;
        edited[(int)field] = amount;

        return new PoserFaceAdjustments(edited);
    }

    internal PoserFaceAdjustments ResetPresets(PhotoFaceSettings before, PhotoFaceSettings after)
    {
        Offsets edited = _offsets;

        if (before.Expression.Brow != after.Expression.Brow)
            edited[..(int)FaceAdjustment.SquintLeft].Clear();

        if (before.Expression.Eyes != after.Expression.Eyes)
            edited[(int)FaceAdjustment.SquintLeft..(int)FaceAdjustment.MouthOpening].Clear();

        if (before.Expression.Mouth != after.Expression.Mouth)
            edited[(int)FaceAdjustment.MouthOpening..(int)FaceAdjustment.Tears].Clear();

        return new PoserFaceAdjustments(edited);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();

        foreach (float offset in AsSpan(this))
            hash.Add(offset);

        return hash.ToHashCode();
    }

    [InlineArray(Count)]
    internal struct Offsets
    {
        private float _first;
    }
}