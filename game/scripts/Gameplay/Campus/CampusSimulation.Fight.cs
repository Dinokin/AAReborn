using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusSimulation
{
    private bool _fightImpact;
    private CampusManualFight? Fight { get; set; }
    internal CampusManualFight? ActiveFight => Fight is { InProgress: true } fight ? fight : null;

    internal CampusGesture BeginFight(CampusSocialOutcome outcome)
    {
        Fight = new CampusManualFight(_session.Social, outcome, Details.PlayerSeat);
        _fightImpact = false;
        PlayerBusy = true;
        int player = Details.PlayerSeat;
        int partner = Fight.Partner;

        World.SetMotion(partner, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = player,
            Gesture = CampusAutonomy.FightStance(_session.Social.FightStyle(partner))
        });

        return CampusAutonomy.FightStance(_session.Social.FightStyle(player));
    }

    internal bool? ResolveFightImpact()
    {
        _fightImpact = true;

        if (Fight!.ResolveImpact() is not { } winner)
            return null;

        int player = Details.PlayerSeat;

        if (winner != player)
            return true;

        World.SetMotion(Fight.Partner, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.Fight,
            Partner = player,
            Gesture = CampusGesture.FightFall
        });

        return false;
    }

    internal void FinishFightPresentation()
    {
        Fight!.FinishPresentation();
        PlayerBusy = false;
    }

    internal void EndFightWithoutReply()
    {
        CampusManualFight fight = Fight!;
        ClearFight();
        World.SetMotion(fight.Partner, new CampusActorMotion(false));
        fight.EndConversation();
    }

    private void ClearFight()
    {
        Fight = null;
        _fightImpact = false;
    }
}