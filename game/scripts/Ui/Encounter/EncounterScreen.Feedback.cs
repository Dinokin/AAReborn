using Godot;

public partial class EncounterScreen
{
    private enum HostileRelationshipAxis
    {
        Dislike = 2,
        Hate = 3,
    }

    private enum EncounterMood
    {
        Embarrassed = 1,
        Aroused = 6
    }

    private const int EncounterEffectColumn = 40;
    private const int EncounterEffectVariantCount = 3;
    private const int SlapEffectSlot = 0;
    private const int InternalLoopEffectSlot = 13;
    private const int EmptyLoopEffectSlot = 14;
    private const int PreferredClimaxEffectSlot = 15;
    private const string ForcedOutsideEndingMode = "2";
    private const float DryEffectGain = 0.75f;
    private const float SlapSpeedMultiplier = 2f / 3f;
    private static readonly string[] EncounterEffects = ["hse_00_00.wav", "hse_01_00.wav", "hse_01_01.wav", "hse_01_02.wav", "hse_01_10.wav", "hse_01_11.wav", "hse_01_12.wav", "hse_02_00.wav", "hse_02_01.wav", "hse_02_02.wav", "hse_02_10.wav", "hse_02_11.wav", "hse_02_12.wav", "hse_03_00.wav", "hse_03_01.wav", "hse_04_00.wav"];
    private sealed class EncounterFace(bool initiator, EncounterExpressions expressions)
    {
        internal readonly bool Initiator = initiator;
        internal readonly EncounterExpressions Expressions = expressions;
        internal readonly NativeBlink Blink = new();
        internal CharacterFaceExpression State;
        internal CharacterFaceExpression? Voice;
        internal bool EyeHighlightsVisible;
        internal int EyeOpenness = EncounterEyeOpenness.Maximum;
        internal EncounterHighlightMotion HighlightMotion;
    }

    private readonly List<EncounterFace> _encounterFaces = [];
    private readonly Dictionary<int, AudioStreamPlayer> _encounterEffects = [];
    private readonly Dictionary<int, float> _encounterEffectGains = [];
    private EncounterEyeOpenness _eyeOpenness = null!;
    private int _highlightRevision;

    private bool EncounterInitiatorIsOriginalFirst =>
        (_request.InitiatorSeat == _playerSeat) == ((Session.RouteFlags & CampusEncounterSession.ReversedOriginalOrderFlag) == 0);

    private void InitializeEncounterFeedback(RosterMember initiator, RosterMember recipient)
    {
        _eyeOpenness = new();
        var voices = Assets.Instance.ReadMember("jg2p09_00_00", "H_Expression_Voice.lst")!;
        Add(initiator, true);
        Add(recipient, false);
        RefreshEncounterFaces(EncounterExpressionState.Intro);

        void Add(RosterMember member, bool isInitiator)
        {
            string name = member.Gender == 1 ? "H_Expression_State.lst" : "H_Expression_Male.lst";
            var states = Assets.Instance.ReadMember("jg2p09_00_00", name)!;
            var expressions = new EncounterExpressions(states, voices);
            _encounterFaces.Add(new(isInitiator, expressions));
        }
    }

