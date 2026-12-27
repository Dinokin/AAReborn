namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusSimulation
{
    internal bool CanSaveSnapshot => !PlayerBusy && !ForcedTravel && Activities.IncomingGroup is null && Activities.Outing is null && Fight is null && Autonomy is { IsPlayerRecoveringFromFall: false, CanCaptureCheckpoint: true } && _session.Modules?.HasActiveInteraction != true;

    internal CampusSnapshot CaptureSnapshot(Func<CampusPresentationCheckpoint> capturePresentation)
    {
        var travel = new CampusPlayerTravelActionsCheckpoint
        {
            ClothesArrival = ClothesArrival,
            ClubDeskArrival = ClubDeskArrival,
            StatueArrival = StatueArrival,
            SpecialDoorEncounter = SpecialDoorEncounter,
            SkipClassEncounter = _skipClassEncounter,
            GroupEncounterApproach = GroupEncounterApproach
        };

        var player = new CampusPlayerCheckpoint(Activities.CaptureCheckpoint(), travel, PeriodNewcomerSeat, Events.PregnancyExpulsionPending)
        {
            AutoPlayerControl = AutoPlayerControl
        };

        return new CampusSnapshot(Clock.CaptureCheckpoint(), World.CaptureCheckpoint(), Autonomy!.CaptureCheckpoint(), player)
        {
            Social = _session.Social.CaptureCheckpoint(),
            Session = _session.CaptureCampusSession(),
            VisibleState = capturePresentation()
        };
    }

    internal void RestorePlayerCheckpoint()
    {
        if (Resume?.Player is not { } checkpoint)
            return;

        AutoPlayerControl = checkpoint.AutoPlayerControl;
        Activities.RestoreCheckpoint(checkpoint.Activities);
        ClothesArrival = checkpoint.Travel.ClothesArrival;
        ClubDeskArrival = checkpoint.Travel.ClubDeskArrival;
        StatueArrival = checkpoint.Travel.StatueArrival;
        SpecialDoorEncounter = checkpoint.Travel.SpecialDoorEncounter;
        _skipClassEncounter = checkpoint.Travel.SkipClassEncounter;
        GroupEncounterApproach = checkpoint.Travel.GroupEncounterApproach;
        PeriodNewcomerSeat = checkpoint.PeriodNewcomer;
        Events.PregnancyExpulsionPending = checkpoint.PregnancyExpulsionPending;
    }
}