using Godot;

public partial class CampusPopulation
{
    private CampusAvatar? _autoPlayerAvatar;
    internal bool HasAutoPlayer
    {
        get
        {
            return _locations.ContainsKey(_details.PlayerSeat);
        }
    }

    internal void SetAutoPlayer(bool enabled, int room, Transform3D pose)
    {
        int player = _details.PlayerSeat;
        if (enabled)
        {
            var location = new CampusActorLocation(room, pose);
            _locations.TryAdd(player, location);
            SchoolDay.EnterRoom(player, room);
        }
        else if (_locations.Remove(player))
        {
            _motions.Remove(player);
            if (_autoPlayerAvatar is { } avatar)
            {
                ApplyMotion(player, avatar);
            }
        }
    }

    internal void RefreshAutoPlayerPose(int room, Transform3D pose)
    {
        if (HasAutoPlayer)
        {
            Move(_details.PlayerSeat, room, pose);
        }
    }

    internal void SetAutoPlayerAvatar(CampusAvatar? avatar)
    {
        _autoPlayerAvatar = avatar;
        if (avatar is not null && HasAutoPlayer)
        {
            ApplyMotion(_details.PlayerSeat, avatar);
        }
    }
}

