using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Audio.Encounter;

internal sealed partial class EncounterVoiceTable
{
    internal const int VaginalVoicePart = 0x1;
    internal const int AnalVoicePart = 0x2;
    private const int PenileVoicePart = 0x80;
    private const int BreathingVoicePart = 0x40;
    private const int RiskyVoiceCyclePhase = 2;
    private const int CreampiesVoicePreferenceMask = 1 << (int)CreatorPreference.Creampies;
    private static readonly int[] VoiceOrientationWeights = [2, 0, 2, 1, 2, 2, 1, 2, 0, 2];

    internal static bool CanRefreshVoices(EncounterStyle? style, EncounterEndingPhase phase, bool outsideFinishEffectActive) => outsideFinishEffectActive || style is not { Category: >= (int)EncounterStyleCategory.CaressClimax } || phase >= EncounterEndingPhase.Recovery;

    internal static bool CanRefreshAction(EncounterStyle? style, float speed) =>
        // Motion-boundary requests handle slow speech and speed changes.
        style is { Category: < (int)EncounterStyleCategory.CaressClimax } && speed >= MinimumMediumSpeed;

    internal static BoundaryCue? SelectBoundaryCue(EncounterVoiceEntry? current, float speed)
    {
        if (speed < MinimumMediumSpeed)
            return new BoundaryCue(false);

        return current is { Speed: >= 0 } && current.Speed != SpeedClass(speed) ? new BoundaryCue(true) : null;
    }

    internal static EndingCue? SelectEndingCue(CampusEncounterSession session, EncounterStyle style, EncounterEndingPhase phase, bool initiator)
    {
        string roles = style.ClimaxRoles;
        bool both = roles.Contains('両');
        bool primaryClimaxes = both || roles.Contains('責');
        bool secondaryClimaxes = both || roles.Contains('受');
        bool hasResultRole = primaryClimaxes || secondaryClimaxes;
        bool primary = initiator == session.PlaybackRoles.InitiatorPrimary;
        bool self = primary ? primaryClimaxes : secondaryClimaxes;

        EncounterVoiceKind? kind = phase switch
        {
            EncounterEndingPhase.Initial => !hasResultRole ? EncounterVoiceKind.Breathing : both ? EncounterVoiceKind.BothBefore : self ? EncounterVoiceKind.SelfBefore : EncounterVoiceKind.PartnerBefore,
            EncounterEndingPhase.Climax => !hasResultRole ? EncounterVoiceKind.Breathing : both ? EncounterVoiceKind.BothClimax : self ? EncounterVoiceKind.SelfClimax : EncounterVoiceKind.PartnerClimax,
            EncounterEndingPhase.Completion => null,
            // 496CA0 tests the zero-based role index against the mask, so only the secondary speaker can match bit zero.
            EncounterEndingPhase.Recovery => !primary && primaryClimaxes ? EncounterVoiceKind.SelfAfter : EncounterVoiceKind.PartnerAfter,
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };

        if (kind is null)
            return null;

        CampusEncounterSession.Participant participant = initiator ? session.Initiator : session.Recipient;
        bool expressionEvent = phase == EncounterEndingPhase.Initial && participant.PreClimaxExpressionEvent;

        return new EndingCue(kind.Value, expressionEvent ? EncounterVoiceCondition.ExpressionEvent : EncounterVoiceCondition.None);
    }

