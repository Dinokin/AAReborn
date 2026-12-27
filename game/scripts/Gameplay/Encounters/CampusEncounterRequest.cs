using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Encounters;

internal enum CampusEncounterRoute
{
    Invitation = 0,
    Forced = 1,
    ForcedByLovedOne = 2,
    SavedAgreement = 3,
    HomeStudy = 4,
    SkipClass = 5,
    SkipClassSurprise = 6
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
    Lover = 0x40000
}

internal sealed record CampusModuleEncounterRoute(int Flags, Guid InitiatorId, Guid RecipientId);

internal readonly record struct CampusEncounterForcedParticipants(bool Initiator, bool Recipient)
{
    internal bool Any => Initiator || Recipient;
}

internal sealed record CampusEncounterRequest(int ActionId, int InitiatorSeat, int RecipientSeat, int EncounterRoom, CampusEncounterRoute Route, int? GroupActionId = null, CampusEncounterReplyFlags ReplyFlags = CampusEncounterReplyFlags.None)
{
    internal bool ModuleStarted { get; init; }
    internal CampusModuleEncounterRoute? ModuleRoute { get; init; }

    internal bool Includes(int seat) => InitiatorSeat == seat || RecipientSeat == seat;

    internal int ScenePlayerSeat(int classPlayerSeat) => ModuleStarted ? InitiatorSeat : classPlayerSeat;

    internal CampusEncounterForcedParticipants GetForcedParticipants(int classPlayerSeat)
    {
        if (ModuleRoute is { } moduleRoute)
        {
            bool initiatorIsRoutePlayer = RoutePlayerSeat(classPlayerSeat) == InitiatorSeat;
            var forcedParticipants = new CampusEncounterForcedParticipants(CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, initiatorIsRoutePlayer) != 0, CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, !initiatorIsRoutePlayer) != 0);

            if (forcedParticipants.Any)
                return forcedParticipants;
        }

        return new CampusEncounterForcedParticipants(false, ActionId == (int)CampusAction.ForceEncounter);
    }

    internal bool UsesForcedIntro(int classPlayerSeat) => Route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne || (ModuleRoute is not null && GetForcedParticipants(classPlayerSeat).Any);

    internal int ForcedContinuationFlags(CampusEncounterRequest continuation, int classPlayerSeat)
    {
        if (ModuleRoute is not { } moduleRoute)
            return 0;

        int playerFlags = CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, true);
        int partnerFlags = CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, false);
        bool sameRoutePlayer = RoutePlayerSeat(classPlayerSeat) == continuation.RoutePlayerSeat(classPlayerSeat);

        return sameRoutePlayer ? (playerFlags << CampusEncounterSession.PlayerReceivingRouteShift) | partnerFlags : (partnerFlags << CampusEncounterSession.PlayerReceivingRouteShift) | playerFlags;
    }

    internal int RoutePlayerSeat(int classPlayerSeat) => ModuleStarted || !Includes(classPlayerSeat) ? InitiatorSeat : classPlayerSeat;
}