using AAReborn.Characters.Rendering.LowDetail;

namespace AAReborn.Ui.Campus;

public partial class CampusPopulation
{
    private CampusAvatar? _autoPlayerAvatar;
    private bool _wasAutomated;

    private void RefreshRemovedAutoPlayer()
    {
        _wasAutomated = false;

        if (_autoPlayerAvatar is { } avatar)
            ApplyPlayerMotion(avatar);
    }

    internal void SetAutoPlayerAvatar(CampusAvatar? avatar)
    {
        if (avatar == _autoPlayerAvatar && _wasAutomated == _world.HasAutoPlayer)
            return;

        _wasAutomated = _world.HasAutoPlayer;
        _autoPlayerAvatar = avatar;

        if (avatar is not null && _world.HasAutoPlayer)
            ApplyPlayerMotion(avatar);
    }

    private void ApplyPlayerMotion(CampusAvatar avatar, bool selectGesture = false)
    {
        avatar.ApplyMotion(_world.Motion(_details.PlayerSeat), selectGesture);
    }
}