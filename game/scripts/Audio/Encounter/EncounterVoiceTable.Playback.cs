using AAReborn.Characters.Personalities;
using AAReborn.Content.Original;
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

    internal readonly record struct PlaybackState(EncounterStyle? Style, bool InitiatorIsPrimary, float Speed, int PlayerSeat)
    {
        internal bool OutsideFinishEffectActive
        {
            get; init;
        }
    }

    internal readonly record struct SpeakerState(bool Initiator, bool Expression, int Seat, int PartnerSeat);

    internal static Context ContextForPlayback(CampusEncounterSession session, PlaybackState playback, SpeakerState speaker, CampusSocialState relationships)
    {
        bool primary = speaker.Initiator == playback.InitiatorIsPrimary;
        var self = speaker.Initiator ? session.Initiator : session.Recipient;
        var partner = speaker.Initiator ? session.Recipient : session.Initiator;
        int selfRoute = session.ReceivingRouteFlags(speaker.Initiator, playback.PlayerSeat);
        bool sameGender = self.Gender == partner.Gender;
        int orientationIndex = self.Actor.Orientation * 2 + (sameGender ? 1 : 0);
        var voiceConditions = new Dictionary<string, bool>
        {
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.FirstInsertionDestination]] = InitialContact(playback.Style, primary, self) != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.OutsideFinish]] = playback.OutsideFinishEffectActive,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.HighLove]] = relationships.RelationshipLevel(speaker.Seat, speaker.PartnerSeat, 0) == 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.HighCompatibility]] = session.CompatibilityBand >= CampusEncounterSession.HighCompatibilityBand,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.FemalePair]] = session.PairMode == (int)EncounterPairMode.Female,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.RiskyDay]] = session.CycleRisk == RiskyVoiceCyclePhase,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.InternalAllowed]] = (session.RouteFlags & (int)CampusEncounterReplyFlags.InternalAllowed) != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.WithdrawalRequested]] = (session.RouteFlags & (int)CampusEncounterReplyFlags.WithdrawRequested) != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.LikesInternalFinish]] = session.PairMode == (int)EncounterPairMode.Mixed && (self.Preferences & CreampiesVoicePreferenceMask) != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.SelfRepeatedClimax]] = self.Climaxes + self.SharedClimaxes > 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.PartnerRepeatedClimax]] = partner.Climaxes + partner.SharedClimaxes > 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.BeingForced]] = selfRoute != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.AcceptingForced]] = (selfRoute & CampusEncounterSession.AcceptingForcedRouteFlag) != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.ForcingPartner]] = session.ReceivingRouteFlags(!speaker.Initiator, playback.PlayerSeat) != 0,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.VirtueAtMostTwo]] = self.Actor.Virtue <= 1,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.VirtueAtLeastThree]] = self.Actor.Virtue >= 2,
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.OutsideSexualOrientation]] = VoiceOrientationWeights[orientationIndex] <= 1,
            // Controller+64 is initialized to zero; no stock nonzero producer is confirmed.
            [OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.BeingWatched]] = false,
        };
        if (playback.Style is { } style)
        {
            voiceConditions[OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.UnprotectedInsertion]] = session.PairMode == (int)EncounterPairMode.Mixed && !session.Condom;
            voiceConditions[OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.MaleLeading]] = style.ForcedPrimaryGender == 0 && !primary && partner.Gender == 0;
            voiceConditions[OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.FemaleLeading]] = style.ForcedPrimaryGender == 1 && primary && self.Gender == 1;
            voiceConditions[OriginalEncounterVoiceCatalog.ConditionNames[EncounterVoiceCondition.SimultaneousClimax]] = style.ClimaxRoles.Contains('両');
        }

        bool unwilling = (selfRoute & CampusEncounterSession.UnwillingForcedRouteFlag) != 0;
        bool? preference = playback.Style is { } currentStyle && session.CurrentPreferenceMatches(currentStyle) is var matches
            ? (speaker.Initiator ? matches.Initiator : matches.Recipient) > 0 : null;
        int speakerPartMask = playback.Style is { } styleForParts ? PartMask(styleForParts, primary, self.Gender) : 0;
        int speedClass = SpeedClass(playback.Speed);
        bool allowsKiss = playback.Style?.AllowsKiss == true;

        return new(speakerPartMask, speedClass, allowsKiss, false, preference, speaker.Expression, unwilling, voiceConditions);
    }

    internal static int InitialContact(EncounterStyle? style, bool primary, CampusEncounterSession.Participant self)
    {
        if (self.Gender != 1 || style is null)
            return 0;

        int contactPartMask = (EncounterStyleCategory)style.Category switch
        {
            EncounterStyleCategory.Vaginal or EncounterStyleCategory.VaginalClimax => VaginalVoicePart,
            EncounterStyleCategory.Anal or EncounterStyleCategory.AnalClimax => AnalVoicePart,
            _ => 0,
        };
        int parts = PartMask(style, primary, self.Gender);
        int inexperienced = (self.Experienced ? 0 : VaginalVoicePart) | (self.AnalExperience ? 0 : AnalVoicePart);

        return contactPartMask & parts & inexperienced;
    }

    internal static int PartMask(EncounterStyle style, bool primary, int gender)
    {
        int parts = EncounterStyle.PartsMask(style.Parts(primary));
        if (gender == 1 && (parts & PenileVoicePart) != 0)
            parts = (parts & ~PenileVoicePart) | BreathingVoicePart;

        return parts;
    }
}
