using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Encounters;

internal enum CampusEncounterMode
{
    Npc,
    Skipped,
    Interactive
}

internal static class CampusEncounterLaunch
{
    private const int EncounterHomeStudyFlag = 0x2000;
    private const int EncounterPlayerInvitedHomeFlag = 0x20000;
    private const int EncounterPartnerInvitedHomeFlag = 0x10000;
    private const int EncounterSkipClassFlag = 0x4000;
    private const int EncounterSkipClassSurpriseFlag = 0x8000;

    internal static int RouteFlags(CampusEncounterRequest request, bool initiatorIsPlayer, bool recipientIsPlayer, int? routeFlagsOverride)
    {
        int routeFlags = routeFlagsOverride ??
            request.Route switch
            {
                CampusEncounterRoute.ForcedByLovedOne => CampusEncounterSession.AcceptingForcedRouteFlag,
                CampusEncounterRoute.Forced => CampusEncounterSession.UnwillingForcedRouteFlag,
                CampusEncounterRoute.SavedAgreement => (int)CampusEncounterReplyFlags.SavedAgreement,
                CampusEncounterRoute.Invitation => 0,
                CampusEncounterRoute.HomeStudy => EncounterHomeStudyFlag | (initiatorIsPlayer ? EncounterPlayerInvitedHomeFlag : EncounterPartnerInvitedHomeFlag),
                CampusEncounterRoute.SkipClass => EncounterSkipClassFlag,
                CampusEncounterRoute.SkipClassSurprise => EncounterSkipClassSurpriseFlag,
                _ => throw new ArgumentOutOfRangeException(nameof(request.Route))
            };

        if (routeFlagsOverride is null)
        {
            // 0x459590 sets the receiving flags for the PC and reverses the scene order on incoming forced encounters.
            if (recipientIsPlayer && request.Route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne && !GameSession.EffectiveAutoPlayer)
                routeFlags = (routeFlags << CampusEncounterSession.PlayerReceivingRouteShift) | CampusEncounterSession.ReversedOriginalOrderFlag;

            routeFlags |= (int)request.ReplyFlags;
        }

        if (routeFlagsOverride is null && request.GroupActionId == (int)CampusAction.GroupEncounter && (initiatorIsPlayer || recipientIsPlayer) && !GameSession.EffectiveAutoPlayer)
        {
            const int groupPlayerSlotOrderFlag = CampusEncounterSession.ReversedOriginalOrderFlag;
            routeFlags |= groupPlayerSlotOrderFlag;
        }

        return routeFlags;
    }

    internal static bool RequiresProtection(CampusEncounterSession.Participant partner, int risk, int routeFlags)
    {
        const int protectionBlockingReplyFlags = (int)(CampusEncounterReplyFlags.ProtectionRejected | CampusEncounterReplyFlags.InternalAllowed | CampusEncounterReplyFlags.WithdrawRequested);
        const int forcedOrRestarted = 0x1f;
        const int unprotectedRouteFlags = forcedOrRestarted | (int)CampusEncounterReplyFlags.UnprotectedRequested;
        const int asexualTrait = 36;
        const int seriousTrait = 14;
        const int dangerousCyclePhase = 2;
        const int normalCyclePhase = 0;
        const int riskyDayMinimumVirtue = 2;
        const int normalDayMinimumVirtue = 3;

        if ((routeFlags & (int)CampusEncounterReplyFlags.ProtectionRequired) != 0)
            return true;

        if ((routeFlags & protectionBlockingReplyFlags) != 0)
            return false;

        if ((routeFlags & (int)CampusEncounterReplyFlags.ProtectionRequested) != 0)
            return true;

        if ((routeFlags & unprotectedRouteFlags) != 0 || partner.Actor.HasTrait(asexualTrait) || partner.PrefersUnprotected)
            return false;

        if (partner.Actor.HasTrait(seriousTrait) || (routeFlags & (int)CampusEncounterReplyFlags.SavedAgreement) != 0)
            return true;

        return risk switch
        {
            dangerousCyclePhase => partner.Actor.Virtue >= riskyDayMinimumVirtue,
            normalCyclePhase => partner.Actor.Virtue >= normalDayMinimumVirtue,
            _ => false
        };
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