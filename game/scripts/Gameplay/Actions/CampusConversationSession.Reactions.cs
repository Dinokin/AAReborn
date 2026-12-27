using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusConversationSession
{
    private const double PublicSlapCompletionDelaySeconds = 10;
    private ManualInterventionPhase _manualInterventionPhase;
    private CampusManualSlap? _manualSlap;
    private double _publicSlapElapsed;

    internal bool PublicSlap { get; private set; }
    internal bool PublicSlapCompleted => _manualSlap?.Completed == true;
    internal bool PublicSlapActive => _manualSlap is { Completed: false };
    internal bool IsManualIntervention => ManualIntervention is { ActionId: not (int)CampusAction.ContestConversation };
    internal bool ManualInterventionActive => IsManualIntervention && ManualIntervention is { Completed: false, Cancelled: false };
    internal int ManualInterventionPartner => ManualIntervention!.Selected == details.PlayerSeat ? ManualIntervention.OtherSeat : ManualIntervention.Selected;

    internal int ManualInterventionSpeaker => _manualInterventionPhase switch
    {
        ManualInterventionPhase.Observer => ManualIntervention!.Observer,
        ManualInterventionPhase.Selected => ManualIntervention!.Selected,
        ManualInterventionPhase.OtherParticipant => ManualIntervention!.OtherSeat,
        _ => throw new InvalidOperationException()
    };

    internal void InitializeManualIntervention(bool hasOpening)
    {
        // 4571B0 initializes 588840 responses only once the opening records exist.
        if (hasOpening)
            social.InitializeManualInterventionResponses(ManualIntervention!);
    }

    internal CampusInterruptionCueKind AdvanceManualIntervention()
    {
        // 457780 skips PC-owned phases and has no final ten-second delay.
        do
            _manualInterventionPhase++;
        while (_manualInterventionPhase < ManualInterventionPhase.Complete && ManualInterventionSpeaker == details.PlayerSeat);

        if (_manualInterventionPhase < ManualInterventionPhase.Complete)
            return CampusInterruptionCueKind.Speech;

        return social.CompleteManualIntervention(ManualIntervention!, CampusRandom.Draw) ? CampusInterruptionCueKind.Complete : CampusInterruptionCueKind.Wait;
    }

    internal void ConfigurePublicSlap()
    {
        PublicSlap = true;
        Action = (int)CampusAction.PublicSlap;
    }

    internal bool StartPublicSlap()
    {
        _manualSlap = social.BeginManualPublicSlap(Partner, details.PlayerSeat);

        return _manualSlap is not null;
    }

    internal bool TickPublicSlap(double delta, bool voicePlaying)
    {
        // 459D40 waits ten seconds after the last record and for the voice owner.
        _publicSlapElapsed += delta;

        return _publicSlapElapsed >= PublicSlapCompletionDelaySeconds && !voicePlaying;
    }

    internal bool CompletePublicSlap()
    {
        if (_manualSlap is null || !social.CompleteManualPublicSlap(_manualSlap, CampusRandom.Draw))
            return false;

        WaitForTalkChoice();

        return true;
    }

    private enum ManualInterventionPhase
    {
        Observer = 0,
        Selected = 1,
        OtherParticipant = 2,
        Complete = 3
    }
}