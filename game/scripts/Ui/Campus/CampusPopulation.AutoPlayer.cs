using AAReborn.Characters.Rendering.LowDetail;

namespace AAReborn.Ui.Campus;

public partial class CampusPopulation
{
    private CampusAvatar? _autoPlayerAvatar;
    private void RefreshRemovedAutoPlayer()
    {
        if (_autoPlayerAvatar is { } avatar)
            ApplyPlayerMotion(avatar);
    }

    internal void SetAutoPlayerAvatar(CampusAvatar? avatar)
    {
        _autoPlayerAvatar = avatar;
        if (avatar is not null && _world.HasAutoPlayer)
        {
            ApplyPlayerMotion(avatar);
        }
    }

    private void ApplyPlayerMotion(CampusAvatar avatar)
    {
        var motion = _world.Motion(_details.PlayerSeat);
        _world.PlayerTravel.ApplyActorMotion(motion, motion.Gesture is { } gesture && avatar.HasGesture(gesture));
        avatar.ApplyMotion(motion);
    }
}
