public partial class CampusScreen
{
    private void BeginGustReaction(int partner)
    {
        int style = GameSession.Instance.Social.FightStyle(partner);
        var reactionGesture = (CampusGesture)((int)CampusGesture.FightReceive0 + FightGestureStyleStride * style);
        _population.SetMotion(
            partner,
            false,
            actionId: (int)CampusAction.GustOfWind,
            partner: _details.PlayerSeat,
            gesture: reactionGesture);
        var standing = CampusMotion.StandingGesture(_player);
        _avatar?.PlayGesture(standing);
    }
}
