using AAReborn.Formats.Original.ClassSaves;

namespace AAReborn.Gameplay.Class;

public sealed partial record ClassData
{
    internal NativeClassState? NativeState
    {
        get; init;
    }
}
