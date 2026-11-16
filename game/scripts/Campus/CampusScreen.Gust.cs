public partial class CampusScreen
{
    private void BeginGustReaction(int partner)
    {
        int style = ClassSaves.Instance.Social.FightStyle(partner);
        var gesture = (CampusGesture)((int)CampusGesture.FightReceive0 + FightGestureStyleStride * style);
        _population.SetMotion(
            partner,
            false,
            action: (int)CampusAction.GustOfWind,
            partner: _details.PlayerSeat,
            gesture: gesture);
        var standing = CampusMotion.StandingGesture(_player);
        _avatar?.PlayGesture(standing);
    }
}
