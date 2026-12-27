using Godot;

namespace AAReborn.Characters.Creator;

internal enum CoverBadgeCorner : byte
{
    None = 0,
    TopLeft = 1,
    TopRight = 2,
    BottomLeft = 3,
    BottomRight = 4
}

internal readonly record struct CoverStyle(CoverBadgeCorner Badge, bool CharacterName, string Font)
{
    internal const int DefaultSize = 25;
    internal const int DefaultRotation = -10;
    internal int NameSize { get; init; } = DefaultSize;
    internal Vector2I Position { get; init; } = new(16, 220);
    internal int Rotation { get; init; } = DefaultRotation;
    internal bool HasOverlay => Badge != CoverBadgeCorner.None || CharacterName;
    internal uint NameColor { get; init; } = uint.MaxValue;
    internal static CoverStyle Default => new(CoverBadgeCorner.None, false, "");
}