    internal static Context ContextForPlayback(CampusEncounterSession session, PlaybackState playback, bool initiator, CampusSocialState relationships)
    {
        bool primary = initiator == playback.InitiatorIsPrimary;
        CampusEncounterSession.Participant self = initiator ? session.Initiator : session.Recipient;
        CampusEncounterSession.Participant partner = initiator ? session.Recipient : session.Initiator;
        int selfRoute = session.ReceivingRouteFlags(initiator, playback.PlayerSeat);
        bool sameGender = self.Gender == partner.Gender;
        int orientationIndex = self.Actor.Orientation * 2 + (sameGender ? 1 : 0);
        int speakerPartMask = playback.Style is { } activeStyle ? PartMask(activeStyle, primary, self.Gender) : 0;
        int seat = initiator ? session.Request.InitiatorSeat : session.Request.RecipientSeat;
        int partnerSeat = initiator ? session.Request.RecipientSeat : session.Request.InitiatorSeat;
        EncounterVoiceCondition voiceConditions = EncounterVoiceCondition.None;

        if (InitialContact(playback.Style, speakerPartMask, self) != 0)
            voiceConditions |= EncounterVoiceCondition.FirstInsertionDestination;

        if (playback.OutsideFinishEffectActive)
            voiceConditions |= EncounterVoiceCondition.OutsideFinish;

        if (relationships.RelationshipLevel(seat, partnerSeat, 0) == 0)
            voiceConditions |= EncounterVoiceCondition.HighLove;

        if (session.CompatibilityBand >= CampusEncounterSession.HighCompatibilityBand)
            voiceConditions |= EncounterVoiceCondition.HighCompatibility;

        if (session.PairMode == (int)EncounterPairMode.Female)
            voiceConditions |= EncounterVoiceCondition.FemalePair;

        if (session.CycleRisk == RiskyVoiceCyclePhase)
            voiceConditions |= EncounterVoiceCondition.RiskyDay;

        if ((session.RouteFlags & (int)CampusEncounterReplyFlags.InternalAllowed) != 0)
            voiceConditions |= EncounterVoiceCondition.InternalAllowed;

        if ((session.RouteFlags & (int)CampusEncounterReplyFlags.WithdrawRequested) != 0)
            voiceConditions |= EncounterVoiceCondition.WithdrawalRequested;

        if (session.PairMode == (int)EncounterPairMode.Mixed && (self.Preferences & CreampiesVoicePreferenceMask) != 0)
            voiceConditions |= EncounterVoiceCondition.LikesInternalFinish;

        if (self.Climaxes + self.SharedClimaxes > 0)
            voiceConditions |= EncounterVoiceCondition.SelfRepeatedClimax;

        if (partner.Climaxes + partner.SharedClimaxes > 0)
            voiceConditions |= EncounterVoiceCondition.PartnerRepeatedClimax;

        if (selfRoute != 0)
            voiceConditions |= EncounterVoiceCondition.BeingForced;

        if ((selfRoute & CampusEncounterSession.AcceptingForcedRouteFlag) != 0)
            voiceConditions |= EncounterVoiceCondition.AcceptingForced;

        if (session.ReceivingRouteFlags(!initiator, playback.PlayerSeat) != 0)
            voiceConditions |= EncounterVoiceCondition.ForcingPartner;

        if (self.Actor.Virtue <= 1)
            voiceConditions |= EncounterVoiceCondition.VirtueAtMostTwo;

        if (self.Actor.Virtue >= 2)
            voiceConditions |= EncounterVoiceCondition.VirtueAtLeastThree;

        if (VoiceOrientationWeights[orientationIndex] <= 1)
            voiceConditions |= EncounterVoiceCondition.OutsideSexualOrientation;

        if (playback.Style is { } style)
        {
            if (session.PairMode == (int)EncounterPairMode.Mixed && !session.Condom)
                voiceConditions |= EncounterVoiceCondition.UnprotectedInsertion;

            if (style.ForcedPrimaryGender == 0 && !primary && partner.Gender == 0)
                voiceConditions |= EncounterVoiceCondition.MaleLeading;

            if (style.ForcedPrimaryGender == 1 && primary && self.Gender == 1)
                voiceConditions |= EncounterVoiceCondition.FemaleLeading;
        }

        bool unwilling = (selfRoute & CampusEncounterSession.UnwillingForcedRouteFlag) != 0;
        CampusEncounterSession.PreferenceMatches matches = session.CurrentPreferenceMatches;
        bool? preference = playback.Style is not null ? (initiator ? matches.Initiator : matches.Recipient) > 0 : null;
        int speedClass = SpeedClass(playback.Speed);
        bool allowsKiss = playback.Style?.AllowsKiss == true;

        // DEVIATION: original setup clears both voice flags. Use the public room and live witnesses to enable the authored lines.
        bool publicSpace = session.Request.EncounterRoom is >= 0 and < CampusRoomId.PublicRoomCount;

        if (publicSpace && playback.BeingWatched)
            voiceConditions |= EncounterVoiceCondition.BeingWatched;

        return new Context(speakerPartMask, speedClass, allowsKiss, publicSpace, preference, self.ExpressionActive, unwilling, voiceConditions, playback.EventFlags);
    }

    internal static int InitialContact(EncounterStyle? style, int speakerPartMask, CampusEncounterSession.Participant self)
    {
        if (self.Gender != 1 || style is null)
            return 0;

        int contactPartMask = (EncounterStyleCategory)style.Category switch
        {
            EncounterStyleCategory.Vaginal or EncounterStyleCategory.VaginalClimax => VaginalVoicePart,
            EncounterStyleCategory.Anal or EncounterStyleCategory.AnalClimax => AnalVoicePart,
            _ => 0
        };

        int inexperienced = (self.Experienced ? 0 : VaginalVoicePart) | (self.AnalExperience ? 0 : AnalVoicePart);

        return contactPartMask & speakerPartMask & inexperienced;
    }

    internal static int PartMask(EncounterStyle style, bool primary, int gender)
    {
        int parts = style.RolePartsMask(primary);

        if (gender == 1 && (parts & PenileVoicePart) != 0)
            parts = (parts & ~PenileVoicePart) | BreathingVoicePart;

        return parts;
    }

    internal readonly record struct BoundaryCue(bool Interrupt);

    internal readonly record struct EndingCue(EncounterVoiceKind Kind, EncounterVoiceCondition EventFlags);

    internal struct PreClimaxTiming
    {
        private const double MinimumVariantSeconds = 10;
        private bool _timed;
        private double _elapsed;

        internal bool RegisterVariant(bool male, bool nonLoopingPlayback)
        {
            // 496190 replays female variants. AA2Unlimited also starts male variants at 496360.
            _timed |= !male || nonLoopingPlayback;

            return !male;
        }

        internal bool CanAdvance(double delta, bool voicesFinished)
        {
            if (!_timed)
                return voicesFinished;

            // 496190 checks the elapsed time before advancing it.
            bool ready = _elapsed >= MinimumVariantSeconds && voicesFinished;
            _elapsed += delta;

            return ready;
        }
    }

    internal readonly record struct PlaybackState(EncounterStyle? Style, bool InitiatorIsPrimary, float Speed, int PlayerSeat)
    {
        internal EncounterVoiceCondition EventFlags { get; init; }
        internal bool OutsideFinishEffectActive { get; init; }
        internal bool BeingWatched { get; init; }
    }
}