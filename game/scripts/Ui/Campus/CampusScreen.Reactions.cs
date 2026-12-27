using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private bool _playerSlapPose;

    private bool OpenPublicSlap(int initiator, NpcPlan plan)
    {
        if (_map.Visible || !_simulation.CanOpenPublicSlap(initiator, plan))
            return false;

        return OpenConversation(initiator, new ConversationPresentation(CampusContactKind.PublicSlap));
    }

    private void ShowFallenPlayer()
    {
        PlayPlayerGesture(CampusGesture.FightFall);
        _playerSlapPose = true;
    }

    private void UpdatePublicSlapPose()
    {
        if (!_playerSlapPose || _autonomy?.IsPlayerRecoveringFromFall == true)
            return;

        _avatar?.ClearGesture();
        _playerSlapPose = false;
        RefreshHud();
    }

    private void BeginGustReaction(int partner)
    {
        _simulation.BeginGustReaction(partner);
        StopPlayerRunning();
        _avatar?.ClearGesture();
    }

    private void FinishDismissal()
    {
        if (_world?.PlayerTravel.FinishDismissal() != true)
            return;

        RefreshSimulationReservations();
        RefreshHud();
    }
}