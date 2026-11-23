using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private void BeginGustReaction(int partner)
    {
        int style = GameSession.Instance.Social.FightStyle(partner);
        var reactionGesture = CampusAutonomy.FightReceive(style);
        _world.SetMotion(partner, new(false)
        {
            Action = (int)CampusAction.GustOfWind,
            Partner = _details.PlayerSeat,
            Gesture = reactionGesture
        });
        SetPlayerRunning(false);
        _avatar?.ClearGesture();
    }
}