    private void RefreshEncounterFaces(EncounterExpressionState state, bool clearVoice = true)
    {
        _highlightRevision++;
        foreach (var face in _encounterFaces)
        {
            bool primary = face.Initiator == _motion.InitiatorIsPrimary;
            var self = face.Initiator ? Session.Initiator : Session.Recipient;
            var speaker = _encounterSpeakers.FirstOrDefault(
                candidateSpeaker => candidateSpeaker.Initiator == face.Initiator);
            var conditions = EncounterExpressionCondition.None;
            var matches = _style is null ? default : Session.CurrentPreferenceMatches(_style);
            int matched = face.Initiator ? matches.Initiator : matches.Recipient;
            if (matched > 0)
                conditions |= EncounterExpressionCondition.Preference;
            if (Session.CompatibilityBand > HighVoiceCompatibilityBand - 1)
                conditions |= EncounterExpressionCondition.Compatibility;
            if (Session.Lovers)
                conditions |= EncounterExpressionCondition.Lover;
            bool originalFirst = face.Initiator == EncounterInitiatorIsOriginalFirst;
            int unwillingFlag = originalFirst ? FirstOriginalUnwillingFlag : SecondOriginalUnwillingFlag;
            if ((Session.RouteFlags & unwillingFlag) != 0)
                conditions |= EncounterExpressionCondition.Unwilling;
            if (speaker?.Expression == true)
                conditions |= EncounterExpressionCondition.Expression;

            var action = EncounterExpressionAction.None;
            if (_style is { } style)
            {
                string parts = style.Fields[primary ? PrimaryVoicePartsColumn : PartnerVoicePartsColumn];
                if (parts.Contains('咥'))
                    action = EncounterExpressionAction.Oral;
                else if (parts.Contains('舐'))
                    action = EncounterExpressionAction.Lick;
                else if (parts.Contains('撫'))
                    action = EncounterExpressionAction.Caress;
                else if (style.Fields[VoiceKissColumn] != "0")
                    action = EncounterExpressionAction.Kiss;

                if (EncounterContactPain(style, primary, self))
                    conditions |= EncounterExpressionCondition.Pain;
            }
            var selectedState = state;
            if (state == EncounterExpressionState.Action && _style is { Category: >= (int)EncounterStyleCategory.CaressClimax } ending)
            {
                string roles = ending.Fields[VoiceRoleColumn];
                bool selfClimax = roles.Contains('両') || (primary ? roles.Contains('責') : roles.Contains('受'));
                selectedState = (EncounterEndingPhase)_endingPhase switch
                {
                    EncounterEndingPhase.Initial => selfClimax ? EncounterExpressionState.SelfBefore : EncounterExpressionState.PartnerBefore,
                    EncounterEndingPhase.Climax => selfClimax ? EncounterExpressionState.Climax : action == EncounterExpressionAction.Oral ? EncounterExpressionState.Oral : EncounterExpressionState.Internal,
                    EncounterEndingPhase.Completion => EncounterExpressionState.Recovery,
                    EncounterEndingPhase.Recovery => EncounterExpressionState.Recovery,
                    _ => throw new InvalidOperationException("Unknown encounter ending phase."),
                };
            }
            face.State = face.Expressions.SelectState(selectedState, action, conditions) ?? face.State;
            bool receiving = IsReceivingEncounterRoute(originalFirst);
            bool contactPain = (conditions & EncounterExpressionCondition.Pain) != 0;
            bool specialExpression = (conditions & EncounterExpressionCondition.Expression) != 0;
            var mood = FaceMood(self.Actor.Seat);
            // 0x4922A6–0x49235E uses the tear-hide condition and the actor's mood to gate highlight motion.
            bool animateHighlights = mood is EncounterMood.Embarrassed or EncounterMood.Aroused ||
                self.Gender == 1 && !contactPain && !receiving && !specialExpression;
            face.HighlightMotion = new(_highlightRevision, animateHighlights);
            face.EyeHighlightsVisible = !receiving || EncounterEyeHighlightsVisible(face.Initiator);
            RefreshEncounterEyeOpenness(face, state, contactPain, specialExpression);
            if (clearVoice)
                face.Voice = null;
        }
    }

    private bool IsReceivingEncounterRoute(bool originalFirst)
    {
        int routeShift = originalFirst ? 0 : OriginalRouteSlotShift;

        return (Session.RouteFlags & (OriginalReceivingRouteMask << routeShift)) != 0;
    }

    private bool EncounterEyeHighlightsVisible(bool initiator)
    {
        // 0x492391 uses the original slot's receiving flags and the first ranked relationship axis.
        int ownerSeat = initiator ? _request.InitiatorSeat : _request.RecipientSeat;
        int partnerSeat = initiator ? _request.RecipientSeat : _request.InitiatorSeat;
        var leadingAxis = (HostileRelationshipAxis?)GameSession.Instance.Social.LeadingRelationshipAxis(ownerSeat, partnerSeat);

        return leadingAxis is not (HostileRelationshipAxis.Dislike or HostileRelationshipAxis.Hate);
    }

    private static EncounterMood FaceMood(int seat)
    {
        return CampusSocialRules.AdditionalFlag("everyone_in_mood") ? EncounterMood.Aroused : (EncounterMood)GameSession.Instance.Social.MoodAxis(seat);
    }

    private static bool EncounterContactPain(EncounterStyle style, bool primary, CampusEncounterSession.Participant self)
    {
        int parts = EncounterVoiceParts(style, primary, self.Gender);

        return (EncounterStyleCategory)style.Category switch
        {
            EncounterStyleCategory.Vaginal or EncounterStyleCategory.VaginalClimax => (parts & VaginalVoicePart) != 0 && !self.Experienced,
            EncounterStyleCategory.Anal or EncounterStyleCategory.AnalClimax => (parts & AnalVoicePart) != 0 && !self.AnalExperience,
            _ => false
        };
    }

