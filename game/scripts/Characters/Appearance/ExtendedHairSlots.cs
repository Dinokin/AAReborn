namespace AAReborn.Characters.Appearance;

internal readonly record struct HairPieceIndex(int Part, int Index);

internal readonly record struct ExtendedHairSlots(int Front, int Sides, int Back, int Extra)
{
    internal const int Count = 4;
    internal const byte LegacyFallback = 0;

    internal int At(int part)
    {
        return part switch
        {
            0 => Front,
            1 => Sides,
            2 => Back,
            3 => Extra,
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
    }

    internal ExtendedHairSlots With(int part, int slot)
    {
        return part switch
        {
            0 => this with { Front = slot },
            1 => this with { Sides = slot },
            2 => this with { Back = slot },
            3 => this with { Extra = slot },
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
    }

    internal int Resolve(int part, byte nativeSlot)
    {
        int extended = At(part);

        return extended == 0 ? nativeSlot : extended;
    }

    internal ExtendedHairSlots WithInheritedSlots(ExtendedHairSlots inherited)
    {
        return new(Front == 0 ? inherited.Front : Front, Sides == 0 ? inherited.Sides : Sides, Back == 0 ? inherited.Back : Back, Extra == 0 ? inherited.Extra : Extra);
    }
}
