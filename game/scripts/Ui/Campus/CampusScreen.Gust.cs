using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private void BeginGustReaction(int partner)
    {
        int style = GameSession.Instance.Social.FightStyle(partner);
        CampusGesture reactionGesture = CampusAutonomy.FightReceive(style);

        _world.SetMotion(partner, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.GustOfWind,
            Partner = _details.PlayerSeat,
            Gesture = reactionGesture
        });

        StopPlayerRunning();
        _avatar?.ClearGesture();
    }
}