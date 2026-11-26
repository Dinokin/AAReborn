using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private bool _playerSlapPose;

    private bool OpenPublicSlap(int initiator, NpcPlan plan)
    {
        if (plan is not { Action: (int)CampusAction.PublicSlap } || plan.TargetSeat != _details.PlayerSeat ||
            _map.Visible || InDoorway || Travel.PursuitSeat is not null ||
            !GameSession.Instance.Social.CanBeginManualPublicSlap(initiator, _details.PlayerSeat))
        {
            return false;
        }

        return OpenConversation(initiator, publicSlap: true);
    }

    private bool ClosePublicSlap(CampusConversation conversation)
    {
        if (!conversation.PublicSlapCompleted)
        {
            return false;
        }

        _autonomy?.CompleteManualSlapPrompt(conversation.PartnerSeat);
        ShowFallenPlayer();

        return true;
    }

    private void ShowFallenPlayer()
    {
        PlayPlayerGesture(CampusGesture.FightFall);
        _playerSlapPose = true;
    }

    private void UpdatePublicSlapPose()
    {
        if (!_playerSlapPose || _autonomy?.IsPlayerSlapRecovering == true)
        {
            return;
        }

        _avatar?.ClearGesture();
        _playerSlapPose = false;
        RefreshHud();
    }
}
