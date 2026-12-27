using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair => CurrentLook.EditedExtraHair;
    internal string? EditedHairHighlight => CurrentLook.EditedHairHighlight;

    internal string HairHighlight
    {
        get
        {
            if (EditedHairHighlight is { } edited)
                return edited;

            ReadImportedEyesAndHair();

            return _importedHairHighlight;
        }
    }

    internal void SetHairHighlight(string filename)
    {
        ReadImportedEyesAndHair();
        string name = filename.Replace('\\', '/');
        CurrentLook.EditedHairHighlight = name.Equals(_importedHairHighlight, StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private AauExtraHair[] ImportedExtraHair(int part)
    {
        ReadImportedEyesAndHair();

        return _importedExtraHair?.GetValueOrDefault(part) ?? [];
    }

    internal IReadOnlyList<AauExtraHair> ExtraHair(int part) => EditedExtraHair is { } edits && edits.TryGetValue(part, out ImmutableArray<AauExtraHair> layers) ? layers : ImportedExtraHair(part);

    internal void AddExtraHair(int part, int slot)
    {
        const byte neutralAdjustment = 50;
        SetExtraHair(part, ExtraHair(part).Count, new AauExtraHair(checked((byte)slot), 0, neutralAdjustment));
    }

    internal void SetExtraHair(int part, int index, AauExtraHair? piece)
    {
        if ((uint)part >= AauExtraHair.PartCount)
            throw new ArgumentOutOfRangeException(nameof(part));

        AauExtraHair[] imported = ImportedExtraHair(part);
        ImmutableDictionary<int, ImmutableArray<AauExtraHair>> edits = EditedExtraHair ?? ImmutableDictionary<int, ImmutableArray<AauExtraHair>>.Empty;
        ImmutableArray<AauExtraHair> layers = edits.TryGetValue(part, out ImmutableArray<AauExtraHair> edited) ? edited : ImmutableCollectionsMarshal.AsImmutableArray(imported);

        if (piece is null)
            layers = layers.RemoveAt(index);
        else if (index == layers.Length)
            layers = layers.Add(piece);
        else if (layers[index] != piece)
            layers = layers.SetItem(index, piece);
        else
            return;

        edits = layers.AsSpan().SequenceEqual(imported) ? edits.Remove(part) : edits.SetItem(part, layers);
        CurrentLook.EditedExtraHair = edits.IsEmpty ? null : edits;
    }

    private static bool SameExtraHair(ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? first, ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? second)
    {
        if (ReferenceEquals(first, second))
            return true;

        if (first is null || second is null || first.Count != second.Count)
            return false;

        foreach ((int part, ImmutableArray<AauExtraHair> layers) in first)
        {
            if (!second.TryGetValue(part, out ImmutableArray<AauExtraHair> other) || (layers != other && !layers.AsSpan().SequenceEqual(other.AsSpan())))
                return false;
        }

        return true;
    }
}