    private void RefreshEncounterEyeOpenness(EncounterFace face, EncounterExpressionState state, bool contactPain, bool specialExpression)
    {
        if (state is EncounterExpressionState.OutsideWait or EncounterExpressionState.OutsideHit)
            return;

        bool primary = face.Initiator == _motion.InitiatorIsPrimary;
        if (_style is not { } style)
        {
            face.EyeOpenness = _eyeOpenness.IntroLimit(_motion.IntroMotionSlot, primary) ?? face.EyeOpenness;

            return;
        }

        var timing = style.Category < (int)EncounterStyleCategory.CaressClimax
            ? (EncounterEyeTiming)EncounterVoiceTable.SpeedClass(_speed)
            : (EncounterEndingPhase)_endingPhase switch
            {
                EncounterEndingPhase.Initial => EncounterEyeTiming.BeforeClimax,
                EncounterEndingPhase.Climax => EncounterEyeTiming.Climax,
                EncounterEndingPhase.Completion => EncounterEyeTiming.Completion,
                EncounterEndingPhase.Recovery => EncounterEyeTiming.Recovery,
                _ => throw new InvalidOperationException("Unknown encounter ending phase.")
            };
        bool originalFirst = face.Initiator == EncounterInitiatorIsOriginalFirst;
        int seat = face.Initiator ? _request.InitiatorSeat : _request.RecipientSeat;
        var condition = FaceMood(seat) switch
        {
            EncounterMood.Embarrassed => EncounterEyeCondition.Embarrassed,
            EncounterMood.Aroused => EncounterEyeCondition.Aroused,
            _ => EncounterEyeCondition.Neutral
        };
        // 0x490310 lets later predicates override mood and prior predicates.
        if (contactPain)
            condition = EncounterEyeCondition.Pain;
        if (IsReceivingEncounterRoute(!originalFirst))
            condition = EncounterEyeCondition.PartnerReceiving;
        if (IsReceivingEncounterRoute(originalFirst))
            condition = EncounterEyeCondition.Receiving;
        if (specialExpression)
            condition = EncounterEyeCondition.PreferredExpression;

        face.EyeOpenness = _eyeOpenness.SelectLimit(style.Stem, timing, primary, condition) ?? face.EyeOpenness;
    }

    private void RefreshEncounterActionEyeOpenness(EncounterSpeaker speaker)
    {
        if (_style is not { Category: < (int)EncounterStyleCategory.CaressClimax } style)
            return;

        var face = _encounterFaces.First(candidate => candidate.Initiator == speaker.Initiator);
        var self = face.Initiator ? Session.Initiator : Session.Recipient;
        bool primary = face.Initiator == _motion.InitiatorIsPrimary;
        RefreshEncounterEyeOpenness(face, EncounterExpressionState.Action, EncounterContactPain(style, primary, self), speaker.Expression);
    }

    private void TickEncounterFaces(double delta)
    {
        foreach (var face in _encounterFaces)
        {
            var speaker = _encounterSpeakers.FirstOrDefault(
                candidateSpeaker => candidateSpeaker.Initiator == face.Initiator);
            float mouth = 0;
            var expression = face.State;
            if (speaker is { Player.Playing: true, Mouth: not null })
            {
                double cursor = speaker.Player.GetPlaybackPosition();
                mouth = speaker.Mouth.Sample(cursor, true);
                expression = face.Voice ?? face.State;
            }
            float eyes = face.Blink.Update(delta);
            _motion.AnimateFace(
                face.Initiator,
                expression with
                {
                    EyeOpenness = face.EyeOpenness,
                    EyeHighlights = face.EyeHighlightsVisible,
                    EncounterHighlights = face.HighlightMotion
                },
                eyes,
                mouth,
                delta);
        }
    }

    private void SelectEncounterVoiceFace(EncounterSpeaker speaker, EncounterVoiceTable.Entry voice)
    {
        var face = _encounterFaces.FirstOrDefault(
            candidateFace => candidateFace.Initiator == speaker.Initiator);
        if (face is not null)
            face.Voice = face.Expressions.SelectVoice(voice.Id);
    }

    private void TickEncounterEffects()
    {
        foreach (var (slot, player) in _encounterEffects)
        {
            float gain = _encounterEffectGains[slot];
            player.VolumeDb = GameSettings.Instance.ChannelVolumeDb("intimate_effects", gain);
        }
    }

