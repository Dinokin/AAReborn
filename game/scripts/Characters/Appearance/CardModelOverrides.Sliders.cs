using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

internal enum AauModelGroup
{
    Invalid = -1,
    Face = 0,
    Skeleton = 1,
    Body = 2,
    Legs = 3,
    FrontHair = 4,
    SideHair = 5,
    BackHair = 6,
    ExtraHair = 7,
    FaceSliders = 8,
    Skirt = 9
}

internal readonly record struct AauSliderId(AauModelGroup Group, int Index);
internal readonly record struct AauSliderValue(AauSliderId Id, float Amount);
