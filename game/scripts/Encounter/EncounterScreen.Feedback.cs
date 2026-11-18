using Godot;

public partial class EncounterScreen
{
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
    }

    private readonly List<EncounterFace> _encounterFaces = [];
    private readonly Dictionary<int, AudioStreamPlayer> _encounterEffects = [];
    private readonly Dictionary<int, float> _encounterEffectGains = [];

    private void InitializeEncounterFeedback(RosterMember initiator, RosterMember recipient)
    {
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
            bool initiatorFirst = (_request.InitiatorSeat == _playerSeat) == ((Session.RouteFlags & CampusEncounterSession.ReversedOriginalOrderFlag) == 0);
            int unwillingFlag = face.Initiator == initiatorFirst ? FirstOriginalUnwillingFlag : SecondOriginalUnwillingFlag;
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

                bool vaginalPain = style.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax && parts.Contains('膣') && !self.Experienced;
                bool analPain = style.Category is (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax && parts.Contains('尻') && !self.AnalExperience;
                if (vaginalPain || analPain)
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
            if (clearVoice)
                face.Voice = null;
        }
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
                expression,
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
