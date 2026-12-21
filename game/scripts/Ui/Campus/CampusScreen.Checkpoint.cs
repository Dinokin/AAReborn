using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusSnapshot CaptureSnapshot()
    {
        var travel = new CampusPlayerTravelActionsCheckpoint
        {
            ClothesArrival = _clothesArrival,
            ClubDeskArrival = _clubDeskArrival,
            StatueArrival = _statueArrival,
            SpecialDoorEncounter = _specialDoorEncounter,
            SkipClassEncounter = _skipClassEncounter,
            GroupEncounterApproach = _playerGroupEncounterApproach
        };

        var player = new CampusPlayerCheckpoint(_activities.CaptureCheckpoint(), travel, _periodNewcomerSeat, _events.PregnancyExpulsionPending)
        {
            AutoPlayerControl = _autoPlayerControl
        };

        return new CampusSnapshot(_periodClock.CaptureCheckpoint(), _world.CaptureCheckpoint(), _autonomy!.CaptureCheckpoint(), player)
        {
            Social = GameSession.Instance.Social.CaptureCheckpoint(),
            Session = GameSession.Instance.CaptureCampusSession(),
            VisibleState = CaptureVisibleState()
        };
    }

    private void RestorePlayerCheckpoint(CampusPlayerCheckpoint checkpoint)
    {
        _autoPlayerControl = checkpoint.AutoPlayerControl;
        _activities.RestoreCheckpoint(checkpoint.Activities);
        _clothesArrival = checkpoint.Travel.ClothesArrival;
        _clubDeskArrival = checkpoint.Travel.ClubDeskArrival;
        _statueArrival = checkpoint.Travel.StatueArrival;
        _specialDoorEncounter = checkpoint.Travel.SpecialDoorEncounter;
        _skipClassEncounter = checkpoint.Travel.SkipClassEncounter;
        _playerGroupEncounterApproach = checkpoint.Travel.GroupEncounterApproach;
        _periodNewcomerSeat = checkpoint.PeriodNewcomer;
        _events.PregnancyExpulsionPending = checkpoint.PregnancyExpulsionPending;
    }
}