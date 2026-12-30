namespace AAReborn.Characters.Appearance;

internal enum CampusFootwearMode
{
    Indoor = 0,
    Outdoor = 1,
    SocksOnly = 2,
    Barefoot = 3
}

internal static class OriginalCampusFootwear
{
    // Native 0x4E0DC0 maps rooms to indoor, outdoor, sock-only or barefoot footwear.
    private static readonly byte[] RoomFootwear =
    [
        1,
        1,
        1,
        1,
        2,
        2,
        3,
        3,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        1,
        1,
        0,
        0,
        3,
        1,
        1,
        3,
        0,
        0,
        0,
        2,
        1,
        1,
        1,
        1,
        1,
        1,
        1,
        2,
        2,
        3,
        3,
        0,
        0,
        0,
        0,
        2,
        1
    ];

    internal static CampusFootwearMode ForRoom(int room) => (uint)room < RoomFootwear.Length ? (CampusFootwearMode)RoomFootwear[room] : CampusFootwearMode.Indoor;
}