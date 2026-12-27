using AAReborn.Content.Original;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Encounters;

internal readonly record struct EncounterConditions(int CycleRisk, int RouteFlags, bool? ProtectionOverride);

internal sealed partial class CampusEncounterSession
{
    internal const int HighCompatibilityBand = 3;
    private const int CompatibilityBandZeroMaximum = 99;
    private const int CompatibilityBandOneMaximum = 199;
    private const int CompatibilityBandTwoMaximum = 399;
    private const int CompatibilityBandThreeMaximum = 699;
    private const int RefusalExcludedRouteFlags = 0x1e;
    internal const int AcceptingForcedRouteFlag = 0x2;
    internal const int UnwillingForcedRouteFlag = 0x4;
    internal const int PlayerReceivingRouteShift = 2;
    internal const int ReversedOriginalOrderFlag = 0x80000;
    private const int MaximumInitialEnergy = 999;
    private const int ViolentTrait = 18;
    private readonly int _compatibility;
    private readonly int _reversedCompatibility;
    private bool _aftermathResolved;
    private bool _finalized;
    private int _styleCount;

    internal CampusEncounterSession(CampusEncounterRequest request, CampusSocialState.Actor initiator, CampusSocialState.Actor recipient, EncounterConditions conditions)
    {
        Request = request;
        Initiator = new Participant(initiator);
        Recipient = new Participant(recipient);
        InitiatorIsFirst = request.ModuleStarted || InitiatorComesFirst(initiator, recipient);
        Participant first = InitiatorIsFirst ? Initiator : Recipient;
        Participant second = InitiatorIsFirst ? Recipient : Initiator;
        _compatibility = first.Actor.CompatibilityWith(second.Actor.Seat);
        _reversedCompatibility = second.Actor.CompatibilityWith(first.Actor.Seat);
        PairMode = initiator.Gender != recipient.Gender ? (int)EncounterPairMode.Mixed : initiator.Gender == 1 ? (int)EncounterPairMode.Female : (int)EncounterPairMode.Male;
        RouteFlags = conditions.RouteFlags;
        CycleRisk = conditions.CycleRisk;

        if (PairMode == (int)EncounterPairMode.Mixed)
        {
            // 0x478C00 reads the participant other than the PC, or the first participant offscreen.
            Participant partner = request.ModuleStarted || first.Actor.IsPlayer ? second : first;
            CondomRequired = conditions.ProtectionOverride != false && CampusEncounterLaunch.RequiresProtection(partner, CycleRisk, RouteFlags);
            Condom = conditions.ProtectionOverride ?? CondomRequired;
        }

        if (PairMode == (int)EncounterPairMode.Male)
        {
            // DEVIATION: AA2Unlimited normally starts the context player in role 1; now role 0 leads by default. Reason: the player should start in the leading role.
            int contextPlayer = request.ModuleStarted || !recipient.IsPlayer ? initiator.Seat : recipient.Seat;
            bool initiatorLeads = OriginalFirstIsInitiator(contextPlayer);
            PlaybackRoles = new EncounterPlaybackRoles(initiatorLeads, !initiatorLeads, false);
        }
        else
        {
            // 48DEE0 chooses the mixed-pair playback order independently of the saved actor order.
            PlaybackRoles = new EncounterPlaybackRoles(recipient.Gender == 1, recipient.Gender != 1, false);
        }

        int averageEnergy = (first.Actor.AbilityValues[0] + first.Actor.AbilityValues[1]) / 2;
        InitialEnergy = Math.Clamp(averageEnergy, 0, MaximumInitialEnergy);
        _simulationEnergy = InitialEnergy;
        Lovers = first.Actor.HasLover(second.Actor.Seat);
    }

    internal bool HasViolentInitiator => Initiator.Actor.HasTrait(ViolentTrait);

    internal CampusEncounterRequest Request { get; }

    internal Participant Initiator { get; }

    internal Participant Recipient { get; }

    internal bool Lovers { get; }

    internal bool InitiatorIsFirst { get; }

    internal int? RetreatingCompanionSeat { get; set; }

    internal int CompatibilityBand
    {
        get
        {
            int compatibility = UsesReversedCompatibilityOrder ? _reversedCompatibility : _compatibility;

            return BandForCompatibility(compatibility);
        }
    }

    internal bool UsesReversedCompatibilityOrder => !Simulated && (RouteFlags & ReversedOriginalOrderFlag) != 0;

    internal int InitialEnergy { get; }

    internal int PairMode { get; }

    internal bool Condom { get; private set; }

    internal bool CondomRequired { get; }

    internal int CycleRisk { get; }

    internal int RouteFlags { get; set; }

    internal bool Simulated { get; private set; }

    internal bool HasStyle => _styleCount > 0;

    // 4408A0 keeps the PC first; 440640 orders an NPC mixed pair male first.
    internal static bool InitiatorComesFirst(CampusSocialState.Actor initiator, CampusSocialState.Actor recipient)
    {
        if (GameSession.EffectiveAutoPlayer)
            return initiator.Gender == 0 || recipient.Gender == 1;

        return initiator.IsPlayer || (!recipient.IsPlayer && (initiator.Gender == 0 || recipient.Gender == 1));
    }

    internal static int BandForCompatibility(int compatibility)
    {
        return compatibility switch
        {
            <= CompatibilityBandZeroMaximum => 0,
            <= CompatibilityBandOneMaximum => 1,
            <= CompatibilityBandTwoMaximum => 2,
            <= CompatibilityBandThreeMaximum => HighCompatibilityBand,
            _ => 4
        };
    }

    // Native original slot zero is the context player, unless 0x80000 reverses it.
    internal bool OriginalFirstIsInitiator(int playerSeat) => Request.InitiatorSeat == playerSeat == ((RouteFlags & ReversedOriginalOrderFlag) == 0);

    internal int ReceivingRouteFlags(bool initiator, int playerSeat)
    {
        // 0x47A170 passes the PC marker regardless of scene order.
        int seat = initiator ? Request.InitiatorSeat : Request.RecipientSeat;
        int routePlayerSeat = Request.ModuleRoute is not null ? Request.RoutePlayerSeat(playerSeat) : playerSeat;

        return GetReceivingRouteFlags(RouteFlags, seat == routePlayerSeat);
    }

    internal static int GetReceivingRouteFlags(int routeFlags, bool routePlayer)
    {
        const int receivingRouteMask = AcceptingForcedRouteFlag | UnwillingForcedRouteFlag;

        return (routeFlags >> (routePlayer ? PlayerReceivingRouteShift : 0)) & receivingRouteMask;
    }

    internal bool TryFinalize()
    {
        if (_finalized)
            return false;

        _finalized = true;

        return true;
    }

    internal bool TryResolveAftermath()
    {
        if (_aftermathResolved)
            return false;

        _aftermathResolved = true;

        return true;
    }

    internal void RecordPublicReaction(bool stopped, bool isFirstOrderedParticipant)
    {
        Participant participant = isFirstOrderedParticipant == InitiatorIsFirst ? Initiator : Recipient;
        participant.StoppedInPublic = stopped;
        participant.ContinuedInPublic = !stopped;
    }

    internal bool CanSelectPosition(EncounterStyle style) => !_finalized && style.IsAvailableForPair(PairMode) && style.CompatibilityRequired <= CompatibilityBand;
}