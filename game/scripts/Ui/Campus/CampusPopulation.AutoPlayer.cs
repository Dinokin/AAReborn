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

    internal CampusActorLocation TransferPlayerControl(int previous, int next, CampusActorLocation previousLocation)
    {
        var nextLocation = _world.Locations.GetValueOrDefault(next, previousLocation);
        _world.PlaceTemporarily(previous, previousLocation);
        _world.SetMotion(previous, new(false, false));
        _world.Remove(next);
        if (_avatars.Remove(next, out var nextAvatar))
            nextAvatar?.QueueFree();

        return nextLocation;
    }
}
