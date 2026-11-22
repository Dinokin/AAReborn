internal readonly record struct CampusEncounterTargetState(
    int DaysLovers,
    int PairCount,
    int ContactCount,
    int Compatibility,
    byte? AgreementFrom,
    byte? AgreementTo);

internal enum CampusEncounterRoute
{
    Invitation = 0,
    Forced = 1,
    ForcedByLovedOne = 2,
    SavedAgreement = 3,
    HomeStudy = 4,
    SkipClass = 5,
    SkipClassSurprise = 6,
}

[Flags]
internal enum CampusEncounterReplyFlags
{
    None = 0,
    ProtectionRequired = 0x20,
    ProtectionRejected = 0x40,
    InternalAllowed = 0x80,
    WithdrawRequested = 0x100,
    ProtectionRequested = 0x200,
    UnprotectedRequested = 0x400,
    SavedAgreement = 0x800,
    RepeatedRefusal = 0x1000,
    Lover = 0x40000,
}

internal sealed record CampusEncounterRequest(
    int ActionId,
    int InitiatorSeat,
    int RecipientSeat,
    int EncounterRoom,
    CampusEncounterRoute Route,
    int? GroupActionId = null,
    CampusEncounterReplyFlags ReplyFlags = CampusEncounterReplyFlags.None)
{
    internal bool AauScripted
    {
        get; init;
    }
}

internal enum CampusEncounterMode
{
    Npc,
    Skipped,
    Interactive
}

internal static class CampusEncounterLaunch
{
    internal static CampusEncounterMode SelectMode(CampusEncounterRequest request, ClassData details, bool autoPlayer, bool skip)
    {
        if (!request.AauScripted && (autoPlayer || request.InitiatorSeat != details.PlayerSeat && request.RecipientSeat != details.PlayerSeat))
            return CampusEncounterMode.Npc;

        // 0x47A170 also runs the simulation when both participants use the male rig.
        if (skip || details.Roster[request.InitiatorSeat].Gender == 0 && details.Roster[request.RecipientSeat].Gender == 0)
            return CampusEncounterMode.Skipped;

        return CampusEncounterMode.Interactive;
    }

    internal static bool UseEncounterAi(CampusEncounterRequest request, int playerSeat)
    {
        if (request.RecipientSeat != playerSeat || !EncounterAiOptions.MasterEnabled)
            return false;

        return (CampusAction)request.ActionId switch
        {
            CampusAction.ForceEncounter => true,
            CampusAction.UnpromptedEncounter => GameSettings.Instance.GetValue(EncounterAiOptions.Group, EncounterAiOptions.EvilLoversKey).AsBool(),
            _ => false
        };
    }
}