    private void PlayEncounterEffect(int slot, bool loop = false, float gain = 1)
    {
        string name = EncounterEffects[slot];
        if (Assets.Instance.Sound(name) is not { } stream)
            return;

        if (!_encounterEffects.TryGetValue(slot, out var player))
        {
            player = new AudioStreamPlayer
            {
                Name = "EncounterEffect" + slot,
            };
            AddChild(player);
            _encounterEffects.Add(slot, player);
        }
        if (loop)
        {
            stream = (AudioStream)stream.Duplicate();
            switch (stream)
            {
                case AudioStreamWav wav:
                    wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                    wav.LoopBegin = 0;
                    double samples = wav.GetLength() * wav.MixRate;
                    wav.LoopEnd = (int)Math.Round(samples);
                    break;
                case AudioStreamOggVorbis vorbis:
                    vorbis.Loop = true;
                    break;
                default:
                    throw new NotSupportedException("Unsupported encounter effect stream.");
            }
        }
        player.Stream = stream;
        _encounterEffectGains[slot] = gain;
        player.VolumeDb = GameSettings.Instance.ChannelVolumeDb("intimate_effects", gain);
        player.Play();
    }

    private void StopEncounterLoopEffects()
    {
        if (_encounterEffects.TryGetValue(InternalLoopEffectSlot, out var internalEffect))
            internalEffect.Stop();
        if (_encounterEffects.TryGetValue(EmptyLoopEffectSlot, out var emptyEffect))
            emptyEffect.Stop();
    }

    private CampusEncounterSession.Participant? EncounterEffectParticipant()
    {
        if (_style is not { } style)
            return null;

        string primaryParts = style.Fields[PrimaryVoicePartsColumn];
        string secondaryParts = style.Fields[PartnerVoicePartsColumn];
        bool primaryContact = primaryParts.Contains('膣') || primaryParts.Contains('尻');
        bool secondaryContact = secondaryParts.Contains('膣') || secondaryParts.Contains('尻');
        if (!primaryContact && !secondaryContact)
            return null;

        bool initiator = _motion.InitiatorIsPrimary == primaryContact;

        return initiator ? Session.Initiator : Session.Recipient;
    }

    private bool HasInternalEncounterEffect(CampusEncounterSession.Participant participant)
    {
        return _style?.Category is (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax ? participant.Anal > 0 : participant.Internal > 0;
    }

    private void EncounterEffectsMotionBoundary()
    {
        if (_motion.PrimarySoundBoundary && _style is { } style && style.Fields[EncounterEffectColumn] != "0")
        {
            var participant = EncounterEffectParticipant();
            bool inside = participant is not null && HasInternalEncounterEffect(participant);
            bool climax = participant is not null && participant.Climaxes + participant.SharedClimaxes > 0;
            int variant = (inside ? 1 : 0) + (climax ? 2 : 0);
            int randomVariant = Random.Shared.Next(EncounterEffectVariantCount);
            int slot = 1 + variant * EncounterEffectVariantCount + randomVariant;
            var matches = Session.CurrentPreferenceMatches(style);
            bool preferred = matches.Initiator + matches.Recipient > 0;
            float gain = !preferred && variant == 0 ? DryEffectGain : 1;
            PlayEncounterEffect(slot, gain: gain);
        }
        if (_motion.PrimarySlapBoundary && _style?.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.VaginalClimax or (int)EncounterStyleCategory.AnalClimax && _speed > StandardPlaybackSpeed)
        {
            float gain = Math.Clamp((_speed - StandardPlaybackSpeed) * SlapSpeedMultiplier, 0, 1);
            PlayEncounterEffect(SlapEffectSlot, gain: gain);
        }
    }

    private void EncounterEffectsPreClimaxStarted()
    {
        StopEncounterLoopEffects();
        if (_style is { } style && style.Fields[EncounterEffectColumn] != "0")
        {
            var participant = EncounterEffectParticipant();
            bool inside = participant is not null && HasInternalEncounterEffect(participant);
            int slot = inside ? InternalLoopEffectSlot : EmptyLoopEffectSlot;
            PlayEncounterEffect(slot, loop: true);
        }
    }

    private void EncounterEffectsClimaxCompleted()
    {
        if (OutsideFinishEffectActive || _style?.Fields[EndingModeColumn] == ForcedOutsideEndingMode)
            return;

        foreach (var speaker in _encounterSpeakers)
        {
            if (!speaker.Expression || _style is not { } style)
                continue;

            string roles = style.Fields[VoiceRoleColumn];
            bool primary = speaker.Initiator == _motion.InitiatorIsPrimary;
            bool climax = roles.Contains('両') || (primary ? roles.Contains('責') : roles.Contains('受'));
            if (climax)
                PlayEncounterEffect(PreferredClimaxEffectSlot);
        }
    }
}
