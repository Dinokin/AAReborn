using System.Globalization;

namespace AAReborn.Content.Original;

internal static class CampusRoomId
{
    internal const int PublicRoomCount = 40;
    private const int LastPrivateRoom = 60;

    internal static bool IsPrivateRoom(int roomId)
    {
        return roomId is >= PublicRoomCount and <= LastPrivateRoom;
    }

    internal static bool TryRead(string text, out int roomId)
    {
        return int.TryParse(
            text,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out roomId) && roomId is >= 0 and < PublicRoomCount;
    }
}
