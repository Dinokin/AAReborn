using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Settings;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Encounters;

internal readonly record struct CampusEncounterTargetState(
    int DaysLovers,
    int PairCount,
    int ContactCount,
    int Compatibility,
    bool HasIncomingAgreement,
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

internal sealed record CampusModuleEncounterRoute(int Flags, Guid InitiatorId, Guid RecipientId);

internal readonly record struct CampusEncounterForcedParticipants(bool Initiator, bool Recipient)
{
    internal bool Any => Initiator || Recipient;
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
    internal bool ModuleStarted { get; init; }
    internal CampusModuleEncounterRoute? ModuleRoute { get; init; }

    internal bool Includes(int seat)
    {
        return InitiatorSeat == seat || RecipientSeat == seat;
    }

    internal int ScenePlayerSeat(int classPlayerSeat)
    {
        return ModuleStarted ? InitiatorSeat : classPlayerSeat;
    }

    internal CampusEncounterForcedParticipants GetForcedParticipants(int classPlayerSeat)
    {
        if (ModuleRoute is { } moduleRoute)
        {
            bool initiatorIsRoutePlayer = RoutePlayerSeat(classPlayerSeat) == InitiatorSeat;
            var forcedParticipants = new CampusEncounterForcedParticipants(
                CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, initiatorIsRoutePlayer) != 0,
                CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, !initiatorIsRoutePlayer) != 0);
            if (forcedParticipants.Any)
                return forcedParticipants;
        }

        return new(false, ActionId == (int)CampusAction.ForceEncounter);
    }

    internal bool UsesForcedIntro(int classPlayerSeat)
    {
        return Route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne || ModuleRoute is not null && GetForcedParticipants(classPlayerSeat).Any;
    }

    internal int ForcedContinuationFlags(CampusEncounterRequest continuation, int classPlayerSeat)
    {
        if (ModuleRoute is not { } moduleRoute)
            return 0;

        int playerFlags = CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, true);
        int partnerFlags = CampusEncounterSession.GetReceivingRouteFlags(moduleRoute.Flags, false);
        bool sameRoutePlayer = RoutePlayerSeat(classPlayerSeat) == continuation.RoutePlayerSeat(classPlayerSeat);

        return sameRoutePlayer ? (playerFlags << CampusEncounterSession.PlayerReceivingRouteShift) | partnerFlags : (partnerFlags << CampusEncounterSession.PlayerReceivingRouteShift) | playerFlags;
    }

    internal int RoutePlayerSeat(int classPlayerSeat)
    {
        return ModuleStarted || !Includes(classPlayerSeat) ? InitiatorSeat : classPlayerSeat;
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
    private const int EncounterSavedAgreementFlag = 0x800;
    private const int EncounterHomeStudyFlag = 0x2000;
    private const int EncounterPlayerInvitedHomeFlag = 0x20000;
    private const int EncounterPartnerInvitedHomeFlag = 0x10000;
    private const int EncounterSkipClassFlag = 0x4000;
    private const int EncounterSkipClassSurpriseFlag = 0x8000;

    internal static int RouteFlags(CampusEncounterRequest request, bool initiatorIsPlayer, bool recipientIsPlayer, int? routeFlagsOverride)
    {
        int routeFlags = routeFlagsOverride ?? (request.Route switch
        {
            CampusEncounterRoute.ForcedByLovedOne => CampusEncounterSession.AcceptingForcedRouteFlag,
            CampusEncounterRoute.Forced => CampusEncounterSession.UnwillingForcedRouteFlag,
            CampusEncounterRoute.SavedAgreement => EncounterSavedAgreementFlag,
            CampusEncounterRoute.Invitation => 0,
            CampusEncounterRoute.HomeStudy => EncounterHomeStudyFlag | (initiatorIsPlayer ? EncounterPlayerInvitedHomeFlag : EncounterPartnerInvitedHomeFlag),
            CampusEncounterRoute.SkipClass => EncounterSkipClassFlag,
            CampusEncounterRoute.SkipClassSurprise => EncounterSkipClassSurpriseFlag,
            _ => throw new ArgumentOutOfRangeException(nameof(request.Route)),
        });
        if (routeFlagsOverride is null)
        {
            // 0x459590 sets the receiving flags for the PC and reverses the scene order on incoming forced encounters.
            if (recipientIsPlayer && request.Route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne && !GameSession.EffectiveAutoPlayer)
                routeFlags = (routeFlags << CampusEncounterSession.PlayerReceivingRouteShift) | CampusEncounterSession.ReversedOriginalOrderFlag;

            routeFlags |= (int)request.ReplyFlags;
        }

        if (routeFlagsOverride is null && request.GroupActionId == (int)CampusAction.GroupEncounter && (initiatorIsPlayer || recipientIsPlayer) &&
            !GameSession.EffectiveAutoPlayer)
        {
            const int groupPlayerSlotOrderFlag = CampusEncounterSession.ReversedOriginalOrderFlag;
            routeFlags |= groupPlayerSlotOrderFlag;
        }

        return routeFlags;
    }

    internal static bool SelectProtection(CampusSocialState.Actor initiator, CampusSocialState.Actor recipient, int risk, int routeFlags)
    {
        bool initiatorFirst = CampusEncounterSession.InitiatorComesFirst(initiator, recipient);
        var firstParticipant = initiatorFirst ? initiator : recipient;
        var secondParticipant = initiatorFirst ? recipient : initiator;

        // 0x478C00 reads the participant other than the PC, or the first participant offscreen.
        return initiator.Gender != recipient.Gender && UseProtection(firstParticipant.IsPlayer ? secondParticipant : firstParticipant, risk, routeFlags);
    }

    internal static bool UseProtection(
        CampusSocialState.Actor partner,
        int risk,
        int routeFlags)
    {
        const int requiredProtectionFlags = 0x20;
        const int protectionBlockingReplyFlags = 0x1c0;
        const int requestedProtectionFlag = 0x200;
        const int unprotectedRouteFlags = 0x41f;
        const int asexualTrait = 36;
        const int seriousTrait = 14;
        const int dangerousCyclePhase = 2;
        const int normalCyclePhase = 0;
        const int firstProtectionVirtueThreshold = 2;
        const int secondProtectionVirtueThreshold = 3;
        if (CampusSocialRules.AdditionalFlag("force_condom_enabled"))
        {
            return CampusSocialRules.AdditionalFlag("force_condom");
        }
        if ((routeFlags & requiredProtectionFlags) != 0)
        {
            return true;
        }

        if ((routeFlags & protectionBlockingReplyFlags) != 0)
        {
            return false;
        }

        if ((routeFlags & requestedProtectionFlag) != 0)
        {
            return true;
        }

        if ((routeFlags & unprotectedRouteFlags) != 0 || partner.HasTrait(asexualTrait) || partner.HasProtectionExclusion)
        {
            return false;
        }

        return partner.HasTrait(seriousTrait) || (routeFlags & EncounterSavedAgreementFlag) != 0 ||
            risk == dangerousCyclePhase && partner.Virtue >= firstProtectionVirtueThreshold || risk == normalCyclePhase && partner.Virtue >= secondProtectionVirtueThreshold;
    }

    internal static CampusEncounterMode SelectMode(CampusEncounterRequest request, ClassData details, bool autoPlayer, bool skip)
    {
        if (!request.ModuleStarted && (autoPlayer || !request.Includes(details.PlayerSeat)))
            return CampusEncounterMode.Npc;

        // DEVIATION: original 0x47A170 simulated male pairs; now they can play interactively. Reason: match AA2Unlimited's default Enable homosex option.
        if (skip)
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
