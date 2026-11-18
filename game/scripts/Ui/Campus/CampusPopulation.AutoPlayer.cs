using Godot;

public partial class CampusPopulation
{
    private CampusAvatar? _autoPlayerAvatar;
    internal bool HasAutoPlayer
    {
        get
        {
            return _world.Locations.ContainsKey(_details.PlayerSeat);
        }
    }

    internal void SetAutoPlayer(bool enabled, int roomId, Transform3D pose)
    {
        int player = _details.PlayerSeat;
        if (enabled)
        {
            var location = new CampusActorLocation(roomId, pose);
            _world.TryAdd(player, location);
            SchoolDay.EnterRoom(player, roomId);
        }
        else if (_world.Remove(player))
        {
            if (_autoPlayerAvatar is { } avatar)
            {
                avatar.ApplyMotion(_world.Motion(player));
            }
        }
    }

    internal void RefreshAutoPlayerPose(int roomId, Transform3D pose)
    {
        if (HasAutoPlayer)
        {
            Move(_details.PlayerSeat, roomId, pose);
        }
    }

    internal void SetAutoPlayerAvatar(CampusAvatar? avatar)
    {
        _autoPlayerAvatar = avatar;
        if (avatar is not null && HasAutoPlayer)
        {
            avatar.ApplyMotion(_world.Motion(_details.PlayerSeat));
        }
    }
}
